namespace XrplVanity.App.Core.Services;

public enum CloseBehavior { Ask, MinimizeToTray, Exit }

public interface IWindowService
{
    void ShowWindow();
    void HideToTray();
    void Exit();

    /// <summary>The folder where settings and results are persisted.</summary>
    string DataFolder { get; }

    /// <summary>Opens <see cref="DataFolder"/> in the platform file explorer.</summary>
    void OpenDataFolder();

    /// <summary>Raised when the user presses the window's close button; the handler decides what happens.</summary>
    event Action? CloseRequested;

    /// <summary>
    /// Whether closing the window is a choice between hiding to the tray and exiting. False where
    /// the platform has no tray for the app (macOS): there the close button always quits, and the
    /// setting is not shown.
    /// </summary>
    bool HasCloseChoice => true;
}
