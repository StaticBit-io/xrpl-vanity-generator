using System.Security.Cryptography;
using System.Text;

namespace XrplVanity.App.Core.Storage;

/// <summary>
/// The Windows results store: the file is protected with DPAPI for the current Windows user.
/// </summary>
/// <remarks>
/// Not annotated with <c>[SupportedOSPlatform("windows")]</c>: that would push CA1416 onto every
/// caller, including the callers of <see cref="Services.IResultStore"/> that are meant to stay
/// platform-agnostic. The DPAPI calls are the only Windows-only surface; the pragma suppressions are
/// scoped to exactly those call sites.
/// </remarks>
public sealed class DpapiResultStore : ProtectedResultStore
{
    public DpapiResultStore(string folder)
        : base(folder, new DpapiBlobProtector())
    {
    }

    private sealed class DpapiBlobProtector : IBlobProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("io.staticbit.vanity");

#pragma warning disable CA1416 // Windows-only by design; RequireWindows() skips the covering tests elsewhere.
        public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

        public byte[] Unprotect(byte[] sealedBlob) => ProtectedData.Unprotect(sealedBlob, Entropy, DataProtectionScope.CurrentUser);
#pragma warning restore CA1416
    }
}
