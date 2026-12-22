using System.Security.Cryptography;

namespace Safe.Probe;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var reports = new ProbeReports();
        try
        {
            if (args is ["--self-test"])
            {
                RunSelfTests(reports);
                return 0;
            }

            if (args is ["--e2e"])
            {
                reports.Start("synthetic-configuration");
                using ProbeApi api = ProbeApi.FromEnvironment();
                reports.Pass();
                await new EndToEndChecks(api, reports).RunAsync();
                return 0;
            }

            reports.Start("arguments");
            reports.Fail();
            return 2;
        }
        catch
        {
            // HTTP and cryptography errors may carry inputs, so report only the named case.
            reports.Fail();
            return 1;
        }
    }

    private static void RunSelfTests(ProbeReports reports)
    {
        using var vault = new SyntheticVault();
        Guid id = Guid.NewGuid();
        ReadOnlySpan<byte> value = "synthetic self-test value"u8;

        reports.Start("synthetic-ciphertext-round-trip");
        string ciphertext = vault.Seal(id, 1, value);
        Require(ciphertext != vault.Seal(id, 1, value));
        Require(vault.Matches(id, 1, ciphertext, value));
        Require(!vault.Matches(id, 1, ciphertext, "different synthetic value"u8));
        reports.Pass();

        reports.Start("record-and-revision-binding");
        Reject<AuthenticationTagMismatchException>(() => vault.Matches(Guid.NewGuid(), 1, ciphertext, "synthetic self-test value"u8));
        Reject<AuthenticationTagMismatchException>(() => vault.Matches(id, 2, ciphertext, "synthetic self-test value"u8));
        byte[] tamperedCiphertext = Convert.FromBase64String(ciphertext);
        tamperedCiphertext[^1] ^= 1;
        Reject<AuthenticationTagMismatchException>(() => vault.Matches(id, 1, Convert.ToBase64String(tamperedCiphertext), "synthetic self-test value"u8));
        reports.Pass();

        reports.Start("independent-offline-key-recovery");
        byte[] offlineKey = RandomNumberGenerator.GetBytes(32);
        byte[] wrongOfflineKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            byte[] envelope = vault.MakeRecoveryEnvelope(offlineKey);
            vault.Dispose();
            Reject<ObjectDisposedException>(() => vault.Matches(id, 1, ciphertext, "synthetic self-test value"u8));
            Reject<AuthenticationTagMismatchException>(() => SyntheticVault.Recover(wrongOfflineKey, envelope).Dispose());
            byte[] tamperedEnvelope = (byte[])envelope.Clone();
            tamperedEnvelope[^1] ^= 1;
            Reject<AuthenticationTagMismatchException>(() => SyntheticVault.Recover(offlineKey, tamperedEnvelope).Dispose());
            using SyntheticVault recovered = SyntheticVault.Recover(offlineKey, envelope);
            Require(recovered.Matches(id, 1, ciphertext, value));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrongOfflineKey);
            CryptographicOperations.ZeroMemory(offlineKey);
        }
        reports.Pass();
    }

    internal static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException();
        }
    }

    internal static void Reject<TException>(Action attempt) where TException : Exception
    {
        try
        {
            attempt();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException();
    }
}

internal sealed class ProbeReports
{
    private string currentCase = "startup";

    public void Start(string name) => currentCase = name;

    public void Pass() => Console.WriteLine($"PASS {currentCase}");

    public void Fail() => Console.WriteLine($"FAIL {currentCase}");

    public async Task RunAsync(string name, Func<Task> check)
    {
        Start(name);
        await check();
        Pass();
    }
}
