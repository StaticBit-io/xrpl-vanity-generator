using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace XrplVanity.Gpu.Metal;

/// <summary>
/// Apple's Metal: the GPU backend on macOS (the CLI and the Mac Catalyst app). The kernel body is
/// the one CUDA and OpenCL run, rewritten for Metal Shading Language by
/// <see cref="MetalKernelSource"/> and compiled when a device opens.
/// </summary>
public sealed class MetalBackend : IGpuBackend
{
    internal const string BackendName = "metal";

    public string Name => BackendName;

    internal static bool IsSupportedPlatform => OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();

    /// <summary>Lists every Metal device as retained handles (the caller releases them), or says why there are none.</summary>
    internal static bool TryEnumerate(out List<(IntPtr Device, GpuDeviceInfo Info)> devices, out string reason)
    {
        devices = new List<(IntPtr, GpuDeviceInfo)>();
        if (!IsSupportedPlatform)
        {
            reason = "Metal is only available on macOS";
            return false;
        }

        try
        {
            List<(IntPtr, GpuDeviceInfo)> found = devices;
            ObjC.InPool(() =>
            {
                IntPtr array = ObjC.MTLCopyAllDevices();
                if (array != IntPtr.Zero)
                {
                    nuint count = ObjC.SendNUInt(array, ObjC.Sel("count"));
                    for (nuint i = 0; i < count; i++)
                    {
                        IntPtr device = ObjC.Retain(ObjC.Send(array, ObjC.Sel("objectAtIndex:"), i));
                        found.Add((device, Describe(device, found.Count)));
                    }

                    ObjC.Release(array);
                }

                if (found.Count == 0)
                {
                    // Mac Catalyst and some sandboxes list nothing; the system default device is still there.
                    IntPtr device = ObjC.MTLCreateSystemDefaultDevice();
                    if (device != IntPtr.Zero)
                    {
                        found.Add((device, Describe(device, 0)));
                    }
                }
            });

            reason = devices.Count == 0 ? "no Metal devices" : string.Empty;
            return devices.Count > 0;
        }
        catch (DllNotFoundException ex)
        {
            reason = $"Metal.framework could not be loaded: {ex.Message}";
            return false;
        }
        catch (EntryPointNotFoundException ex)
        {
            reason = $"Metal.framework is missing an entry point: {ex.Message}";
            return false;
        }
    }

    /// <summary>MTLGPUFamilyApple1..Apple10 are 1001..1010; the highest one supported names the generation.</summary>
    private const long GpuFamilyApple1 = 1001;
    private const int NewestAppleFamily = 10;

    private static GpuDeviceInfo Describe(IntPtr device, int index)
    {
        string name = ObjC.ToManaged(ObjC.Send(device, ObjC.Sel("name"))) ?? "Metal device";
        ulong workingSet = ObjC.SendULong(device, ObjC.Sel("recommendedMaxWorkingSetSize"));
        bool unified = ObjC.SendBool(device, ObjC.Sel("hasUnifiedMemory")) != 0;
        string memory = string.Create(CultureInfo.InvariantCulture, $"{workingSet / (1024.0 * 1024 * 1024):0.#} GB {(unified ? "unified memory" : "memory")}");

        string? family = null;
        for (int f = NewestAppleFamily; f >= 1 && family is null; f--)
        {
            if (ObjC.SendBool(device, ObjC.Sel("supportsFamily:"), GpuFamilyApple1 + f - 1) != 0)
            {
                family = $"Apple{f} family";
            }
        }

        return new GpuDeviceInfo(BackendName, index, name, family is null ? memory : $"{family}, {memory}");
    }

    private static void ReleaseAll(List<(IntPtr Device, GpuDeviceInfo Info)> devices, IntPtr keep = default)
    {
        foreach ((IntPtr device, _) in devices)
        {
            if (device != keep)
            {
                ObjC.Release(device);
            }
        }
    }

