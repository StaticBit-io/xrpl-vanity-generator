using XrplVanity.App.Core.Services;
using Xunit;

namespace XrplVanity.App.Tests;

public class AppCommandsTests
{
    [Theory]
    [InlineData(AppCommand.ToggleSearch, ShortcutStyle.Mac, "⌘↩")]
    [InlineData(AppCommand.ExportResults, ShortcutStyle.Mac, "⇧⌘E")]
    [InlineData(AppCommand.OpenSettings, ShortcutStyle.Mac, "⌘,")]
    [InlineData(AppCommand.ToggleSearch, ShortcutStyle.Windows, "Ctrl+Enter")]
    [InlineData(AppCommand.ExportResults, ShortcutStyle.Windows, "Ctrl+E")]
    [InlineData(AppCommand.OpenSettings, ShortcutStyle.Windows, "Ctrl+,")]
    public void Shortcuts_Are_Written_The_Platform_Way(AppCommand command, ShortcutStyle style, string expected)
    {
        Assert.Equal(expected, AppCommands.Format(command, style));
    }

    [Fact]
    public void Tooltip_Puts_The_Shortcut_After_The_Label()
    {
        Assert.Equal("Start (⌘↩)", new AppCommands(ShortcutStyle.Mac).Tooltip("Start", AppCommand.ToggleSearch));
    }

    [Fact]
    public void Only_Windows_Listens_For_Keys_In_The_Page()
    {
        // On macOS the menu bar owns the key equivalents; a page listener would run each command twice.
        Assert.True(new AppCommands(ShortcutStyle.Windows).KeysHandledInPage);
        Assert.False(new AppCommands(ShortcutStyle.Mac).KeysHandledInPage);
    }

    [Fact]
    public void Nothing_Registered_Means_Nothing_Runs()
    {
        AppCommands commands = new(ShortcutStyle.Windows);

        Assert.False(commands.CanExecute(AppCommand.ExportResults));
        Assert.False(commands.Execute(AppCommand.ExportResults));
    }

    [Fact]
    public void The_Latest_Registration_Wins_Until_It_Is_Disposed()
    {
        AppCommands commands = new(ShortcutStyle.Windows);
        List<string> ran = new();
        using IDisposable shell = commands.Register(AppCommand.ToggleSearch, () => true, () => ran.Add("shell"));
        IDisposable page = commands.Register(AppCommand.ToggleSearch, () => false, () => ran.Add("page"));

        // The page refuses, and its refusal stands: the shell's handler is not asked instead.
        Assert.False(commands.Execute(AppCommand.ToggleSearch));
        Assert.Empty(ran);

        page.Dispose();
        Assert.True(commands.Execute(AppCommand.ToggleSearch));
        Assert.Equal(new[] { "shell" }, ran);
    }

    [Fact]
    public void A_Query_That_Throws_Reads_As_Disabled()
    {
        AppCommands commands = new(ShortcutStyle.Mac);
        using IDisposable _ = commands.Register(AppCommand.OpenSettings, () => throw new ObjectDisposedException("page"), () => { });

        Assert.False(commands.CanExecute(AppCommand.OpenSettings));
        Assert.False(commands.Execute(AppCommand.OpenSettings));
    }

    [Fact]
    public void A_Block_Switches_A_Command_Off_Whoever_Handles_It()
    {
        AppCommands commands = new(ShortcutStyle.Windows);
        int ran = 0;
        bool dialogOpen = true;
        using IDisposable shell = commands.Register(AppCommand.ToggleSearch, () => true, () => ran++);
        IDisposable page = commands.Block(AppCommand.ToggleSearch, () => dialogOpen);

        Assert.False(commands.Execute(AppCommand.ToggleSearch));
        Assert.False(commands.CanExecute(AppCommand.OpenSettings));

        dialogOpen = false;
        Assert.True(commands.Execute(AppCommand.ToggleSearch));

        dialogOpen = true;
        page.Dispose();
        Assert.True(commands.Execute(AppCommand.ToggleSearch));
        Assert.Equal(2, ran);
    }

    [Fact]
    public void A_Block_That_Throws_Still_Blocks()
    {
        AppCommands commands = new(ShortcutStyle.Mac);
        using IDisposable shell = commands.Register(AppCommand.ToggleSearch, () => true, () => { });
        using IDisposable page = commands.Block(AppCommand.ToggleSearch, () => throw new ObjectDisposedException("page"));

        Assert.False(commands.CanExecute(AppCommand.ToggleSearch));
    }
}
