namespace sutty.Core.Terminal;

/// <summary>
/// The one tab drag of a window, from its start to its single end. A drop only reserves the
/// target. The move happens when the source strip reports the end of the drag, because moving
/// a pane's last tab removes that strip.
/// </summary>
/// <remarks>
/// That report never comes when the source strip disappears first, for example because the
/// dragged session ended by itself. <see cref="CancelIfGone"/> ends the drag in that case, and a
/// late or repeated report is recognized and ignored.
/// </remarks>
public sealed class PaneTabDrag<TTab>(PaneWorkspace<TTab> panes) where TTab : class
{
    private readonly record struct Selection(int ActivePane, int PaneId, TTab? Tab);

    private Guid _operation;
    private TTab? _tab;
    private int _sourcePane;
    private (int PaneId, int Index)? _drop;
    private Selection? _beforePress;
    private Selection? _restore;
    private bool _refused;

    public bool IsActive => _tab is not null;

    /// <summary>
    /// Remembers what was selected before a press on another tab. The press selects that tab,
    /// and a drag that starts from it and is cancelled has to undo the selection.
    /// </summary>
    public void RememberPress(int activePane, int paneId, TTab? selected) =>
        _beforePress = new Selection(activePane, paneId, selected);

    public void ForgetPress() => _beforePress = null;

    public bool Begin(TTab tab, out Guid operation)
    {
        operation = Guid.Empty;
        if (IsActive) return false;
        var press = _beforePress;
        Reset();
        if (panes.PaneOf(tab) is not { } source) return false;
        operation = _operation = Guid.NewGuid();
        (_tab, _sourcePane, _restore) = (tab, source, press);
        return true;
    }

    public bool IsCurrent(Guid operation) => IsActive && operation == _operation;

    /// <summary>A pane accepts the drag unless the tab is already there.</summary>
    public bool CanDropOn(Guid operation, int paneId) => IsCurrent(operation) && !_refused && paneId != _sourcePane && panes.HasPane(paneId);

    public bool ReserveDrop(Guid operation, int paneId, int index)
    {
        if (!CanDropOn(operation, paneId)) return false;
        _drop = (paneId, index);
        return true;
    }

    /// <summary>
    /// The user pressed Escape. The pointer may still be down, so the drag stays current until
    /// its strip reports the end, but from here it can only return to where it began.
    /// </summary>
    public void Refuse(Guid operation)
    {
        if (!IsCurrent(operation)) return;
        _refused = true;
        _drop = null;
    }

    /// <summary>Ends the drag without moving anything. Safe to call again.</summary>
    public void Cancel(Guid operation)
    {
        if (IsCurrent(operation)) Reset();
    }

    private void Reset() =>
        (_tab, _drop, _beforePress, _restore, _refused) = (null, null, null, null, false);

    /// <summary>
    /// Call after tabs or panes were removed and before their views are released. Ends the drag
    /// if its tab or source pane is gone, and drops a reservation for a pane that is gone.
    /// Closing an unrelated tab changes nothing.
    /// </summary>
    public bool CancelIfGone()
    {
        if (_tab is not { } tab) return false;
        if (panes.PaneOf(tab) != _sourcePane)
        {
            Reset();
            return true;
        }
        if (_drop is { } drop && !panes.HasPane(drop.PaneId)) _drop = null;
        return false;
    }

    /// <summary>
    /// Ends the drag reported by a source strip: moves the tab to the reserved pane, takes over
    /// the order the user gave its own strip, or restores the selection from before the press.
    /// Returns false, and changes nothing, for a report that is not about the current drag.
    /// </summary>
    public bool Complete(Guid operation, TTab tab, int sourcePane, IReadOnlyList<TTab> sourceOrder)
    {
        if (!IsCurrent(operation) || !ReferenceEquals(tab, _tab) || sourcePane != _sourcePane) return false;
        CancelIfGone();
        if (!IsActive) return false;
        var (drop, restore, refused) = (_drop, _restore, _refused);
        Reset();

        if (drop is { } target && panes.Move(tab, target.PaneId, target.Index)) return true;
        if (!refused && panes.Reorder(sourcePane, sourceOrder))
        {
            panes.Select(tab);
            return true;
        }
        if (restore is { } before)
        {
            // Both calls ignore a tab or pane that closed during the drag.
            if (before.Tab is { } selected) panes.SelectInPane(before.PaneId, selected);
            panes.ActivatePane(before.ActivePane);
        }
        return true;
    }
}
