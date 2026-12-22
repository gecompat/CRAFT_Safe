using System.Net;
using System.Security.Cryptography;
using static Safe.Probe.Program;

namespace Safe.Probe;

internal sealed class EndToEndChecks(ProbeApi api, ProbeReports reports)
{
    private readonly Guid oldDevice = Guid.NewGuid();
    private readonly Guid stableRecord = Guid.NewGuid();
    private readonly Guid editedRecord = Guid.NewGuid();
    private readonly Guid deletedRecord = Guid.NewGuid();

    private static ReadOnlySpan<byte> StableValue => "synthetic stable value"u8;
    private static ReadOnlySpan<byte> EditedOriginal => "synthetic editable value"u8;
    private static ReadOnlySpan<byte> EditedCurrent => "synthetic replacement value"u8;
    private static ReadOnlySpan<byte> DeletedValue => "synthetic disposable value"u8;

    public async Task RunAsync()
    {
        await reports.RunAsync("service-ready", api.ReadyAsync);
        await reports.RunAsync("empty-synthetic-instance", async () =>
        {
            Backup current = await api.BackupAsync();
            Require(current.Entries is { Length: 0 });
        });

        byte[] offlineKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var vault = new SyntheticVault();
            PutOperation stable = Write(vault, stableRecord, 0, StableValue);
            await reports.RunAsync("role-and-device-admission", () => CheckAdmissionAsync(stable));
            await reports.RunAsync("parallel-duplicate-operation", () => CheckDuplicateAsync(stable));
            await reports.RunAsync("approval-required-and-single-use", () => CheckApprovalAsync(vault, stable));

            Backup backup = await CaptureBackupAsync(vault, stable);
            byte[] recoveryEnvelope = vault.MakeRecoveryEnvelope(offlineKey);
            await ChangeLiveRecordsAsync(vault);
            await reports.RunAsync("unavailable-witness-fails-closed", () => CheckWitnessAsync(backup));
            await reports.RunAsync("revoked-device-and-pending-retrieval", CheckRevocationAsync);
            vault.Dispose();

            await reports.RunAsync("restore-older-opaque-backup", () => api.RestoreAsync(backup));
            await CheckRecoveryAsync(offlineKey, recoveryEnvelope, backup);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(offlineKey);
        }
    }

    private async Task CheckAdmissionAsync(PutOperation stable)
    {
        await api.RejectBackupAsync();
        await api.RejectPutAsync(oldDevice, stableRecord, stable, HttpStatusCode.Forbidden);
        await api.AdmitAsync(oldDevice);
        await api.RejectPutAsync(oldDevice, stableRecord, stable, HttpStatusCode.Unauthorized, ProbeApi.Role.Admin);
    }

    private async Task CheckDuplicateAsync(PutOperation stable)
    {
        RevisionResult[] results = await Task.WhenAll(
            api.PutAsync(oldDevice, stableRecord, stable),
            api.PutAsync(oldDevice, stableRecord, stable));
        Require(results.All(result => result.Revision == 1));
    }

    private async Task CheckApprovalAsync(SyntheticVault vault, PutOperation stable)
    {
        Guid request = await api.RequestAsync(oldDevice, stableRecord);
        await api.RejectConsumeAsync(oldDevice, request, HttpStatusCode.Conflict);
        await api.ApproveAsync(oldDevice, request);
        Guid otherDevice = Guid.NewGuid();
        await api.AdmitAsync(otherDevice);
        try
        {
            await api.RejectConsumeAsync(otherDevice, request, HttpStatusCode.Conflict);
        }
        finally
        {
            await api.RevokeAsync(otherDevice);
        }

        EntryResult delivered = await api.ConsumeAsync(oldDevice, request);
        Require(delivered.Revision == 1 && delivered.Ciphertext == stable.Ciphertext);
        Require(vault.Matches(stableRecord, delivered.Revision, delivered.Ciphertext, StableValue));
        await api.RejectConsumeAsync(oldDevice, request, HttpStatusCode.Conflict);
    }

    private async Task<Backup> CaptureBackupAsync(SyntheticVault vault, PutOperation stable)
    {
        reports.Start("backup-contains-client-ciphertext");
        PutOperation editable = Write(vault, editedRecord, 0, EditedOriginal);
        PutOperation removable = Write(vault, deletedRecord, 0, DeletedValue);
        Require((await api.PutAsync(oldDevice, editedRecord, editable)).Revision == 1);
        Require((await api.PutAsync(oldDevice, deletedRecord, removable)).Revision == 1);
        Backup backup = await api.BackupAsync();
        Require(backup.Entries is { Length: 3 });
        Require(backup.Entries.Contains(new BackupEntry(stableRecord, 1, stable.Ciphertext)));
        Require(backup.Entries.Contains(new BackupEntry(editedRecord, 1, editable.Ciphertext)));
        Require(backup.Entries.Contains(new BackupEntry(deletedRecord, 1, removable.Ciphertext)));
        reports.Pass();
        return backup;
    }

    private async Task ChangeLiveRecordsAsync(SyntheticVault vault)
    {
        await reports.RunAsync("replace-and-delete-live-records", async () =>
        {
            PutOperation replacement = Write(vault, editedRecord, 1, EditedCurrent);
            Require((await api.PutAsync(oldDevice, editedRecord, replacement)).Revision == 2);
            await api.DeleteAsync(oldDevice, deletedRecord, 1);
            await api.RejectRequestAsync(oldDevice, deletedRecord, HttpStatusCode.Conflict);
        });

        await reports.RunAsync("stale-replace-preserves-current-value", async () =>
        {
            PutOperation stale = Write(vault, editedRecord, 1, "synthetic stale value"u8);
            await api.RejectPutAsync(oldDevice, editedRecord, stale, HttpStatusCode.Conflict);
            Guid request = await api.RequestAsync(oldDevice, editedRecord);
            await api.ApproveAsync(oldDevice, request);
            EntryResult current = await api.ConsumeAsync(oldDevice, request);
            Require(current.Revision == 2 && vault.Matches(editedRecord, 2, current.Ciphertext, EditedCurrent));
        });
    }

    private async Task CheckWitnessAsync(Backup backup)
    {
        Guid pending = await api.RequestAsync(oldDevice, stableRecord);
        await api.ApproveAsync(oldDevice, pending);

        try
        {
            await api.WitnessAsync(available: false);
            await api.RejectRequestAsync(oldDevice, stableRecord, HttpStatusCode.Conflict);
            await api.RejectConsumeAsync(oldDevice, pending, HttpStatusCode.Conflict);
            await api.RestoreAsync(backup, HttpStatusCode.Conflict);
        }
        finally
        {
            await api.WitnessAsync(available: true);
        }

        await api.RejectConsumeAsync(oldDevice, pending, HttpStatusCode.Conflict);
    }

    private async Task CheckRevocationAsync()
    {
        Guid pending = await api.RequestAsync(oldDevice, stableRecord);
        await api.ApproveAsync(oldDevice, pending);
        await api.RevokeAsync(oldDevice);
        await api.RejectConsumeAsync(oldDevice, pending, HttpStatusCode.Forbidden);
        await api.RejectRequestAsync(oldDevice, stableRecord, HttpStatusCode.Forbidden);
    }

    private async Task CheckRecoveryAsync(byte[] offlineKey, byte[] envelope, Backup backup)
    {
        reports.Start("offline-recovery-and-simulated-human-confirmation");
        using var recovered = SyntheticVault.Recover(offlineKey, envelope);
        BackupEntry stable = backup.Entries.Single(entry => entry.Id == stableRecord);
        Require(recovered.Matches(stableRecord, 1, stable.Ciphertext, StableValue));

        // This fixture check and the independent admin call simulate human recovery and admission.
        Guid newDevice = Guid.NewGuid();
        await api.RejectRequestAsync(newDevice, stableRecord, HttpStatusCode.Forbidden, restored: true);
        await api.AdmitAsync(newDevice);
        reports.Pass();

        await reports.RunAsync("restore-rejects-edited-deleted-and-revoked", async () =>
        {
            await api.RejectRequestAsync(newDevice, editedRecord, HttpStatusCode.Conflict, restored: true);
            await api.RejectRequestAsync(newDevice, deletedRecord, HttpStatusCode.Conflict, restored: true);
            await api.RejectRequestAsync(oldDevice, stableRecord, HttpStatusCode.Forbidden, restored: true);
        });

        await reports.RunAsync("new-device-recovers-unchanged-record", async () =>
        {
            Guid request = await api.RequestAsync(newDevice, stableRecord, restored: true);
            await api.RejectConsumeAsync(newDevice, request, HttpStatusCode.Conflict);
            await api.ApproveAsync(newDevice, request);
            EntryResult restored = await api.ConsumeAsync(newDevice, request);
            Require(restored.Revision == 1 && restored.Ciphertext == stable.Ciphertext);
            Require(recovered.Matches(stableRecord, restored.Revision, restored.Ciphertext, StableValue));
        });
    }

    private static PutOperation Write(SyntheticVault vault, Guid record, int current, ReadOnlySpan<byte> value)
    {
        return new PutOperation(Guid.NewGuid(), current, vault.Seal(record, current + 1, value));
    }
}