    public IReadOnlyList<GpuDeviceInfo> EnumerateDevices()
    {
        if (!TryEnumerate(out List<(IntPtr Device, GpuDeviceInfo Info)> devices, out _))
        {
            return Array.Empty<GpuDeviceInfo>();
        }

        List<GpuDeviceInfo> infos = new(devices.Count);
        foreach ((_, GpuDeviceInfo info) in devices)
        {
            infos.Add(info);
        }

        ReleaseAll(devices);
        return infos;
    }

    public IGpuDevice Open(int index)
    {
        if (!TryEnumerate(out List<(IntPtr Device, GpuDeviceInfo Info)> devices, out string reason))
        {
            throw new InvalidOperationException($"Metal is not available: {reason}");
        }

        if (index < 0 || index >= devices.Count)
        {
            ReleaseAll(devices);
            throw new ArgumentOutOfRangeException(nameof(index), $"Metal device index {index} is out of range (0..{devices.Count - 1}).");
        }

        (IntPtr device, GpuDeviceInfo info) = devices[index];
        ReleaseAll(devices, keep: device);
        try
        {
            return new MetalDevice(device, info, GpuKernels.ReadMetalSource());
        }
        catch
        {
            ObjC.Release(device);
            throw;
        }
    }
}

internal sealed class MetalKernel : IGpuKernel
{
    internal MetalKernel(IntPtr pipeline, nuint maxThreadsPerThreadgroup)
    {
        Pipeline = pipeline;
        MaxThreadsPerThreadgroup = maxThreadsPerThreadgroup;
    }

    internal IntPtr Pipeline { get; }
    internal nuint MaxThreadsPerThreadgroup { get; }
}

/// <summary>
/// A shared-storage buffer: on Apple silicon the CPU and the GPU see the same memory, so copies
/// are plain memory copies. Every copy first waits for the device's queued launches, which gives
/// the same in-order guarantee the OpenCL backend's blocking reads and writes give.
/// </summary>
internal sealed class MetalBuffer : IGpuBuffer
{
    private readonly MetalDevice _owner;
    private bool _disposed;

    internal MetalBuffer(MetalDevice owner, IntPtr handle, long size)
    {
        _owner = owner;
        Handle = handle;
        Size = size;
    }

    internal IntPtr Handle { get; }
    public long Size { get; }

    private unsafe Span<byte> Contents(int length) =>
        new((void*)ObjC.Send(Handle, ObjC.Sel("contents")), length);

    public void CopyFrom(ReadOnlySpan<byte> source)
    {
        EnsureFits(source.Length);
        _owner.Synchronize();
        source.CopyTo(Contents(source.Length));
    }

    public void CopyTo(Span<byte> destination)
    {
        EnsureFits(destination.Length);
        _owner.Synchronize();
        Contents(destination.Length).CopyTo(destination);
    }

    public void Clear()
    {
        _owner.Synchronize();
        Contents(checked((int)Size)).Clear();
    }

    private void EnsureFits(int length)
    {
        if (length > Size)
        {
            throw new ArgumentOutOfRangeException(nameof(length), $"{length} bytes exceed the {Size}-byte device buffer.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _owner.Synchronize(); // a launch still reading this buffer must finish before it is freed
        }
        catch (MetalException)
        {
            // The failed launch is the caller's to report through Synchronize; freeing still proceeds.
        }

        ObjC.Release(Handle);
    }
}

internal sealed class MetalDevice : IGpuDevice
{
    private const nuint StorageModeShared = 0;
    private const long CommandBufferStatusError = 5;

    private readonly IntPtr _device;
    private readonly IntPtr _queue;
    private readonly IntPtr _library;
    private readonly Dictionary<string, MetalKernel> _kernels = new(StringComparer.Ordinal);
    /// <summary>
    /// Committed command buffers not yet waited on. Not synchronized: like every
    /// <see cref="IGpuDevice"/>, a Metal device is driven by one thread at a time (the engine's
    /// worker), and its buffers call <see cref="Synchronize"/> from that same thread.
    /// </summary>
    private readonly List<IntPtr> _pending = new();
    private bool _disposed;

