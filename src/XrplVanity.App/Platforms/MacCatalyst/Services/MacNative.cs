using System.Runtime.InteropServices;

namespace XrplVanity.App.Services;

/// <summary>
/// The few AppKit calls Mac Catalyst does not expose: quitting the process and bringing the app to
/// the front. NSApplication is present in every Catalyst process; it is reached through the
/// Objective-C runtime instead of an AppKit bundle plugin.
/// </summary>
internal static class MacNative
{
    private const string LibObjC = "/usr/lib/libobjc.dylib";

    [DllImport(LibObjC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(LibObjC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool argument);

    private static IntPtr SharedApplication()
    {
        IntPtr nsApplication = objc_getClass("NSApplication");
        return nsApplication == IntPtr.Zero ? IntPtr.Zero : Send(nsApplication, sel_registerName("sharedApplication"));
    }

    /// <summary>Ends the process the way the Quit menu item does. Call on the main thread.</summary>
    public static void Terminate()
    {
        IntPtr app = SharedApplication();
        if (app == IntPtr.Zero)
        {
            Environment.Exit(0);
            return;
        }

        SendPtr(app, sel_registerName("terminate:"), IntPtr.Zero);
    }

    /// <summary>Brings the app in front of other apps. Call on the main thread.</summary>
    public static void Activate()
    {
        IntPtr app = SharedApplication();
        if (app != IntPtr.Zero)
        {
            SendBool(app, sel_registerName("activateIgnoringOtherApps:"), true);
        }
    }
}
