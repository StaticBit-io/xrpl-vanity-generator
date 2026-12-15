using System;
using System.Collections.Generic;
using System.IO;
using XrplVanity.Core;
using XrplVanity.Gpu;

namespace XrplVanity.Cli;

public sealed class CliOptions
{
    public required IReadOnlyList<(MatchPosition Position, string Pattern)> Patterns { get; init; }
    public required IReadOnlyList<(string Starts, string Ends, bool NearStart)> Pairs { get; init; }
    public bool CaseSensitive { get; init; }
    public bool Gpu { get; init; }
    public int Threads { get; init; } = Environment.ProcessorCount;
    public bool ThreadsSpecified { get; init; }
    public string? OutFile { get; init; }
    public int? Count { get; init; }
    public string? ListFile { get; init; }
    public int ListMinLength { get; init; } = 4;
    public string? Backend { get; init; }
    public int? Device { get; init; }
    public bool ListDevices { get; init; }
    public string? GpuDevices { get; init; }
    public int GpuDuty { get; init; } = DutyCycle.Full;

    public static CliOptions Parse(string[] args)
    {
        List<(MatchPosition, string)> patterns = new();
        List<(string, string, bool)> pairs = new();
        bool caseSensitive = false;
        bool gpu = false;
        int threads = Environment.ProcessorCount;
        bool threadsSpecified = false;
        string? outFile = null;
        int? count = null;
        string? listFile = null;
        int listMinLength = 4;
        string? backend = null;
        int? device = null;
        bool listDevices = false;
        string? gpuDevices = null;
        int gpuDuty = DutyCycle.Full;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--starts":
                    patterns.Add((MatchPosition.Starts, Next(args, ref i, arg)));
                    break;
                case "--near-start":
                    patterns.Add((MatchPosition.NearStart, Next(args, ref i, arg)));
                    break;
                case "--ends":
                    patterns.Add((MatchPosition.Ends, Next(args, ref i, arg)));
                    break;
                case "--contains":
                    patterns.Add((MatchPosition.Contains, Next(args, ref i, arg)));
                    break;
                case "--starts-ends":
                    pairs.Add(ParsePair(Next(args, ref i, arg), arg, nearStart: false));
                    break;
                case "--near-starts-ends":
                    pairs.Add(ParsePair(Next(args, ref i, arg), arg, nearStart: true));
                    break;
                case "--case-sensitive":
                    caseSensitive = true;
                    break;
                case "--gpu":
                    gpu = true;
                    break;
                case "--threads":
                    threads = NextInt(args, ref i, arg);
                    threadsSpecified = true;
                    break;
                case "--out":
                    outFile = Next(args, ref i, arg);
                    break;
                case "--count":
                    count = NextInt(args, ref i, arg);
                    break;
                case "--list":
                    listFile = Next(args, ref i, arg);
                    // optional numeric min length may follow
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], out int min))
                    {
                        listMinLength = min;
                        i++;
                    }
                    break;
                case "--backend":
                    backend = Next(args, ref i, arg);
                    if (!string.Equals(backend, "cuda", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(backend, "opencl", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(backend, "metal", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException("Option '--backend' must be 'cuda', 'opencl' or 'metal'.");
                    }

                    backend = backend.ToLowerInvariant();
                    break;
                case "--device":
                    device = NextInt(args, ref i, arg);
                    if (device < 0)
                    {
                        throw new ArgumentException("Option '--device' must be a non-negative whole number.");
                    }

                    break;
                case "--list-devices":
                    listDevices = true;
                    break;
                case "--gpu-duty":
                    gpuDuty = NextInt(args, ref i, arg);
                    if (gpuDuty < 1 || gpuDuty > DutyCycle.Full)
                    {
                        throw new ArgumentException("Option '--gpu-duty' must be a whole number from 1 to 100.");
                    }

                    break;
                case "--gpu-devices":
                    gpuDevices = Next(args, ref i, arg);
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"Unknown option '{arg}'.");
                    }
                    patterns.Add((MatchPosition.Starts, arg));
                    break;
            }
        }

        if (gpuDevices is not null && (backend is not null || device is not null))
        {
            throw new ArgumentException("Use either --gpu-devices or --backend/--device, not both.");
        }

        if (backend is not null || device is not null)
        {
            gpu = true;
        }

        if (gpuDevices is not null)
        {
            gpu = true;
        }

        return new CliOptions
        {
            Patterns = patterns,
            Pairs = pairs,
            CaseSensitive = caseSensitive,
            Gpu = gpu,
            Threads = threads,
            ThreadsSpecified = threadsSpecified,
            OutFile = outFile,
            Count = count,
            ListFile = listFile,
            ListMinLength = listMinLength,
            Backend = backend,
            Device = device,
            ListDevices = listDevices,
            GpuDevices = gpuDevices,
            GpuDuty = gpuDuty,
        };
    }

    private static string Next(string[] args, ref int i, string option)
    {
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"Option '{option}' requires a value.");
        }

        return args[++i];
    }

    private static (string, string, bool) ParsePair(string value, string option, bool nearStart)
    {
        string[] halves = value.Split(':');
        if (halves.Length != 2 || halves[0].Trim().Length == 0 || halves[1].Trim().Length == 0)
        {
            throw new ArgumentException($"Option '{option}' needs PREFIX:SUFFIX, for example abc:xyz.");
        }

        return (halves[0].Trim(), halves[1].Trim(), nearStart);
    }

    private static int NextInt(string[] args, ref int i, string option)
    {
        string value = Next(args, ref i, option);
        if (!int.TryParse(value, out int result))
        {
            throw new ArgumentException($"Option '{option}' requires a whole number, but got '{value}'.");
        }

        return result;
    }
}
