namespace XrplVanity.App;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
#if WINDOWS
        // With Mica the page and the WebView must not paint over the backdrop; the page's CSS
        // decides which parts stay transparent (WindowChrome.Mica).
        if (Services.WindowsWindowService.MicaSupported)
        {
            BackgroundColor = Colors.Transparent;
            blazorWebView.BackgroundColor = Colors.Transparent;
        }
#endif
    }
}
