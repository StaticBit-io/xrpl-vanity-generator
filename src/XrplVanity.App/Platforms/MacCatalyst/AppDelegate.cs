using Foundation;
using ObjCRuntime;
using UIKit;
using XrplVanity.App.Core.Localization;
using XrplVanity.App.Core.Services;
using XrplVanity.App.Core.ViewModels;

namespace XrplVanity.App;

/// <summary>
/// The application delegate, and the menu bar's owner. UIKit hands Catalyst apps a document-app
/// menu bar (Duplicate, Move, Rename, Export As, Print, a Format menu); this one-window utility has
/// no documents, so those go, and the app's own commands take their place: Settings… (⌘,) in the
/// application menu, Export TSV… (⇧⌘E) in File, and a Search menu with Start/Stop (⌘↩). The
/// commands run through <see cref="AppCommands"/>, the same router the page's buttons honour, so
/// an item is greyed out exactly when the button it stands for is.
/// </summary>
[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
    private const string ToggleSearchAction = "xrplVanityToggleSearch:";
    private const string ExportResultsAction = "xrplVanityExportResults:";
    private const string OpenSettingsAction = "xrplVanityOpenSettings:";
    private const string OpenProjectAction = "xrplVanityOpenProject:";
    private const string ProjectUrl = "https://github.com/StaticBit-io/xrpl-vanity-generator";

    private static readonly Selector ToggleSearchSelector = new(ToggleSearchAction);
    private static readonly Selector ExportResultsSelector = new(ExportResultsAction);
    private static readonly Selector OpenSettingsSelector = new(OpenSettingsAction);
    private static readonly Selector OpenProjectSelector = new(OpenProjectAction);

    private bool _watchingLanguage;

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    private static IServiceProvider? AppServices => IPlatformApplication.Current?.Services;

    private static TextCatalog Text =>
        AppServices?.GetService<Localizer>()?.Text ?? TextCatalog.For(UiLanguage.English);

    public override void BuildMenu(IUIMenuBuilder builder)
    {
        base.BuildMenu(builder);
        if (builder.System != UIMenuSystem.MainSystem)
        {
            return;
        }

        WatchLanguage();
        TextCatalog text = Text;

        // Document commands (Duplicate, Move To, Rename, Export As) and printing and font/text
        // formatting have nothing to act on here.
        RemoveIfPresent(builder, UIMenuIdentifier.Document);
        RemoveIfPresent(builder, UIMenuIdentifier.Print);
        RemoveIfPresent(builder, UIMenuIdentifier.Format);

        // Settings… right below About, where every Mac app keeps it.
        UIKeyCommand settings = UIKeyCommand.Create(text[ShellText.NavSettings] + "…", null, OpenSettingsSelector, ",", UIKeyModifierFlags.Command, null);
        builder.InsertSiblingMenuAfter(Inline("io.staticbit.vanity.menu.settings", settings), UIMenuIdentifier.About.GetConstant()!);

        // Export TSV… heads the File menu; Close (⌘W) stays below it. ⇧⌘E: plain ⌘E belongs to
        // Edit › Find › Use Selection for Find, and UIKit silently drops a command on a taken key.
        UIKeyCommand export = UIKeyCommand.Create(text[ResultsText.ExportTsv], null, ExportResultsSelector, "e", UIKeyModifierFlags.Command | UIKeyModifierFlags.Shift, null);
        builder.InsertChildMenuAtStart(Inline("io.staticbit.vanity.menu.export", export), UIMenuIdentifier.File.GetConstant()!);

        // A Search menu after View. The item's title follows the button: Start search or Stop search.
        UIKeyCommand toggle = UIKeyCommand.Create(text[MenuText.StartSearch], null, ToggleSearchSelector, "\r", UIKeyModifierFlags.Command, null);
        UIMenu search = UIMenu.Create(text[ShellText.NavSearch], null, new NSString("io.staticbit.vanity.menu.search"), 0, new UIMenuElement[] { toggle });
        builder.InsertSiblingMenuAfter(search, UIMenuIdentifier.View.GetConstant()!);

        // The default "XRPL Vanity Help" only says that help is not available; point at the
        // project page, which has the documentation, instead. The menu's search field stays.
        UICommand project = UICommand.Create(text[SettingsText.ProjectOnGitHub], null, OpenProjectSelector, null);
        builder.ReplaceChildrenOfMenu(UIMenuIdentifier.Help.GetConstant()!, _ => new UIMenuElement[] { project });
    }

    [Export(OpenProjectAction)]
    public void OpenProject(NSObject? sender) =>
        UIApplication.SharedApplication.OpenUrl(new NSUrl(ProjectUrl), new UIApplicationOpenUrlOptions(), null);

    [Export(ToggleSearchAction)]
    public void ToggleSearch(NSObject? sender) => Run(AppCommand.ToggleSearch);

    [Export(ExportResultsAction)]
    public void ExportResults(NSObject? sender) => Run(AppCommand.ExportResults);

    [Export(OpenSettingsAction)]
    public void OpenSettings(NSObject? sender)
    {
        // Settings… also brings the window forward, as it does in any Mac app.
        AppServices?.GetService<IWindowService>()?.ShowWindow();
        Run(AppCommand.OpenSettings);
    }

    public override bool CanPerform(Selector action, NSObject? withSender)
    {
        if (CommandFor(action) is { } command)
        {
            return AppServices?.GetService<AppCommands>()?.CanExecute(command) ?? false;
        }

        return base.CanPerform(action, withSender);
    }

    public override void ValidateCommand(UICommand command)
    {
        base.ValidateCommand(command);
        if (command.Action == ToggleSearchSelector)
        {
            SearchViewModel? vm = AppServices?.GetService<SearchViewModel>();
            bool running = vm is not null && vm.State != Core.Components.SearchState.Idle;
            command.Title = Text[running ? TrayText.StopSearch : MenuText.StartSearch];
        }
    }

    private static AppCommand? CommandFor(Selector action)
    {
        if (action == ToggleSearchSelector) return AppCommand.ToggleSearch;
        if (action == ExportResultsSelector) return AppCommand.ExportResults;
        if (action == OpenSettingsSelector) return AppCommand.OpenSettings;
        return null;
    }

    private static void Run(AppCommand command) => AppServices?.GetService<AppCommands>()?.Execute(command);

    private static UIMenu Inline(string identifier, UIMenuElement element) =>
        UIMenu.Create(string.Empty, null, new NSString(identifier), UIMenuOptions.DisplayInline, new[] { element });

    private static void RemoveIfPresent(IUIMenuBuilder builder, UIMenuIdentifier identifier)
    {
        // Document is macOS 13+; on an older system the identifier has no constant and no menu.
        NSString? constant = identifier.GetConstant();
        if (constant is not null && builder.GetMenu(constant) is not null)
        {
            builder.RemoveMenu(constant);
        }
    }

    /// <summary>The menu speaks the language the screens do, so it is rebuilt when that changes.</summary>
    private void WatchLanguage()
    {
        if (_watchingLanguage || AppServices?.GetService<Localizer>() is not { } localizer)
        {
            return;
        }

        _watchingLanguage = true;
        localizer.Changed += () => MainThread.BeginInvokeOnMainThread(() => UIMenuSystem.MainSystem.SetNeedsRebuild());
    }
}
