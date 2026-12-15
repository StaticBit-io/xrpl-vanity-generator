namespace XrplVanity.App.Core.Services;

/// <summary>
/// Keeps the computer from falling asleep on its own while a search runs. It does not stop the
/// sleep a user asks for: closing a laptop's lid, the Sleep command or the power button still win.
/// </summary>
public interface IKeepAwakeService
{
    /// <summary>Whether the platform can keep the computer awake at all.</summary>
    bool IsAvailable { get; }

    /// <summary>Holds the computer awake when true and lets it sleep again when false. Idempotent; any thread.</summary>
    void SetActive(bool active);
}
