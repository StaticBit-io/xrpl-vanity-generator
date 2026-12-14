using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace XrplVanity.App.Core.Storage;

/// <summary>
/// AES-256-GCM sealing under a key the platform keeps for the current user (on macOS, the login
/// Keychain). Layout: a version byte, the 12-byte nonce, the 16-byte tag, then the ciphertext.
/// The key is fetched lazily, so a store that is never touched never prompts for the Keychain.
/// </summary>
[UnsupportedOSPlatform("browser")]
public sealed class AesGcmBlobProtector : IBlobProtector
{
    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    private readonly Func<byte[]> _keyProvider;
    private readonly object _gate = new();
    private byte[]? _key;

    /// <param name="keyProvider">Returns the 32-byte key, creating it on first use; throws
    /// <see cref="CryptographicException"/> when the key cannot be obtained.</param>
    public AesGcmBlobProtector(Func<byte[]> keyProvider)
    {
        _keyProvider = keyProvider;
    }

    public byte[] Protect(byte[] plain)
    {
        byte[] sealedBlob = new byte[HeaderSize + plain.Length];
        sealedBlob[0] = FormatVersion;
        Span<byte> nonce = sealedBlob.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using AesGcm aes = new(Key(), TagSize);
        aes.Encrypt(nonce, plain, sealedBlob.AsSpan(HeaderSize), sealedBlob.AsSpan(1 + NonceSize, TagSize));
        return sealedBlob;
    }

    public byte[] Unprotect(byte[] sealedBlob)
    {
        if (sealedBlob.Length < HeaderSize || sealedBlob[0] != FormatVersion)
        {
            throw new CryptographicException("results.dat is not in a recognised format.");
        }

        byte[] plain = new byte[sealedBlob.Length - HeaderSize];
        using AesGcm aes = new(Key(), TagSize);
        aes.Decrypt(
            sealedBlob.AsSpan(1, NonceSize),
            sealedBlob.AsSpan(HeaderSize),
            sealedBlob.AsSpan(1 + NonceSize, TagSize),
            plain);
        return plain;
    }

    private byte[] Key()
    {
        lock (_gate)
        {
            if (_key is null)
            {
                byte[] key = _keyProvider();
                if (key.Length != 32)
                {
                    throw new CryptographicException($"Expected a 32-byte key, got {key.Length} bytes.");
                }

                _key = key;
            }

            return _key;
        }
    }
}
