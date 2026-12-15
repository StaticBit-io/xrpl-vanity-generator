using System.Runtime.InteropServices;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Services;

/// <summary>
/// Asks Windows to keep the system out of idle sleep while a search runs (ES_SYSTEM_REQUIRED, not
/// ES_DISPLAY_REQUIRED: the screen still turns off on the user's schedule; the lid, the Sleep
/// command and the power button still win). The execution state belongs to the thread that set it,
/// so it is always set and cleared on the UI thread, which lives as long as the app. While it is
/// held, <c>powercfg /requests</c> lists the app under SYSTEM.
/// </summary>
public sealed class WindowsKeepAwakeService : IKeepAwakeService
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    public bool IsAvailable => true;

    public void SetActive(bool active) =>
        MainThread.BeginInvokeOnMainThread(() =>
            SetThreadExecutionState(active ? EsContinuous | EsSystemRequired : EsContinuous));

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
