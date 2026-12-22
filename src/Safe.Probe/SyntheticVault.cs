using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Safe.Probe;

internal sealed class SyntheticVault : IDisposable
{
    private byte[]? key;

    public SyntheticVault() : this(RandomNumberGenerator.GetBytes(32))
    {
    }

    private SyntheticVault(byte[] key) => this.key = key;

    public string Seal(Guid record, int revision, ReadOnlySpan<byte> value)
    {
        return Convert.ToBase64String(Seal(GetKey(), value, RecordContext(record, revision)));
    }

    public bool Matches(Guid record, int revision, string ciphertext, ReadOnlySpan<byte> expected)
    {
        byte[] value = Open(GetKey(), Convert.FromBase64String(ciphertext), RecordContext(record, revision));
        try
        {
            return CryptographicOperations.FixedTimeEquals(value, expected);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(value);
        }
    }

    public byte[] MakeRecoveryEnvelope(ReadOnlySpan<byte> offlineKey)
    {
        RequireOfflineKey(offlineKey);
        return Seal(offlineKey, GetKey(), "CRAFT Safe synthetic recovery v1"u8);
    }

    public static SyntheticVault Recover(ReadOnlySpan<byte> offlineKey, ReadOnlySpan<byte> envelope)
    {
        RequireOfflineKey(offlineKey);
        if (envelope.Length != NonceSize + TagSize + 32)
        {
            throw new CryptographicException();
        }

        return new SyntheticVault(Open(offlineKey, envelope, "CRAFT Safe synthetic recovery v1"u8));
    }

    public void Dispose()
    {
        if (key is not null)
        {
            CryptographicOperations.ZeroMemory(key);
            key = null;
        }
    }

    private byte[] GetKey() => key ?? throw new ObjectDisposedException(nameof(SyntheticVault));

    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static byte[] Seal(ReadOnlySpan<byte> key, ReadOnlySpan<byte> value, ReadOnlySpan<byte> context)
    {
        byte[] envelope = new byte[NonceSize + TagSize + value.Length];
        Span<byte> nonce = envelope.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, value, envelope.AsSpan(NonceSize + TagSize), envelope.AsSpan(NonceSize, TagSize), context);
        return envelope;
    }

    private static byte[] Open(ReadOnlySpan<byte> key, ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> context)
    {
        if (envelope.Length < NonceSize + TagSize)
        {
            throw new CryptographicException();
        }

        byte[] value = new byte[envelope.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        try
        {
            aes.Decrypt(envelope[..NonceSize], envelope[(NonceSize + TagSize)..], envelope.Slice(NonceSize, TagSize), value, context);
            return value;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(value);
            throw;
        }
    }

    private static byte[] RecordContext(Guid record, int revision)
    {
        ReadOnlySpan<byte> purpose = "CRAFT Safe synthetic record v1"u8;
        byte[] context = new byte[purpose.Length + 16 + sizeof(int)];
        purpose.CopyTo(context);
        record.TryWriteBytes(context.AsSpan(purpose.Length, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteInt32BigEndian(context.AsSpan(purpose.Length + 16), revision);
        return context;
    }

    private static void RequireOfflineKey(ReadOnlySpan<byte> offlineKey)
    {
        if (offlineKey.Length != 32)
        {
            throw new CryptographicException();
        }
    }
}