    /// <summary>
    /// Compiles <paramref name="source"/>, then runs <see cref="GpuSelfTest"/>: the kernel only works
    /// around an Apple compiler defect that was seen on an M3 (see metal_shim.h), so a device whose
    /// compiler still gets the derivation wrong is refused here, with the reason, instead of
    /// searching at a normal-looking rate and never matching. Takes ownership of the retained
    /// <paramref name="device"/> handle on success.
    /// </summary>
    internal MetalDevice(IntPtr device, GpuDeviceInfo info, string source)
    {
        _device = device;
        Name = $"{info.Name} ({info.Details})";
        _queue = ObjC.Send(device, ObjC.Sel("newCommandQueue"));
        if (_queue == IntPtr.Zero)
        {
            throw new MetalException("newCommandQueue", "the device returned no command queue");
        }

        try
        {
            _library = Compile(source);
            string? mismatch = GpuSelfTest.Verify(this);
            if (mismatch is not null)
            {
                throw new MetalException("self-test", $"the Metal compiler produced a kernel that derives wrong addresses on this device; it is not used. {mismatch}");
            }
        }
        catch
        {
            try
            {
                Synchronize(); // nothing may still be running when the queue and pipelines go
            }
            catch (MetalException)
            {
                // Already failing; the original exception is the one to report.
            }

            ReleaseNative();
            throw;
        }
    }

    public string Backend => MetalBackend.BackendName;
    public string Name { get; }
    public bool IsCpuDevice => false;

    private IntPtr Compile(string source) => ObjC.InPool(() =>
    {
        IntPtr text = ObjC.NewString(source);
        IntPtr options = ObjC.Send(ObjC.Send(ObjC.Class("MTLCompileOptions"), ObjC.Sel("alloc")), ObjC.Sel("init"));
        try
        {
            IntPtr library = ObjC.Send(_device, ObjC.Sel("newLibraryWithSource:options:error:"), text, options, out IntPtr error);
            if (library == IntPtr.Zero)
            {
                throw new MetalException("newLibraryWithSource", "Metal program build failed:\n" + ObjC.Describe(error, "<no build log>"));
            }

            return library;
        }
        finally
        {
            ObjC.Release(options);
            ObjC.Release(text);
        }
    });

    public IGpuKernel GetKernel(string name)
    {
        if (_kernels.TryGetValue(name, out MetalKernel? cached))
        {
            return cached;
        }

        MetalKernel kernel = ObjC.InPool(() =>
        {
            IntPtr text = ObjC.NewString(name);
            IntPtr function;
            try
            {
                function = ObjC.Send(_library, ObjC.Sel("newFunctionWithName:"), text);
            }
            finally
            {
                ObjC.Release(text);
            }

            if (function == IntPtr.Zero)
            {
                throw new MetalException($"newFunctionWithName({name})", "no such kernel in the Metal library");
            }

            try
            {
                IntPtr pipeline = ObjC.Send(_device, ObjC.Sel("newComputePipelineStateWithFunction:error:"), function, out IntPtr error);
                if (pipeline == IntPtr.Zero)
                {
                    throw new MetalException($"newComputePipelineState({name})", ObjC.Describe(error, "pipeline creation failed"));
                }

                nuint max = ObjC.SendNUInt(pipeline, ObjC.Sel("maxTotalThreadsPerThreadgroup"));
                return new MetalKernel(pipeline, max == 0 ? 1 : max);
            }
            finally
            {
                ObjC.Release(function);
            }
        });

        _kernels[name] = kernel;
        return kernel;
    }

    public IGpuBuffer Alloc(long bytes)
    {
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "A buffer size cannot be negative.");
        }

        // Metal refuses zero-length buffers; the interface allows them, so round up to one byte.
        IntPtr handle = ObjC.Send(_device, ObjC.Sel("newBufferWithLength:options:"), (nuint)Math.Max(1, bytes), StorageModeShared);
        if (handle == IntPtr.Zero)
        {
            throw new MetalException("newBufferWithLength", $"could not allocate {bytes} bytes");
        }

