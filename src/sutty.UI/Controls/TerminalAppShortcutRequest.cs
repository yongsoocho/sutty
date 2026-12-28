using System;

namespace sutty.UI.Controls;

/// <summary>Validated application commands captured inside the terminal WebView.</summary>
public enum TerminalAppShortcutAction
{
    Navigate,
    SelectTab,
    NewTab,
    Settings,
    SplitPane,
    SplitPaneDown,
    MergePane,
    FocusLeft,
    FocusRight,
    FocusUp,
    FocusDown,
    NewSshConnection,
    CloseTab,
    Reconnect,
}

/// <summary>
/// A package-local terminal shortcut request. Number is used only by Navigate and
/// SelectTab; the renderer validates its range before publishing the request.
/// </summary>
public readonly record struct TerminalAppShortcutRequest(
    TerminalAppShortcutAction Action,
    int Number = 0)
{
    /// <summary>
    /// The WebView message arrives after the key press, so another tab may be active by now.
    /// Closing and reconnecting apply only while the tab that asked is still the active one.
    /// </summary>
    public bool AppliesTo(object? sender, object? activeView) =>
        Action is not (TerminalAppShortcutAction.CloseTab or TerminalAppShortcutAction.Reconnect) ||
        (sender is not null && ReferenceEquals(sender, activeView));
}

/// <summary>Only keys from this move may reach its original, still active terminal.</summary>
internal sealed class PaneKeyRoute<T>(long id, T target, Func<T?> active) where T : class
{
    private readonly WeakReference<T> _target = new(target);
    public long Id => id;

    public T? Resolve(long moveId) =>
        moveId == id && _target.TryGetTarget(out var original) && ReferenceEquals(original, active())
            ? original : null;
}
