using System;
using System.Runtime.InteropServices;
using System.Text;

namespace XrplVanity.Gpu.Metal;

/// <summary>
/// The few Objective-C runtime entry points the Metal backend needs, called directly so the
/// library stays a plain net10.0 assembly with no native shim to build or sign: the same code
/// runs in the CLI on macOS and inside the Mac Catalyst app. objc_msgSend is not variadic on
/// arm64 or x86-64; each overload below declares the exact signature of the method it calls.
/// The library names resolve through <see cref="NativeLibraries"/>.
/// </summary>
internal static class ObjC
{
    private const string Lib = "objc";
    private const string MetalLib = "metal";

    static ObjC() => NativeLibraries.EnsureResolverInstalled();

    [StructLayout(LayoutKind.Sequential)]
    internal struct MTLSize
    {
        public nuint Width;
        public nuint Height;
        public nuint Depth;

        public MTLSize(nuint width)
        {
            Width = width;
            Height = 1;
            Depth = 1;
        }
    }

    [DllImport(Lib)] internal static extern IntPtr objc_getClass(string name);
    [DllImport(Lib)] internal static extern IntPtr sel_registerName(string name);
    [DllImport(Lib)] internal static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(Lib)] internal static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(MetalLib)] internal static extern IntPtr MTLCreateSystemDefaultDevice();
    [DllImport(MetalLib)] internal static extern IntPtr MTLCopyAllDevices();

    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector, nuint a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr a, out IntPtr error);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr a, IntPtr b, out IntPtr error);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern IntPtr Send(IntPtr receiver, IntPtr selector, nuint a, nuint b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern void SendVoid(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr a, nuint b, nuint c);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern void SendVoid(IntPtr receiver, IntPtr selector, MTLSize a, MTLSize b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern nuint SendNUInt(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern ulong SendULong(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern long SendLong(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern byte SendBool(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] internal static extern byte SendBool(IntPtr receiver, IntPtr selector, long a);

    internal static IntPtr Sel(string name) => sel_registerName(name);

    internal static IntPtr Class(string name) => objc_getClass(name);

    internal static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero)
        {
            SendVoid(obj, Sel("release"));
        }
    }

    internal static IntPtr Retain(IntPtr obj) => obj == IntPtr.Zero ? obj : Send(obj, Sel("retain"));

    /// <summary>A retained NSString (+1): the caller releases it.</summary>
    internal static unsafe IntPtr NewString(string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        IntPtr alloc = Send(Class("NSString"), Sel("alloc"));
        fixed (byte* p = utf8)
        {
            // initWithBytes:length:encoding: (NSUTF8StringEncoding = 4) does not need a terminator.
            return SendInitBytes(alloc, Sel("initWithBytes:length:encoding:"), (IntPtr)p, (nuint)utf8.Length, 4);
        }
    }

    [DllImport(Lib, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendInitBytes(IntPtr receiver, IntPtr selector, IntPtr bytes, nuint length, nuint encoding);

    internal static string? ToManaged(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero)
        {
            return null;
        }

        IntPtr utf8 = Send(nsString, Sel("UTF8String"));
        return Marshal.PtrToStringUTF8(utf8);
    }

    /// <summary>An NSError's localizedDescription, or a fallback when there is none.</summary>
    internal static string Describe(IntPtr nsError, string fallback)
    {
        if (nsError == IntPtr.Zero)
        {
            return fallback;
        }

        return ToManaged(Send(nsError, Sel("localizedDescription"))) ?? fallback;
    }

    /// <summary>Runs <paramref name="action"/> inside an autorelease pool, so autoreleased results do not accumulate on threads that have none.</summary>
    internal static T InPool<T>(Func<T> action)
    {
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            return action();
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    internal static void InPool(Action action)
    {
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            action();
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }
}