        return new MetalBuffer(this, handle, bytes);
    }

    public void Launch(IGpuKernel kernel, int threads, int blockSize, params object[] args)
    {
        if (blockSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(blockSize), "blockSize must be positive.");
        }

        if (threads <= 0)
        {
            return;
        }

        MetalKernel k = (MetalKernel)kernel;
        ObjC.InPool(() =>
        {
            IntPtr commandBuffer = ObjC.Send(_queue, ObjC.Sel("commandBuffer"));
            IntPtr encoder = ObjC.Send(commandBuffer, ObjC.Sel("computeCommandEncoder"));
            try
            {
                ObjC.SendVoid(encoder, ObjC.Sel("setComputePipelineState:"), k.Pipeline);
                for (int i = 0; i < args.Length; i++)
                {
                    SetArg(encoder, (nuint)i, args[i]);
                }

                nuint local = Math.Min((nuint)blockSize, k.MaxThreadsPerThreadgroup);
                nuint groups = ((nuint)threads + local - 1) / local;
                ObjC.SendVoid(encoder, ObjC.Sel("dispatchThreadgroups:threadsPerThreadgroup:"), new ObjC.MTLSize(groups), new ObjC.MTLSize(local));
            }
            finally
            {
                // Metal asserts when an encoder is released while still encoding. On a bad argument
                // the command buffer is ended but never committed, so nothing runs.
                ObjC.SendVoid(encoder, ObjC.Sel("endEncoding"));
            }

            ObjC.SendVoid(commandBuffer, ObjC.Sel("commit"));
            _pending.Add(ObjC.Retain(commandBuffer));
        });
    }

    private static unsafe void SetArg(IntPtr encoder, nuint index, object value)
    {
        IntPtr setBytes = ObjC.Sel("setBytes:length:atIndex:");
        switch (value)
        {
            case MetalBuffer buffer: ObjC.SendVoid(encoder, ObjC.Sel("setBuffer:offset:atIndex:"), buffer.Handle, 0, index); break;
            case ulong u64: ObjC.SendVoid(encoder, setBytes, (IntPtr)(&u64), 8, index); break;
            case long i64: ObjC.SendVoid(encoder, setBytes, (IntPtr)(&i64), 8, index); break;
            case int i32: ObjC.SendVoid(encoder, setBytes, (IntPtr)(&i32), 4, index); break;
            case uint u32: ObjC.SendVoid(encoder, setBytes, (IntPtr)(&u32), 4, index); break;
            case byte b: ObjC.SendVoid(encoder, setBytes, (IntPtr)(&b), 1, index); break;
            default: throw new ArgumentException($"Unsupported kernel argument type {value?.GetType().Name ?? "null"} at index {index}.");
        }
    }

    /// <summary>Waits for every committed launch, then throws if any of them ended in error.</summary>
    public void Synchronize()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        string? failure = null;
        ObjC.InPool(() =>
        {
            foreach (IntPtr commandBuffer in _pending)
            {
                ObjC.SendVoid(commandBuffer, ObjC.Sel("waitUntilCompleted"));
                if (failure is null && ObjC.SendLong(commandBuffer, ObjC.Sel("status")) == CommandBufferStatusError)
                {
                    failure = ObjC.Describe(ObjC.Send(commandBuffer, ObjC.Sel("error")), "the command buffer failed");
                }

                ObjC.Release(commandBuffer);
            }
        });
        _pending.Clear();

        if (failure is not null)
        {
            throw new MetalException("commandBuffer", failure);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            Synchronize();
        }
        catch (MetalException)
        {
            // Tearing down after a failed launch: the failure was already reported, or is moot.
        }

        ReleaseNative();
        ObjC.Release(_device);
    }

    /// <summary>Everything this object created; the device handle is the caller's until construction succeeds.</summary>
    private void ReleaseNative()
    {
        foreach (MetalKernel kernel in _kernels.Values)
        {
            ObjC.Release(kernel.Pipeline);
        }

        _kernels.Clear();
        ObjC.Release(_library);
        ObjC.Release(_queue);
    }
}
