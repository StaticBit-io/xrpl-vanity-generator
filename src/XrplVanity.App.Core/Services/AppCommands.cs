namespace XrplVanity.App.Core.Services;

/// <summary>The commands the keyboard and the macOS menu bar can run.</summary>
public enum AppCommand
{
    /// <summary>Start the search when idle, stop it while it runs.</summary>
    ToggleSearch,

    /// <summary>Export the results on screen as TSV, as the list's own Export button does.</summary>
    ExportResults,

    /// <summary>Open the Settings page.</summary>
    OpenSettings,
}

/// <summary>Which modifier the shortcuts use and how they are written.</summary>
public enum ShortcutStyle
{
    /// <summary>Ctrl, written "Ctrl+E".</summary>
    Windows,

    /// <summary>Command, written "⌘E".</summary>
    Mac,
}

/// <summary>
/// Routes <see cref="AppCommand"/>s from wherever they are pressed — a shortcut in the page, the
/// macOS menu bar — to whichever screen can run them now. A component registers a handler while it
/// is on screen; the latest registration wins. A page that only needs to switch a command off while
/// it shows a dialog adds a <see cref="Block"/> instead. A singleton shared by both sides.
/// </summary>
public sealed class AppCommands
{
    private readonly object _gate = new();
    private readonly List<Registration> _registrations = new();
    private readonly List<Blocker> _blockers = new();

    public AppCommands()
        : this(OperatingSystem.IsMacCatalyst() || OperatingSystem.IsMacOS() ? ShortcutStyle.Mac : ShortcutStyle.Windows)
    {
    }

    public AppCommands(ShortcutStyle style)
    {
        Style = style;
    }

    public ShortcutStyle Style { get; }

    /// <summary>
    /// True when the page itself listens for the shortcut keys. False on macOS, where the menu bar
    /// owns the key equivalents and a second listener in the page would run each command twice.
    /// </summary>
    public bool KeysHandledInPage => Style == ShortcutStyle.Windows;

    /// <summary>
    /// Makes <paramref name="execute"/> the handler for <paramref name="command"/> until the returned
    /// object is disposed. <paramref name="canExecute"/> is asked before every run and by the menu
    /// bar when it draws the item; it may be called on any thread and must only read state.
    /// </summary>
    public IDisposable Register(AppCommand command, Func<bool> canExecute, Action execute)
    {
        ArgumentNullException.ThrowIfNull(canExecute);
        ArgumentNullException.ThrowIfNull(execute);

        Registration registration = new(this, command, canExecute, execute);
        lock (_gate)
        {
            _registrations.Add(registration);
        }

        return registration;
    }

    /// <summary>
    /// Keeps <paramref name="command"/> from running while <paramref name="blocked"/> is true, whoever
    /// handles it, until the returned object is disposed. A page uses it for the dialogs it shows
    /// over the shell's own controls: the page behind a dialog is inert, and so are its shortcuts.
    /// </summary>
    public IDisposable Block(AppCommand command, Func<bool> blocked)
    {
        ArgumentNullException.ThrowIfNull(blocked);

        Blocker blocker = new(this, command, blocked);
        lock (_gate)
        {
            _blockers.Add(blocker);
        }

        return blocker;
    }

    public bool CanExecute(AppCommand command) => Ready(command) is not null;

    /// <summary>Runs the command if a handler accepts it now; returns whether it ran.</summary>
    public bool Execute(AppCommand command)
    {
        if (Ready(command) is not { } handler)
        {
            return false;
        }

        handler.Execute();
        return true;
    }

    private Registration? Ready(AppCommand command)
    {
        if (Current(command) is not { } handler || !Safe(handler.CanExecute))
        {
            return null;
        }

        Blocker[] blockers;
        lock (_gate)
        {
            blockers = _blockers.Where(b => b.Command == command).ToArray();
        }

        // A blocker that throws is a page mid-teardown: it counts as blocking until it is gone.
        return blockers.Any(b => !Safe(() => !b.Blocked())) ? null : handler;
    }

    /// <summary>The shortcut as the platform writes it: "⌘↩" on macOS, "Ctrl+Enter" on Windows.</summary>
    public string Shortcut(AppCommand command) => Format(command, Style);

    /// <summary>A control's label with its shortcut, for a tooltip: "Start (⌘↩)".</summary>
    public string Tooltip(string label, AppCommand command) => $"{label} ({Shortcut(command)})";

    public static string Format(AppCommand command, ShortcutStyle style) => (command, style) switch
    {
        (AppCommand.ToggleSearch, ShortcutStyle.Mac) => "⌘↩",
        // ⇧⌘E, not ⌘E: on the Mac ⌘E is Edit › Find › Use Selection for Find, and the menu bar
        // drops a second command on a taken key. Shift-Command-E is the usual Export there.
        (AppCommand.ExportResults, ShortcutStyle.Mac) => "⇧⌘E",
        (AppCommand.OpenSettings, ShortcutStyle.Mac) => "⌘,",
        (AppCommand.ToggleSearch, _) => "Ctrl+Enter",
        (AppCommand.ExportResults, _) => "Ctrl+E",
        (AppCommand.OpenSettings, _) => "Ctrl+,",
        _ => throw new ArgumentOutOfRangeException(nameof(command)),
    };

    private Registration? Current(AppCommand command)
    {
        lock (_gate)
        {
            for (int i = _registrations.Count - 1; i >= 0; i--)
            {
                if (_registrations[i].Command == command)
                {
                    return _registrations[i];
                }
            }
        }

        return null;
    }

    // A query that throws (a component mid-teardown) must not take the menu bar down with it.
    private static bool Safe(Func<bool> query)
    {
        try
        {
            return query();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or NullReferenceException)
        {
            return false;
        }
    }

    private void Remove(Registration registration)
    {
        lock (_gate)
        {
            _registrations.Remove(registration);
        }
    }

    private void Remove(Blocker blocker)
    {
        lock (_gate)
        {
            _blockers.Remove(blocker);
        }
    }

    private sealed class Blocker(AppCommands owner, AppCommand command, Func<bool> blocked) : IDisposable
    {
        public AppCommand Command { get; } = command;

        public Func<bool> Blocked { get; } = blocked;

        public void Dispose() => owner.Remove(this);
    }

    private sealed class Registration(AppCommands owner, AppCommand command, Func<bool> canExecute, Action execute) : IDisposable
    {
        public AppCommand Command { get; } = command;

        public Func<bool> CanExecute { get; } = canExecute;

        public Action Execute { get; } = execute;

        public void Dispose() => owner.Remove(this);
    }
}
