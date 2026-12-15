using System;
using System.Collections.Generic;
using XrplVanity.Gpu.Cuda;
using XrplVanity.Gpu.Metal;
using XrplVanity.Gpu.OpenCl;

namespace XrplVanity.Gpu;

public static class GpuBackends
{
    /// <summary>
    /// Preference order: CUDA first (verified, fastest on NVIDIA), then OpenCL, then Metal. Each
    /// enumerates nothing where it does not exist: CUDA and OpenCL on macOS, Metal elsewhere.
    /// </summary>
    public static IReadOnlyList<IGpuBackend> All { get; } = new IGpuBackend[] { new CudaBackend(), new OpenClBackend(), new MetalBackend() };

    public static bool TryOpenFirst(out IGpuDevice? device, out string reason) => TryOpenFirst(All, out device, out reason);

    public static bool TryOpen(string backendName, int index, out IGpuDevice? device, out string reason) =>
        TryOpen(All, backendName, index, out device, out reason);

    /// <summary>
    /// Testable core of <see cref="TryOpenFirst(out IGpuDevice?, out string)"/>: takes the backend
    /// list as a parameter so tests can substitute a fake backend that fails deterministically.
    /// </summary>
    internal static bool TryOpenFirst(IReadOnlyList<IGpuBackend> backends, out IGpuDevice? device, out string reason) =>
        TryOpenFirst(backends, out device, out _, out reason);

    /// <summary>
    /// Same as <see cref="TryOpenFirst(IReadOnlyList{IGpuBackend}, out IGpuDevice?, out string)"/>
    /// but also reports the concrete <see cref="DeviceSelector"/> of the device it opened, for
    /// callers (namely <see cref="MultiDeviceSearch"/> resolving <see cref="DeviceSelector.FirstAvailable"/>)
    /// that need to know which backend/index was actually picked.
    /// </summary>
    internal static bool TryOpenFirst(IReadOnlyList<IGpuBackend> backends, out IGpuDevice? device, out DeviceSelector? selector, out string reason)
    {
        List<string> reasons = new();
        foreach (IGpuBackend backend in backends)
        {
            if (backend.EnumerateDevices().Count > 0)
            {
                try
                {
                    device = backend.Open(0);
                    selector = new DeviceSelector(backend.Name, 0);
                    reason = string.Empty;
                    return true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException or CudaException or OpenClException or MetalException)
                {
                    reasons.Add($"{backend.Name}: {ex.Message}");
                }
            }
            else
            {
                reasons.Add($"{backend.Name}: no devices");
            }
        }

        device = null;
        selector = null;
        reason = string.Join("; ", reasons);
        return false;
    }

    /// <summary>
    /// Testable core of <see cref="TryOpen(string, int, out IGpuDevice?, out string)"/>: takes the
    /// backend list as a parameter so tests can substitute a fake backend that fails deterministically.
    /// </summary>
    internal static bool TryOpen(IReadOnlyList<IGpuBackend> backends, string backendName, int index, out IGpuDevice? device, out string reason)
    {
        IGpuBackend? backend = null;
        foreach (IGpuBackend candidate in backends)
        {
            if (string.Equals(candidate.Name, backendName, StringComparison.OrdinalIgnoreCase))
            {
                backend = candidate;
                break;
            }
        }

        if (backend is null)
        {
            device = null;
            reason = $"unknown backend '{backendName}' (known: cuda, opencl, metal)";
            return false;
        }

        try
        {
            device = backend.Open(index);
            reason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException or CudaException or OpenClException or MetalException)
        {
            device = null;
            reason = ex.Message;
            return false;
        }
    }
}
