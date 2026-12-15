using System;

namespace XrplVanity.Gpu.Metal;

/// <summary>A Metal call that failed: library compilation, pipeline creation, or a command buffer that ended in error.</summary>
public sealed class MetalException : Exception
{
    public MetalException(string operation, string message)
        : base($"{operation}: {message}")
    {
        Operation = operation;
    }

    public string Operation { get; }
}
