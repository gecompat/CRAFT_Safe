using System.Security.Cryptography;

namespace Safe.Service;

internal sealed record WriteRecord(Guid OperationId, int ExpectedRevision, byte[] Ciphertext);
internal sealed record Entry(Guid Id, int Revision, byte[] Ciphertext);
internal sealed record Protection(Guid Id, int Revision, bool Deleted, byte[] Digest);
internal sealed record Backup(Entry[] Entries);
internal sealed record Retrieval(bool Restored);
internal sealed record Witness(bool Available);

// A single synthetic principal with multiple device IDs, no shared identity integration.
internal enum Access { Device, Administrator }

internal static class Contract
{
    internal const int MaxEntries = 32;
    internal static bool Valid(byte[]? ciphertext) => ciphertext is { Length: >= 28 and <= 16_384 };
    internal static bool Valid(Backup data) =>
        data.Entries is { Length: <= MaxEntries } &&
        data.Entries.All(e => e is { Revision: > 0 } && e.Id != Guid.Empty && Valid(e.Ciphertext)) &&
        data.Entries.DistinctBy(e => e.Id).Count() == data.Entries.Length;

    internal static bool Matches(Protection current, Entry? candidate) =>
        !current.Deleted && candidate is not null && current.Id == candidate.Id &&
        current.Revision == candidate.Revision && Valid(candidate.Ciphertext) &&
        CryptographicOperations.FixedTimeEquals(current.Digest, SHA256.HashData(candidate.Ciphertext));
}
