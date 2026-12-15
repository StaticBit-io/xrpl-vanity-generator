using Microsoft.Extensions.DependencyInjection;
using UIKit;
using CoreGraphics;
using Foundation;
using XrplVanity.App.Core.Services;
using XrplVanity.App.Core.Storage;
using XrplVanity.App.Core.ViewModels;

namespace XrplVanity.App.Services;

/// <summary>
/// The Mac window. There is no tray on macOS, so the close button quits, as it does for a
/// single-window utility: the search is stopped and a copied seed is cleared before the process ends.
/// </summary>
public sealed class MacWindowService : IWindowService
{
    private const int MinimumWidth = 900;
    private const int MinimumHeight = 600;
    private static readonly TimeSpan SaveSizeDebounce = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    private readonly IServiceProvider _services;
    private readonly ISettingsStore _settingsStore;
    private readonly Timer _saveSizeTimer;
    private readonly object _gate = new();
    private Window? _window;
    private (int Width, int Height)? _pendingSize;
    private bool _exiting;

    public MacWindowService(IServiceProvider services, ISettingsStore settingsStore)
    {
        _services = services;
        _settingsStore = settingsStore;
        _saveSizeTimer = new Timer(_ => FlushPendingSize(), null, Timeout.Infinite, Timeout.Infinite);
    }

#pragma warning disable CS0067 // Never raised: the close button always quits on macOS.
    public event Action? CloseRequested;
#pragma warning restore CS0067

    public bool HasCloseChoice => false;

    /// <summary>
    /// ~/Library/Application Support/io.staticbit.vanity. Not FileSystem.AppDataDirectory: for an
    /// app outside the sandbox that is ~/Library itself, which would scatter settings.json and
    /// results.dat among every other app's folders.
    /// </summary>
    public static string AppDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "io.staticbit.vanity");

    public string DataFolder => AppDataFolder;

    public void Attach(Window window)
    {
        _window = window;
        AppSettings settings = _settingsStore.Load();
        window.MinimumWidth = MinimumWidth;
        window.MinimumHeight = MinimumHeight;
        double width = Math.Max(settings.WindowWidth, MinimumWidth);
        double height = Math.Max(settings.WindowHeight, MinimumHeight);

        // On Catalyst the MAUI size properties do not reach a scene that is still being set up,
        // so the frame is requested from the scene itself once the window is first activated.
        // Size tracking starts only after that, so the restore is not mistaken for a user resize.
        void OnActivated(object? sender, EventArgs e)
        {
            window.Activated -= OnActivated;
            UnifyTitleBar(window);
            _ = RestoreSizeAsync();
        }

        async Task RestoreSizeAsync()
        {
            // At activation the scene is not placed yet (its frame is still at the origin) and
            // AppKit's own placement replaces a frame requested now; a beat later it sticks.
            await Task.Delay(250);
            await MainThread.InvokeOnMainThreadAsync(() => RequestFrame(window, width, height));
            await Task.Delay(250);
            window.SizeChanged += OnSizeChanged;
        }

        // As early as the scene exists, so the window never shows a title bar it then loses.
        window.Created += (_, _) => UnifyTitleBar(window);
        window.Activated += OnActivated;
        window.Destroying += (_, _) => Exit();

        // A click on a match banner brings the window back, as the tray toast does on Windows.
        MacNotificationService? notifications = _services.GetService<MacNotificationService>();
        if (notifications is not null)
        {
            notifications.Activated += ShowWindow;
        }
    }

    /// <summary>
    /// A unified, title-less window as Safari and Notes have: the page runs up under the traffic
    /// lights and the window title is not drawn (the page's own header names the app). The title
    /// stays set for the Window menu, Mission Control and VoiceOver. Catalyst still draws the title
    /// bar's translucent band over the top ~30 pt (titlebarAppearsTransparent on the NSWindow does
    /// not remove it), so the page keeps its controls below that band (WindowChrome.TitleBarOverlay)
    /// and the band stays what it is natively: the place to drag the window from.
    /// </summary>
    private static void UnifyTitleBar(Window window)
    {
        if (window.Handler?.PlatformView is not UIWindow { WindowScene: { Titlebar: { } titlebar } })
        {
            return;
        }

        titlebar.TitleVisibility = UITitlebarTitleVisibility.Hidden;
        titlebar.Toolbar = null;
        titlebar.SeparatorStyle = UITitlebarSeparatorStyle.None;
    }

    private static void RequestFrame(Window window, double width, double height)
    {
        if (window.Handler?.PlatformView is not UIWindow { WindowScene: UIWindowScene scene })
        {
            return;
        }

        // Centred on the screen the window is on, and clamped so a large saved size fits a small one.
        CGRect screen = scene.Screen.Bounds;
        nfloat w = (nfloat)Math.Min(width, screen.Width);
        nfloat h = (nfloat)Math.Min(height, screen.Height);
        CGRect frame = new((screen.Width - w) / 2, (screen.Height - h) / 2, w, h);
        scene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesMac(frame), _ => { });
    }

    public void ShowWindow() => MainThread.BeginInvokeOnMainThread(MacNative.Activate);

    // No tray to hide into; HasCloseChoice keeps the UI from offering it.
    public void HideToTray() => Exit();

    public void Exit()
    {
        lock (_gate)
        {
            if (_exiting)
            {
                return;
            }

            _exiting = true;
        }

        FlushPendingSize();
        _services.GetService<SearchViewModel>()?.Stop();
        _ = TearDownAndQuitAsync();
    }

    private async Task TearDownAndQuitAsync()
    {
        Task teardown = Task.Run(() => _services.GetService<SearchViewModel>()?.Dispose());
        Task clipboard = _services.GetService<IClipboardService>()?.ClearPendingSecretAsync() ?? Task.CompletedTask;
        await Task.WhenAny(Task.WhenAll(teardown, clipboard), Task.Delay(ExitTimeout));
        MainThread.BeginInvokeOnMainThread(MacNative.Terminate);
    }

    public void OpenDataFolder()
    {
        string folder = DataFolder;
        Directory.CreateDirectory(folder);
        MainThread.BeginInvokeOnMainThread(() =>
            UIApplication.SharedApplication.OpenUrl(NSUrl.FromFilename(folder), new UIApplicationOpenUrlOptions(), null));
    }

    private void OnSizeChanged(object? sender, EventArgs e)
    {
        if (_window is null || _window.Width <= 0 || _window.Height <= 0)
        {
            return;
        }

        lock (_gate)
        {
            _pendingSize = ((int)Math.Round(_window.Width), (int)Math.Round(_window.Height));
        }

        _saveSizeTimer.Change(SaveSizeDebounce, Timeout.InfiniteTimeSpan);
    }

    private void FlushPendingSize()
    {
        (int Width, int Height) size;
        lock (_gate)
        {
            if (_pendingSize is not { } pending)
            {
                return;
            }

            _pendingSize = null;
            size = pending;
        }

        int width = Math.Max(MinimumWidth, size.Width);
        int height = Math.Max(MinimumHeight, size.Height);
        _services.GetService<SearchViewModel>()?.SaveSettings(s => s with { WindowWidth = width, WindowHeight = height });
    }
}
