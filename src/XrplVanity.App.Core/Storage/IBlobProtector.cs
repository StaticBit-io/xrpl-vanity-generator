namespace XrplVanity.App.Core.Storage;

/// <summary>
/// Seals the results file for the current user. Implementations throw
/// <see cref="System.Security.Cryptography.CryptographicException"/> when a blob cannot be opened
/// (wrong user, missing key, tampered bytes), which the store turns into read-only mode.
/// </summary>
public interface IBlobProtector
{
    byte[] Protect(byte[] plain);

    byte[] Unprotect(byte[] sealedBlob);
}
