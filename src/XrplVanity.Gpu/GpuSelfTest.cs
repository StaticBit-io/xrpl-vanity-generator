using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using XrplVanity.Core;

namespace XrplVanity.Gpu;

/// <summary>
/// A known-answer check run on a device before it is used: a small batch of fixed entropies is
/// derived on the device and compared, address for address, with the CPU reference. A device whose
/// compiler gets the derivation wrong would otherwise search at a normal-looking rate and never
/// report a match (every hit is re-verified on the CPU and dropped), so the user would wait forever.
/// </summary>
internal static class GpuSelfTest
{
    /// <summary>Addresses compared; one launch of this size takes a few milliseconds on any GPU.</summary>
    internal const int Count = 256;

    /// <summary>The known vector GpuPipelineTests also pins: entropy of sEdTuRgwYiEcubPJfRJUArVyn7AXkVj.</summary>
    private const string KnownSeed = "sEdTuRgwYiEcubPJfRJUArVyn7AXkVj";

    /// <summary>Entropy 0 is the known vector; the rest are SHA-256(LE32(i)) truncated, so every run checks the same inputs.</summary>
    internal static byte[] Entropies()
    {
        byte[] entropies = new byte[Count * 16];
        Seed.DecodeEntropy(KnownSeed).CopyTo(entropies, 0);
        Span<byte> counter = stackalloc byte[4];
        for (int i = 1; i < Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(counter, i);
            SHA256.HashData(counter).AsSpan(0, 16).CopyTo(entropies.AsSpan(i * 16, 16));
        }

        return entropies;
    }

    /// <summary>
    /// Derives <see cref="Count"/> addresses on <paramref name="device"/> and returns null when every
    /// one equals the CPU reference, or a description of the first mismatch.
    /// </summary>
    internal static string? Verify(IGpuDevice device)
    {
        byte[] entropies = Entropies();
        byte[] output = new byte[Count * 36];
        using (IGpuBuffer table = device.Alloc(256 * 96))
        using (IGpuBuffer input = device.Alloc(entropies.Length))
        using (IGpuBuffer records = device.Alloc(output.Length))
        {
            device.Launch(device.GetKernel("k_build_base_table"), 256, 128, table);
            input.CopyFrom(entropies);
            device.Launch(device.GetKernel("k_derive_address"), Count, 128, input, records, Count, table);
            device.Synchronize();
            records.CopyTo(output);
        }

        BouncyCastleDeriver cpu = new();
        Span<char> expected = stackalloc char[40];
        int wrong = 0;
        string? first = null;
        for (int i = 0; i < Count; i++)
        {
            int expectedLength = cpu.DeriveAddress(entropies.AsSpan(i * 16, 16), expected);
            int length = output[i * 36];
            string actual = length is >= 1 and <= 35 ? Encoding.ASCII.GetString(output, i * 36 + 1, length) : $"<invalid length {length}>";
            if (!actual.AsSpan().SequenceEqual(expected[..expectedLength]))
            {
                wrong++;
                first ??= $"entropy #{i}: device {actual}, CPU {expected[..expectedLength].ToString()}";
            }
        }

        return wrong == 0 ? null : $"{wrong} of {Count} self-test addresses differ from the CPU reference ({first})";
    }
}
