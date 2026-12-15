using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace XrplVanity.Gpu.Metal;

/// <summary>
/// Turns the shared kernel body into Metal Shading Language. The body is the one CUDA and
/// OpenCL compile, and its hash is stamped into the checked-in PTX, so it is not edited for
/// Metal; the two differences MSL insists on are applied here instead, mechanically, and
/// everything else is the same source the other backends run. See metal_shim.h.
/// </summary>
internal static partial class MetalKernelSource
{
    /// <summary>The types the body ever points at.</summary>
    private const string PointeeTypes = "u8|u32|u64|i8|char|Fe|Pt|Precomp";

    /// <summary>A pointer type with no address space: not preceded by GLOBAL or CONSTANT (with or without const).</summary>
    [GeneratedRegex(@"(?<!\b(?:GLOBAL|CONSTANT)\s+(?:const\s+)?)\b((?:const\s+)?(?:" + PointeeTypes + @")\s*\*)")]
    private static partial Regex PrivatePointer();

    /// <summary>The body's own fe_mul and fe_sqr definitions, which metal_field.h replaces.</summary>
    [GeneratedRegex(@"^DEVICE void (fe_mul|fe_sqr)\(([^)]*)\)\n\{.*?^\}\n", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FieldMultiply();

    [GeneratedRegex(@"\bKERNEL\s+void\s+(\w+)\s*\(([^)]*)\)")]
    private static partial Regex KernelSignature();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^(?:const\s+)?(\w+)\s+(\w+)$")]
    private static partial Regex Scalar();

    [GeneratedRegex(@"(\w+)$")]
    private static partial Regex TrailingName();

    /// <summary>The kernel names the generated entry points carry, in source order.</summary>
    internal static IReadOnlyList<string> KernelNames(string body)
    {
        List<string> names = new();
        foreach (System.Text.RegularExpressions.Match m in KernelSignature().Matches(body))
        {
            names.Add(m.Groups[1].Value);
        }

        return names;
    }

    /// <summary>
    /// The complete Metal program: the shim, the body with fe_mul and fe_sqr delegating to
    /// <paramref name="field"/> (metal_field.h, spliced in where the body defined fe_mul), the
    /// address spaces made explicit, and one entry point per kernel.
    /// </summary>
    internal static string Build(string shim, string field, string body)
    {
        string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        string spliced = SpliceField(normalized, field.Replace("\r\n", "\n", StringComparison.Ordinal));
        string qualified = PrivatePointer().Replace(spliced, "thread $1");

        StringBuilder entries = new();
        entries.Append("\n// ---- generated Metal entry points ----\n");
        string rewritten = KernelSignature().Replace(qualified, m =>
        {
            string name = m.Groups[1].Value;
            string parameters = Whitespace().Replace(m.Groups[2].Value, " ").Trim();
            AppendEntry(entries, name, parameters);
            return $"KERNEL void {name}__impl(uint __gid, {parameters})";
        });

        return shim.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n" + rewritten + entries.ToString();
    }

    /// <summary>
    /// Replaces the body's fe_mul and fe_sqr with one-line forwards to fe32_mul and fe32_sqr,
    /// inlined (metal_shim.h keeps every other DEVICE function out of line), and puts the
    /// Metal field code in front of the first. Throws when the body no longer defines both
    /// exactly once: a silent miss would run the slow and, inlined, miscompiled versions.
    /// </summary>
    private static string SpliceField(string body, string field)
    {
        HashSet<string> replaced = new(StringComparer.Ordinal);
        string result = FieldMultiply().Replace(body, m =>
        {
            string name = m.Groups[1].Value;
            if (!replaced.Add(name))
            {
                throw new InvalidOperationException($"The kernel body defines {name} more than once.");
            }

            string parameters = m.Groups[2].Value;
            string arguments = name == "fe_mul" ? "r, a, b" : "r, a";
            string forward = $"static inline __attribute__((always_inline)) void {name}({parameters}) {{ fe32_{name[3..]}({arguments}); }}\n";
            return name == "fe_mul" ? field + "\n" + forward : forward;
        });

        if (!replaced.Contains("fe_mul") || !replaced.Contains("fe_sqr"))
        {
            throw new InvalidOperationException("The kernel body no longer defines fe_mul and fe_sqr in the form MetalKernelSource replaces; update the splice.");
        }

        if (result.IndexOf("fe32_sqr(r, a)", StringComparison.Ordinal) < result.IndexOf("static inline void fe32_sqr", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("fe_sqr is defined before fe_mul in the kernel body; the Metal field code would follow its first use.");
        }

        return result;
    }

    private static void AppendEntry(StringBuilder entries, string name, string parameters)
    {
        List<string> declared = new();
        List<string> passed = new();
        string[] items = parameters.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < items.Length; i++)
        {
            string item = items[i];
            if (item.Contains('*', StringComparison.Ordinal))
            {
                if (!item.StartsWith("GLOBAL ", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Kernel {name}: pointer parameter '{item}' is not GLOBAL; a Metal entry point can only bind device buffers.");
                }

                declared.Add("device " + item["GLOBAL ".Length..] + $" [[buffer({i})]]");
                passed.Add(TrailingName().Match(item).Groups[1].Value);
            }
            else
            {
                System.Text.RegularExpressions.Match scalar = Scalar().Match(item);
                if (!scalar.Success)
                {
                    throw new InvalidOperationException($"Kernel {name}: cannot bind parameter '{item}'.");
                }

                declared.Add($"constant {scalar.Groups[1].Value}& {scalar.Groups[2].Value} [[buffer({i})]]");
                passed.Add(scalar.Groups[2].Value);
            }
        }

        entries.Append("kernel void ").Append(name).Append('(')
            .Append(string.Join(", ", declared))
            .Append(declared.Count > 0 ? ", " : string.Empty)
            .Append("uint __gid [[thread_position_in_grid]])\n{\n    ")
            .Append(name).Append("__impl(__gid")
            .Append(passed.Count > 0 ? ", " : string.Empty)
            .Append(string.Join(", ", passed))
            .Append(");\n}\n");
    }
}
