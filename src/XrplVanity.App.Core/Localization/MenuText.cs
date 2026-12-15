using System.Runtime.CompilerServices;

namespace XrplVanity.App.Core.Localization;

/// <summary>
/// The macOS menu bar's own commands. The rest of its titles reuse the screens' words: the menu is
/// <see cref="ShellText.NavSearch"/>, its Stop item <see cref="TrayText.StopSearch"/>, the export
/// item <see cref="ResultsText.ExportTsv"/> and the settings item <see cref="ShellText.NavSettings"/>.
/// </summary>
public static class MenuText
{
    public static readonly TextId StartSearch = Id();

    private static TextId Id([CallerMemberName] string name = "") => TextId.Of("Menu", name);
}
