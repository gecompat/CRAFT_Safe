using System.Data;
using Microsoft.Data.SqlClient;

namespace Safe.Service;

internal sealed class Database(SqlConnection connection, SqlTransaction transaction)
{
    internal static async Task<T> Run<T>(string target, Func<Database, Task<T>> action)
    {
        await using var sql = new SqlConnection(target);
        await sql.OpenAsync();
        await using var tx = (SqlTransaction)await sql.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var db = new Database(sql, tx);
        var result = await action(db);
        await tx.CommitAsync();
        return result;
    }

    internal static Task Initialize(string target, string resource) => Run(target, async db =>
    {
        if (await db.Scalar("""
                SELECT CASE WHEN ORIGINAL_LOGIN() = N'SafeSyntheticService'
                    AND IS_SRVROLEMEMBER('sysadmin') = 0
                    AND HAS_PERMS_BY_NAME(NULL, NULL, 'CONTROL SERVER') = 0
                    THEN 1 ELSE 0 END
                """) != 1)
            throw new InvalidOperationException();

        using var stream = typeof(Database).Assembly.GetManifestResourceStream("Safe.Service." + resource)
            ?? throw new InvalidOperationException();
        using var reader = new StreamReader(stream);
        return await db.Execute(await reader.ReadToEndAsync());
    });

    private SqlCommand Command(string query, (string Key, object Value)[] parameters)
    {
        var cmd = new SqlCommand(query, connection, transaction) { CommandTimeout = 5 };
        foreach (var (key, value) in parameters)
        {
            if (value is byte[])
                cmd.Parameters.Add(key, SqlDbType.VarBinary, -1).Value = value;
            else
                cmd.Parameters.AddWithValue(key, value);
        }
        return cmd;
    }

    internal async Task<int> Execute(string query, params (string, object)[] parameters)
    {
        using var cmd = Command(query, parameters);
        return await cmd.ExecuteNonQueryAsync();
    }

    internal async Task<int?> Scalar(string query, params (string, object)[] parameters)
    {
        using var cmd = Command(query, parameters);
        return await cmd.ExecuteScalarAsync() as int?;
    }

    internal async Task<T[]> Read<T>(string query, Func<SqlDataReader, T> map,
        params (string, object)[] parameters)
    {
        using var cmd = Command(query, parameters);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync())
            rows.Add(map(reader));
        return rows.ToArray();
    }

    internal Task<Entry[]> Entries(string query, params (string, object)[] parameters) =>
        Read(query, r => new Entry(r.GetGuid(0), r.GetInt32(1), (byte[])r[2]), parameters);
}
