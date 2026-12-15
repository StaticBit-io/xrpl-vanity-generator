using Foundation;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Services;

/// <summary>
/// Holds a Foundation activity that disables idle system sleep and App Nap while a search runs,
/// so the search keeps its full speed with the window in the background. Only system sleep: the
/// display still dims and turns off on the user's schedule, and closing the lid still sleeps.
/// While it is held, <c>pmset -g assertions</c> lists it as PreventUserIdleSystemSleep.
/// </summary>
public sealed class MacKeepAwakeService : IKeepAwakeService
{
    private readonly object _gate = new();
    private NSObject? _activity;

    public bool IsAvailable => true;

    public void SetActive(bool active)
    {
        lock (_gate)
        {
            if (active && _activity is null)
            {
                _activity = NSProcessInfo.ProcessInfo.BeginActivity(
                    NSActivityOptions.IdleSystemSleepDisabled | NSActivityOptions.Background,
                    "XRPL Vanity is searching for addresses");
            }
            else if (!active && _activity is not null)
            {
                NSProcessInfo.ProcessInfo.EndActivity(_activity);
                _activity = null;
            }
        }
    }
}
