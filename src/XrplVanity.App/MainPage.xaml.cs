namespace XrplVanity.App;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
#if MACCATALYST
        // The title bar is title-less (MacWindowService); without this MAUI keeps
        // the page inside the safe area, below a blank strip where the title used to be, instead of
        // letting it run up under the traffic lights.
        SafeAreaEdges = SafeAreaEdges.None;
        blazorWebView.BlazorWebViewInitialized += (_, e) =>
        {
            // WKWebView also insets its scroll content by the safe area on its own.
            e.WebView.ScrollView.ContentInsetAdjustmentBehavior = UIKit.UIScrollViewContentInsetAdjustmentBehavior.Never;
        };
#endif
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
