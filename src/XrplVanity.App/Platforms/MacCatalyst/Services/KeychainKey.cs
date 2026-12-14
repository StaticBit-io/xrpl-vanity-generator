using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace XrplVanity.App.Services;

/// <summary>
/// The 256-bit key that seals results.dat, kept as a generic password in the user's login Keychain
/// and created on first use. It never leaves the Keychain except into this process's memory, so a
/// copy of the data folder alone (a backup, another account) cannot be opened.
/// </summary>
/// <remarks>
/// Catalyst routes every SecItem call to the data-protection Keychain, which refuses an app without
/// a provisioned keychain-access-groups entitlement (errSecMissingEntitlement, -34018), and ignores
/// kSecUseDataProtectionKeychain = false. The file-based SecKeychain functions reach the login
/// Keychain directly and need no entitlement; they are deprecated but still exported. The item's
/// access list trusts the app's code signature, so a rebuilt, re-signed app is asked once whether it
/// may read the key.
/// </remarks>
internal static class KeychainKey
{
    private const string SecurityFramework = "/System/Library/Frameworks/Security.framework/Security";
    private const int ErrSecSuccess = 0;
    private const int ErrSecItemNotFound = -25300;
    private static readonly byte[] Service = Encoding.UTF8.GetBytes("io.staticbit.vanity");
    private static readonly byte[] Account = Encoding.UTF8.GetBytes("results-key");

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainFindGenericPassword(
        IntPtr keychainOrArray, uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName,
        out uint passwordLength, out IntPtr passwordData, IntPtr itemRef);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainAddGenericPassword(
        IntPtr keychain, uint serviceNameLength, byte[] serviceName, uint accountNameLength, byte[] accountName,
        uint passwordLength, byte[] passwordData, IntPtr itemRef);

    [DllImport(SecurityFramework)]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    public static byte[] GetOrCreate()
    {
        int status = SecKeychainFindGenericPassword(
            IntPtr.Zero, (uint)Service.Length, Service, (uint)Account.Length, Account,
            out uint length, out IntPtr data, IntPtr.Zero);
        if (status == ErrSecSuccess)
        {
            try
            {
                byte[] key = new byte[length];
                Marshal.Copy(data, key, 0, (int)length);
                return key;
            }
            finally
            {
                SecKeychainItemFreeContent(IntPtr.Zero, data);
            }
        }

        if (status != ErrSecItemNotFound)
        {
            throw new CryptographicException($"The Keychain refused the results key (OSStatus {status}).");
        }

        byte[] created = RandomNumberGenerator.GetBytes(32);
        int added = SecKeychainAddGenericPassword(
            IntPtr.Zero, (uint)Service.Length, Service, (uint)Account.Length, Account,
            (uint)created.Length, created, IntPtr.Zero);
        if (added != ErrSecSuccess)
        {
            throw new CryptographicException($"The results key could not be stored in the Keychain (OSStatus {added}).");
        }

        return created;
    }
}
