namespace XrplVanity.App.Core.Services;

/// <summary>
/// What the native window around the page looks like, so the shared layout can make room for it.
/// The host registers one instance; the layout turns it into classes on the shell.
/// </summary>
/// <param name="TitleBarOverlay">
/// The page runs up under a transparent title bar (macOS: the traffic lights sit over the top-left
/// corner), so the top strip must stay clear of controls.
/// </param>
/// <param name="Mica">
/// The window paints a Mica backdrop (Windows 11) and the page must leave its own background
/// transparent where the backdrop is meant to show.
/// </param>
public sealed record WindowChrome(bool TitleBarOverlay = false, bool Mica = false)
{
    /// <summary>An ordinary opaque window with its own title bar: nothing to make room for.</summary>
    public static WindowChrome Plain { get; } = new();

    /// <summary>The classes the shell carries, e.g. "chrome-overlay chrome-mica"; empty for <see cref="Plain"/>.</summary>
    public string ShellClasses => string.Join(' ', new[]
    {
        TitleBarOverlay ? "chrome-overlay" : null,
        Mica ? "chrome-mica" : null,
    }.Where(c => c is not null));
}
