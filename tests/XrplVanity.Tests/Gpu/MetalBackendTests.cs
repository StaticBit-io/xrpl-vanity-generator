using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XrplVanity.Gpu;
using XrplVanity.Gpu.Metal;
using Xunit;

namespace XrplVanity.Tests.Gpu;

/// <summary>
/// The Metal-only pieces: the rewrite of the shared kernel body into Metal Shading Language
/// (checked on every platform, since it is plain text), and the device lifecycle on a Mac.
/// Whether the kernels compute the right thing is the shared GPU suite's job: every
/// <see cref="GpuTestHelper.Backends"/> theory runs on "metal" too.
/// </summary>
public sealed class MetalBackendTests
{
    private static string CudaBody() => GpuKernels.ReadCudaSource();

    [Fact]
    public void Every_Kernel_In_The_Body_Gets_A_Metal_Entry_Point_Binding_Its_Parameters_In_Order()
    {
        string source = GpuKernels.ReadMetalSource();
        IReadOnlyList<string> kernels = MetalKernelSource.KernelNames(CudaBody());
        Assert.Contains("k_search", kernels);

        foreach (string kernel in kernels)
        {
            System.Text.RegularExpressions.Match entry = Regex.Match(source, @"^kernel void " + kernel + @"\((.*)\)$", RegexOptions.Multiline);
            Assert.True(entry.Success, $"no Metal entry point for {kernel}");
            MatchCollection slots = Regex.Matches(entry.Groups[1].Value, @"\[\[buffer\((\d+)\)\]\]");
            Assert.Equal(Enumerable.Range(0, slots.Count), slots.Select(s => int.Parse(s.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Contains("uint __gid [[thread_position_in_grid]]", entry.Groups[1].Value, StringComparison.Ordinal);
            Assert.Contains($"void {kernel}__impl(uint __gid, ", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_Search_Kernel_Binds_Scalars_By_Constant_Reference_And_Pointers_As_Device_Buffers()
    {
        string source = GpuKernels.ReadMetalSource();

        Assert.Contains("constant u64& start [[buffer(1)]]", source, StringComparison.Ordinal);
        Assert.Contains("device u32* hitCount [[buffer(9)]]", source, StringComparison.Ordinal);
        Assert.Contains("device const u8* table [[buffer(11)]]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void No_Pointer_Is_Left_Without_An_Address_Space()
    {
        string source = GpuKernels.ReadMetalSource();
        string code = Regex.Replace(source, @"//[^\n]*", string.Empty);

        MatchCollection bare = Regex.Matches(code, @"(?<!\b(?:thread|device|constant|GLOBAL|CONSTANT)\s+(?:const\s+)?)\b(?:const\s+)?(?:u8|u32|u64|i8|char|Fe|Pt|Precomp)\s*\*");
        Assert.True(bare.Count == 0, "unqualified pointers: " + string.Join(", ", bare.Select(m => m.Value)));
    }

    [Fact]
    public void Field_Multiply_And_Square_Come_From_The_Metal_Field_Code_Inlined()
    {
        string source = GpuKernels.ReadMetalSource();

        Assert.Contains("static inline __attribute__((always_inline)) void fe_mul(thread Fe* r, thread const Fe* a, thread const Fe* b) { fe32_mul(r, a, b); }", source, StringComparison.Ordinal);
        Assert.Contains("static inline __attribute__((always_inline)) void fe_sqr(thread Fe* r, thread const Fe* a) { fe32_sqr(r, a); }", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DEVICE void fe_mul(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DEVICE void fe_sqr(", source, StringComparison.Ordinal);
        Assert.True(source.IndexOf("static inline void fe32_mul", StringComparison.Ordinal) < source.IndexOf("{ fe32_mul(r, a, b); }", StringComparison.Ordinal));
        Assert.Contains("#define DEVICE __attribute__((noinline))", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Rewrite_Refuses_A_Body_Whose_Field_Multiply_It_Cannot_Find()
    {
        string body = CudaBody().Replace("DEVICE void fe_sqr(", "DEVICE void fe_square(", StringComparison.Ordinal);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => MetalKernelSource.Build("// shim", "// field", body));
        Assert.Contains("fe_mul and fe_sqr", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Rewrite_Refuses_A_Kernel_Pointer_Outside_Device_Memory()
    {
        string body = CudaBody() + "\nKERNEL void k_bad(u8* p, int n) { }\n";

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => MetalKernelSource.Build("// shim", "// field", body));
        Assert.Contains("k_bad", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Enumerates_Nothing_And_Refuses_To_Open_Off_Apple_Platforms()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            Assert.Skip("checks the behaviour on Windows and Linux");
        }

        MetalBackend backend = new();
        Assert.Empty(backend.EnumerateDevices());
        Assert.False(GpuBackends.TryOpen("metal", 0, out _, out string reason));
        Assert.Contains("only available on macOS", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_The_Apple_Gpu_As_A_Gpu_Device()
    {
        IReadOnlyList<GpuDeviceInfo> devices = new MetalBackend().EnumerateDevices();
        if (devices.Count == 0)
        {
            GpuTestHelper.SkipOrFail("metal", "no Metal devices");
        }

        Assert.All(devices, d => Assert.Equal("metal", d.Backend));
        Assert.All(devices, d => Assert.False(d.IsCpuDevice));
        Assert.Equal(Enumerable.Range(0, devices.Count), devices.Select(d => d.Index));
        Assert.All(devices, d => Assert.Contains(" GB ", d.Details, StringComparison.Ordinal));
    }

    [Fact]
    public void A_Program_That_Does_Not_Compile_Reports_The_Compiler_Log_And_Leaves_Metal_Usable()
    {
        if (!MetalBackend.TryEnumerate(out List<(IntPtr Device, GpuDeviceInfo Info)> devices, out string reason))
        {
            GpuTestHelper.SkipOrFail("metal", reason);
        }

        (IntPtr device, GpuDeviceInfo info) = devices[0];
        for (int i = 1; i < devices.Count; i++)
        {
            ObjC.Release(devices[i].Device);
        }

        try
        {
            MetalException ex = Assert.Throws<MetalException>(() => new MetalDevice(device, info, "kernel void k(device int* o [[buffer(0)]]) { o[0] = ; }"));
            Assert.Contains("Metal program build failed", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            ObjC.Release(device);
        }

        Assert.True(GpuBackends.TryOpen("metal", 0, out IGpuDevice? reopened, out string openReason), openReason);
        reopened!.Dispose();
    }

    private static (IntPtr Device, GpuDeviceInfo Info) FirstDevice()
    {
        if (!MetalBackend.TryEnumerate(out List<(IntPtr Device, GpuDeviceInfo Info)> devices, out string reason))
        {
            GpuTestHelper.SkipOrFail("metal", reason);
        }

        for (int i = 1; i < devices.Count; i++)
        {
            ObjC.Release(devices[i].Device);
        }

        return devices[0];
    }

    [Fact]
    public void A_Kernel_That_Derives_Wrong_Addresses_Is_Refused_At_Open_With_The_Reason()
    {
        // A one-byte sabotage the compiler accepts: the public key prefix 0xED becomes 0xEC, so
        // every address is wrong while the kernel runs at full speed, which is exactly the failure
        // a miscompiling Metal compiler would produce.
        string sabotaged = GpuKernels.ReadMetalSource().Replace("pub[0] = 0xED;", "pub[0] = 0xEC;", StringComparison.Ordinal);
        Assert.NotEqual(GpuKernels.ReadMetalSource(), sabotaged);
        (IntPtr device, GpuDeviceInfo info) = FirstDevice();

        try
        {
            MetalException ex = Assert.Throws<MetalException>(() => new MetalDevice(device, info, sabotaged));
            Assert.Equal("self-test", ex.Operation);
            Assert.Contains($"{GpuSelfTest.Count} of {GpuSelfTest.Count} self-test addresses differ", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            ObjC.Release(device);
        }

        // The refusal leaves Metal usable, and the real kernel passes the same check.
        Assert.True(GpuBackends.TryOpen("metal", 0, out IGpuDevice? reopened, out string reason), reason);
        reopened!.Dispose();
    }

    [Fact]
    public void The_Real_Kernel_Passes_The_Self_Test()
    {
        using IGpuDevice device = GpuTestHelper.RequireDevice("metal");
        Assert.Null(GpuSelfTest.Verify(device));
    }

    [Fact]
    public void The_Self_Test_Inputs_Include_The_Known_Vector_And_Are_Distinct()
    {
        byte[] entropies = GpuSelfTest.Entropies();
        Assert.Equal(GpuSelfTest.Count * 16, entropies.Length);
        Assert.Equal(XrplVanity.Core.Seed.DecodeEntropy("sEdTuRgwYiEcubPJfRJUArVyn7AXkVj"), entropies[..16]);
        HashSet<string> distinct = new(Enumerable.Range(0, GpuSelfTest.Count).Select(i => Convert.ToHexString(entropies, i * 16, 16)));
        Assert.Equal(GpuSelfTest.Count, distinct.Count);
    }

    [Fact]
    public void A_Bad_Launch_Argument_Throws_And_Leaves_The_Device_Working()
    {
        using IGpuDevice device = GpuTestHelper.RequireDevice("metal");
        IGpuKernel add = device.GetKernel("k_add_arrays");
        using IGpuBuffer a = device.Alloc(16);

        Assert.Throws<ArgumentException>(() => device.Launch(add, 4, 4, a, a, a, "not a kernel argument"));

        // The failed encoder was ended, not left open: the next launch runs normally.
        a.CopyFrom(GpuTestHelper.AsBytes(new uint[] { 1, 2, 3, 4 }));
        device.Launch(add, 4, 4, a, a, a, 4);
        byte[] result = new byte[16];
        a.CopyTo(result);
        Assert.Equal(new uint[] { 2, 4, 6, 8 }, GpuTestHelper.AsUInts(result));
    }

    [Fact]
    public void Open_With_An_Out_Of_Range_Index_Fails_Cleanly()
    {
        if (new MetalBackend().EnumerateDevices().Count == 0)
        {
            GpuTestHelper.SkipOrFail("metal", "no Metal devices");
        }

        Assert.False(GpuBackends.TryOpen("metal", 99, out IGpuDevice? device, out string reason));
        Assert.Null(device);
        Assert.Contains("out of range", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Launches_Queue_In_Order_And_Buffer_Copies_Wait_For_Them()
    {
        using IGpuDevice device = GpuTestHelper.RequireDevice("metal");
        IGpuKernel add = device.GetKernel("k_add_arrays");
        const int n = 1 << 16;
        uint[] ones = Enumerable.Repeat(1u, n).ToArray();

        using IGpuBuffer a = device.Alloc(n * 4);
        using IGpuBuffer b = device.Alloc(n * 4);
        using IGpuBuffer c = device.Alloc(n * 4);
        a.CopyFrom(GpuTestHelper.AsBytes(ones));
        b.CopyFrom(GpuTestHelper.AsBytes(ones));

        // c = a + b, then a = c + b, then c = a + b: each launch reads what the one before wrote.
        device.Launch(add, n, 128, a, b, c, n);
        device.Launch(add, n, 128, c, b, a, n);
        device.Launch(add, n, 128, a, b, c, n);

        byte[] result = new byte[n * 4];
        c.CopyTo(result);   // no Synchronize: the copy must wait on its own
        Assert.All(GpuTestHelper.AsUInts(result), v => Assert.Equal(4u, v));
    }
}
