namespace XrplVanity.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        Window window = new(new MainPage()) { Title = "XRPL Vanity" };
#if MACCATALYST
        // Windows attaches its window service from the WinUI launch path; on the Mac the MAUI
        // window is all there is, so it is handed over here.
        activationState?.Context.Services.GetService<Services.MacWindowService>()?.Attach(window);
#endif
        return window;
    }
}
