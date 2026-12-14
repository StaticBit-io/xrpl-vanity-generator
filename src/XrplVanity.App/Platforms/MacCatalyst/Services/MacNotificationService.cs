using Foundation;
using UserNotifications;
using XrplVanity.App.Core.Localization;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Services;

/// <summary>
/// Notification Center banners for matches. Permission is asked once at start-up; until macOS
/// answers, and after a refusal, the service reports itself unavailable and stays silent.
/// </summary>
public sealed class MacNotificationService : UNUserNotificationCenterDelegate, INotificationService
{
    private readonly Localizer _localizer;
    private volatile bool _available;

    public MacNotificationService(Localizer localizer)
    {
        _localizer = localizer;
        try
        {
            UNUserNotificationCenter center = UNUserNotificationCenter.Current;
            center.Delegate = this;
            center.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound, (granted, _) => _available = granted);
        }
        catch (Exception)
        {
            _available = false;
        }
    }

    public bool IsAvailable => _available;

    public event Action? Activated;

    public void Notify(UiText title, UiText body)
    {
        if (!_available)
        {
            return;
        }

        TextCatalog text = _localizer.Text;
        UNMutableNotificationContent content = new()
        {
            Title = text.Render(title),
            Body = text.Render(body),
            Sound = UNNotificationSound.Default,
        };
        UNNotificationRequest request = UNNotificationRequest.FromIdentifier(Guid.NewGuid().ToString("N"), content, null);
        UNUserNotificationCenter.Current.AddNotificationRequest(request, _ => { });
    }

    // Shown even while the app is in front: the search often runs in a window the user is not watching.
    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.Sound);

    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
    {
        Activated?.Invoke();
        completionHandler();
    }
}
