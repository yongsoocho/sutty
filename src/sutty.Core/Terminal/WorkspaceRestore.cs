namespace sutty.Core.Terminal;

/// <summary>
/// One restore of the tabs of the last run. Each tab connects in turn, which can take a while, and
/// comes to the front as it opens. Once the user picks, opens or types into a tab, that one stays
/// in front: a restored tab must not take over what is typed for another server.
/// </summary>
public sealed class WorkspaceRestore<TTab>(PaneWorkspace<TTab> panes) where TTab : class
{
    private readonly List<(int SavedIndex, TTab Tab)> _restored = [];
    private int _savedIndex;
    private bool _userChose;

    /// <summary>The saved tab that is opened next. It can fail to open and then has no tab here.</summary>
    public void Opening(int savedIndex) => _savedIndex = savedIndex;

    public void UserChose() => _userChose = true;

    /// <summary>Adds the tab that was made for the saved one, in front only while the user has not chosen.</summary>
    public void Add(TTab tab)
    {
        if (_userChose) panes.AddInBackground(tab);
        else panes.Add(tab);
        _restored.Add((_savedIndex, tab));
    }

    /// <summary>
    /// The tab to show at the end: the one selected in the last run, or the nearest before it that
    /// opened. Null when the user has chosen or it was closed again.
    /// </summary>
    public TTab? Selected(int savedSelectedIndex)
    {
        var open = _restored.Where(item => panes.Contains(item.Tab)).ToArray();
        if (_userChose || open.Length == 0) return null;
        var before = open.LastOrDefault(item => item.SavedIndex <= savedSelectedIndex);
        return before.Tab ?? open[0].Tab;
    }
}
