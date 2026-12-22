using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Safe.Service;

internal sealed class Settings
{
    private readonly byte[] client;
    private readonly byte[] admin;
    internal string Current { get; }
    internal string Restore { get; }

    internal Settings(Func<string, string?> read)
    {
        if (read("SAFE_SYNTHETIC_ONLY") != "1")
            throw new InvalidOperationException();

        client = TokenHash(read("SAFE_TEST_TOKEN"));
        admin = TokenHash(read("SAFE_TEST_ADMIN_TOKEN"));
        if (CryptographicOperations.FixedTimeEquals(client, admin))
            throw new InvalidOperationException();

        Current = Target(read("SAFE_SQL_CURRENT"), "SafeSyntheticCurrent");
        Restore = Target(read("SAFE_SQL_RESTORE"), "SafeSyntheticRestore");
    }

    private static byte[] TokenHash(string? value)
    {
        if (value is not { Length: >= 32 and <= 256 } ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || "-_+/=".Contains(c)))
            throw new InvalidOperationException();

        return SHA256.HashData(Encoding.ASCII.GetBytes("Bearer " + value));
    }

    internal bool Authenticated(string header, bool administrative) =>
        CryptographicOperations.FixedTimeEquals(administrative ? admin : client,
            SHA256.HashData(Encoding.UTF8.GetBytes(header)));

    // Rebuild using a closed set of connection options. No alternate hosts or identity modes.
    private static string Target(string? raw, string database)
    {
        var input = new SqlConnectionStringBuilder(raw);
        if (input.DataSource != "safe-sql,1433" || input.InitialCatalog != database ||
            input.UserID != "SafeSyntheticService" || string.IsNullOrWhiteSpace(input.Password) ||
            input.Encrypt != SqlConnectionEncryptOption.Mandatory || input.IntegratedSecurity ||
            input.FailoverPartner.Length > 0 || input.AttachDBFilename.Length > 0)
            throw new InvalidOperationException();

        return new SqlConnectionStringBuilder
        {
            DataSource = "safe-sql,1433",
            InitialCatalog = database,
            UserID = "SafeSyntheticService",
            Password = input.Password,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = input.TrustServerCertificate,
            ConnectTimeout = 5,
            ConnectRetryCount = 0,
            MaxPoolSize = 4,
            ApplicationName = "Safe.Synthetic"
        }.ConnectionString;
    }
}
