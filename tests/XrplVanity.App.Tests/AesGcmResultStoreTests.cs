using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using XrplVanity.App.Core.Storage;
using Xunit;

namespace XrplVanity.App.Tests;

/// <summary>
/// The macOS results store: <see cref="ProtectedResultStore"/> sealed by <see cref="AesGcmBlobProtector"/>.
/// The Keychain is replaced by a fixed key, so these run on every platform.
/// </summary>
public class AesGcmResultStoreTests
{
    private static string TempFolder() => Directory.CreateTempSubdirectory("xrpl-vanity-aes-").FullName;

    private static ProtectedResultStore Store(string folder, byte[] key) => new(folder, new AesGcmBlobProtector(() => key));

    [Fact]
    public void Round_Trips_And_The_File_Does_Not_Contain_The_Seed_In_Clear()
    {
        string folder = TempFolder();
        byte[] key = RandomNumberGenerator.GetBytes(32);
        StoredResult result = new("rAddr1", "sEdSeedSecret", "abc", "Starts", DateTimeOffset.UtcNow, "opencl:0");

        Store(folder, key).Append(result);

        byte[] raw = File.ReadAllBytes(Path.Combine(folder, "results.dat"));
        Assert.DoesNotContain("sEdSeedSecret", Encoding.UTF8.GetString(raw));
        Assert.Equal(new[] { result }, Store(folder, key).LoadAll());
    }

    [Fact]
    public void A_Different_Key_Makes_The_Store_Read_Only_And_Leaves_The_File_Alone()
    {
        string folder = TempFolder();
        Store(folder, RandomNumberGenerator.GetBytes(32)).Append(new StoredResult("rA", "s1", "a", "Starts", DateTimeOffset.UtcNow, "cpu"));
        byte[] before = File.ReadAllBytes(Path.Combine(folder, "results.dat"));

        ProtectedResultStore other = Store(folder, RandomNumberGenerator.GetBytes(32));

        Assert.Empty(other.LoadAll());
        Assert.True(other.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => other.Append(new StoredResult("rB", "s2", "b", "Starts", DateTimeOffset.UtcNow, "cpu")));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(folder, "results.dat")));
    }

    [Fact]
    public void A_Tampered_Byte_Is_Refused()
    {
        string folder = TempFolder();
        byte[] key = RandomNumberGenerator.GetBytes(32);
        Store(folder, key).Append(new StoredResult("rA", "s1", "a", "Starts", DateTimeOffset.UtcNow, "cpu"));
        string path = Path.Combine(folder, "results.dat");
        byte[] raw = File.ReadAllBytes(path);
        raw[^1] ^= 0x01;
        File.WriteAllBytes(path, raw);

        ProtectedResultStore reopened = Store(folder, key);

        Assert.Empty(reopened.LoadAll());
        Assert.True(reopened.IsReadOnly);
    }

    [Fact]
    public void The_Key_Is_Not_Requested_Until_The_Store_Is_Used()
    {
        int calls = 0;
        AesGcmBlobProtector protector = new(() => { calls++; return new byte[32]; });
        ProtectedResultStore store = new(TempFolder(), protector);
        Assert.Equal(0, calls);

        store.LoadAll(); // no file yet: still nothing to open
        Assert.Equal(0, calls);

        store.Append(new StoredResult("rA", "s1", "a", "Starts", DateTimeOffset.UtcNow, "cpu"));
        store.Append(new StoredResult("rB", "s2", "b", "Starts", DateTimeOffset.UtcNow, "cpu"));
        Assert.Equal(1, calls);
    }
}
