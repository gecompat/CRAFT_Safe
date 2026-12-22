using System.Security.Cryptography;
using Microsoft.Data.SqlClient;

namespace Safe.Service;

internal static class ContractChecks
{
    // Offline only. No listener, SQL connections, external settings or stored test secrets.
    internal static int Run()
    {
        try
        {
            string token = RandomValue();
            string admin = RandomValue();
            var input = new Dictionary<string, string>
            {
                ["SAFE_SYNTHETIC_ONLY"] = "1",
                ["SAFE_TEST_TOKEN"] = token,
                ["SAFE_TEST_ADMIN_TOKEN"] = admin,
                ["SAFE_SQL_CURRENT"] = DatabaseTarget("SafeSyntheticCurrent"),
                ["SAFE_SQL_RESTORE"] = DatabaseTarget("SafeSyntheticRestore")
            };
            var settings = new Settings(key => input[key]);
            Require(settings.Authenticated("Bearer " + token, false));
            Require(settings.Authenticated("Bearer " + admin, true));
            Require(!settings.Authenticated("Bearer " + token, true));
            Require(!settings.Authenticated("Bearer " + admin, false));
            Require(!settings.Authenticated("", false));

            foreach (var key in input.Keys)
                Reject(key, null);
            Reject("SAFE_SYNTHETIC_ONLY", "0");
            Reject("SAFE_TEST_TOKEN", admin);
            Reject("SAFE_TEST_TOKEN", RandomValue()[..16]);
            Reject("SAFE_SQL_RESTORE", input["SAFE_SQL_CURRENT"]);
            Reject("SAFE_SQL_CURRENT", DatabaseTarget("master"));
            Reject("SAFE_SQL_CURRENT", input["SAFE_SQL_CURRENT"] + ";Server=other");
            Reject("SAFE_SQL_CURRENT", input["SAFE_SQL_CURRENT"] + ";User ID=other");
            Reject("SAFE_SQL_CURRENT", input["SAFE_SQL_CURRENT"] + ";Encrypt=false");

            var entry = new Entry(Guid.NewGuid(), 1, RandomNumberGenerator.GetBytes(28));
            Require(Contract.Valid(new Backup([entry])));
            Require(!Contract.Valid(new Backup([entry, entry])));
            Require(!Contract.Valid(new Backup([entry with { Revision = 0 }])));
            Require(!Contract.Valid(new byte[27]) && !Contract.Valid(new byte[16385]));
            var protection = new Protection(entry.Id, 1, false, SHA256.HashData(entry.Ciphertext));
            Require(Contract.Matches(protection, entry with { Ciphertext = entry.Ciphertext.ToArray() }));
            Require(!Contract.Matches(protection with { Deleted = true }, entry));
            Require(!Contract.Matches(protection, entry with { Revision = 2 }));
            Require(!Contract.Matches(protection, entry with { Id = Guid.NewGuid() }));
            Require(!Contract.Matches(protection, entry with { Ciphertext = new byte[28] }));
            Require(!Contract.Matches(protection, null));

            Console.WriteLine("Offline synthetic service contracts passed.");
            return 0;

            void Reject(string key, string? value)
            {
                try { _ = new Settings(k => k == key ? value : input[k]); }
                catch (InvalidOperationException) { return; }
                throw new InvalidDataException();
            }
        }
        catch
        {
            Console.Error.WriteLine("Offline synthetic service contracts failed.");
            return 1;
        }
    }

    private static void Require(bool passed)
    {
        if (!passed)
            throw new InvalidDataException();
    }

    private static string RandomValue() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static string DatabaseTarget(string name) => new SqlConnectionStringBuilder
    {
        DataSource = "safe-sql,1433",
        InitialCatalog = name,
        UserID = "SafeSyntheticService",
        Password = RandomValue(),
        Encrypt = SqlConnectionEncryptOption.Mandatory
    }.ConnectionString;
}
