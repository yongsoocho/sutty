namespace sutty.Core.Terminal;

public enum PaneSplitDirection
{
    /// <summary>The new pane is to the right.</summary>
    Right,
    /// <summary>The new pane is below.</summary>
    Down,
}

public enum PaneFocusDirection { Left, Right, Up, Down }

public enum PaneSplitCheck
{
    Allowed,
    TooManyPanes,
    TooSmall,
    TooManyColumns,
    TooManyRows,
}

public readonly record struct PaneRect(double X, double Y, double Width, double Height);

/// <summary>A draggable boundary. <paramref name="Area"/> is the space its two sides share.</summary>
public readonly record struct PaneBoundary(
    long SplitId, PaneSplitDirection Direction, PaneRect Bounds, PaneRect Area);

public sealed record PaneArrangement(
    IReadOnlyDictionary<int, PaneRect> Panes, IReadOnlyList<PaneBoundary> Boundaries);

/// <summary>
/// The split layout of one window: which pane holds which tabs, in what order, which tab is
/// selected in each pane, and which pane is active. It only places tabs. It never opens,
/// closes, or restarts what a tab holds.
/// </summary>
/// <remarks>
/// Splitting always puts the new pane second. The pane a split came from is therefore the
/// first pane of its first side, and the pane it added is the first pane of its second side,
/// also after panes in between are removed. A split inside another one is always newer, so
/// the newest split always has exactly two panes.
/// </remarks>
public sealed class PaneWorkspace<TTab> where TTab : class
{
    public const int MaxColumns = 4;
    public const int MaxRows = 2;
    public const int MaxPanes = MaxColumns * MaxRows;
    public const double MinPaneWidth = 240;
    public const double MinPaneHeight = 200;
    public const double BoundarySize = 6;

    private abstract class Node
    {
        public Split? Parent;
    }

    private sealed class Pane(int id) : Node
    {
        public readonly int Id = id;
        public readonly List<TTab> Tabs = [];
        public TTab? Selected;
    }

    private sealed class Split(long id, PaneSplitDirection direction, Node first, Node second) : Node
    {
        public readonly long Id = id;
        public readonly PaneSplitDirection Direction = direction;
        public Node First = first;
        public Node Second = second;
        public double Ratio = 0.5;
    }

    private Node _root;
    private Pane _active;
    private int _nextPaneId = 1;
    private long _nextSplitId = 1;

    public PaneWorkspace()
    {
        _active = new Pane(_nextPaneId++);
        _root = _active;
    }

    /// <summary>Panes from left to right and top to bottom.</summary>
    public IReadOnlyList<int> PaneIds => Panes(_root).Select(pane => pane.Id).ToArray();

    public int PaneCount => Panes(_root).Count();
    // Prefer the nearest edge, then the largest shared span. Layout order breaks ties.
    public int? Neighbor(PaneFocusDirection direction, double width, double height)
    {
        var panes = Arrange(width, height).Panes;
        var source = panes[ActivePane];
        var horizontal = direction is PaneFocusDirection.Left or PaneFocusDirection.Right;
        int? best = null;
        double bestGap = double.PositiveInfinity, bestSpan = 0;
        foreach (var (id, target) in panes)
        {
            if (id == ActivePane) continue;
            var gap = direction switch
            {
                PaneFocusDirection.Left => source.X - (target.X + target.Width),
                PaneFocusDirection.Right => target.X - (source.X + source.Width),
                PaneFocusDirection.Up => source.Y - (target.Y + target.Height),
                PaneFocusDirection.Down => target.Y - (source.Y + source.Height),
                _ => throw new ArgumentOutOfRangeException(nameof(direction)),
            };
            var span = horizontal
                ? Math.Min(source.Y + source.Height, target.Y + target.Height) - Math.Max(source.Y, target.Y)
                : Math.Min(source.X + source.Width, target.X + target.Width) - Math.Max(source.X, target.X);
            if (gap < 0 || span <= 0 || gap > bestGap || (gap == bestGap && span <= bestSpan)) continue;
            (best, bestGap, bestSpan) = (id, gap, span);
        }
        return best;
    }

    public int ActivePane => _active.Id;
    public TTab? ActiveTab => _active.Selected;
    public IReadOnlyList<TTab> AllTabs => Panes(_root).SelectMany(pane => pane.Tabs).ToArray();

    public bool HasPane(int paneId) => Panes(_root).Any(pane => pane.Id == paneId);
    public bool Contains(TTab tab) => FindOwner(tab) is not null;
    public int? PaneOf(TTab tab) => FindOwner(tab)?.Id;
    public IReadOnlyList<TTab> TabsIn(int paneId) => Get(paneId).Tabs.ToArray();
    public TTab? SelectedIn(int paneId) => Get(paneId).Selected;

    public bool ActivatePane(int paneId)
    {
        if (Panes(_root).FirstOrDefault(pane => pane.Id == paneId) is not { } pane ||
            ReferenceEquals(pane, _active))
            return false;
        _active = pane;
        return true;
    }

    /// <summary>Adds a new tab to the active pane and selects it.</summary>
    public void Add(TTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (Contains(tab)) throw new ArgumentException("The tab is already open.", nameof(tab));
        _active.Tabs.Add(tab);
        _active.Selected = tab;
    }

    /// <summary>Adds a new tab to the active pane behind the selected one.</summary>
    public void AddInBackground(TTab tab)
    {
        var selected = _active.Selected;
        Add(tab);
        _active.Selected = selected ?? tab;
    }

    /// <summary>Selects a tab and activates its pane.</summary>
    public bool Select(TTab tab)
    {
        if (FindOwner(tab) is not { } pane) return false;
        pane.Selected = tab;
        _active = pane;
        return true;
    }

    /// <summary>Changes the selected tab of a pane without activating that pane.</summary>
    public bool SelectInPane(int paneId, TTab tab)
    {
        if (FindOwner(tab) is not { } pane || pane.Id != paneId) return false;
        pane.Selected = tab;
        return true;
    }

    /// <summary>Takes over the order a user gave the tabs of one pane. Other changes are refused.</summary>
    public bool Reorder(int paneId, IReadOnlyList<TTab> tabs)
    {
        var pane = Get(paneId);
        if (tabs.Count != pane.Tabs.Count || tabs.Distinct().Count() != tabs.Count ||
            tabs.Any(tab => !pane.Tabs.Contains(tab)) || tabs.SequenceEqual(pane.Tabs))
            return false;
        pane.Tabs.Clear();
        pane.Tabs.AddRange(tabs);
        return true;
    }

    /// <summary>
    /// Moves a tab before <paramref name="index"/> in another pane and activates it there.
    /// A pane that gave away its last tab folds.
    /// </summary>
    public bool Move(TTab tab, int targetPaneId, int index)
    {
        if (FindOwner(tab) is not { } source || !HasPane(targetPaneId) || source.Id == targetPaneId)
            return false;
        var target = Get(targetPaneId);
        TakeOut(source, tab);
        target.Tabs.Insert(Math.Clamp(index, 0, target.Tabs.Count), tab);
        target.Selected = tab;
        _active = target;
        if (source.Tabs.Count == 0) Fold(source);
        return true;
    }

    /// <summary>
    /// Forgets a closed tab. A pane left empty folds, unless it is the only one.
    /// </summary>
    public bool Remove(TTab tab)
    {
        if (FindOwner(tab) is not { } pane) return false;
        TakeOut(pane, tab);
        if (pane.Tabs.Count == 0) Fold(pane);
        return true;
    }

    /// <summary>Removes an empty pane on request. A pane with tabs, or the only pane, stays.</summary>
    public bool RemoveEmptyPane(int paneId)
    {
        if (!HasPane(paneId) || Get(paneId) is not { Tabs.Count: 0 } pane) return false;
        return Fold(pane);
    }

    public PaneSplitCheck CheckSplit(PaneSplitDirection direction, double width, double height)
    {
        var candidate = Measure(_root, _active, direction);
        if (candidate.Columns > MaxColumns) return PaneSplitCheck.TooManyColumns;
        if (candidate.Rows > MaxRows) return PaneSplitCheck.TooManyRows;
        if (candidate.Panes > MaxPanes) return PaneSplitCheck.TooManyPanes;
        if (width < candidate.Width || height < candidate.Height) return PaneSplitCheck.TooSmall;

        // The whole tree must fit, and the active pane must fit both halves at its current size.
        var bounds = Arrange(width, height).Panes[_active.Id];
        var (extent, minimum) = direction == PaneSplitDirection.Right
            ? (bounds.Width, MinPaneWidth) : (bounds.Height, MinPaneHeight);
        return extent >= minimum * 2 + BoundarySize ? PaneSplitCheck.Allowed : PaneSplitCheck.TooSmall;
    }

    /// <summary>
    /// Halves the active pane and adds an empty one. The active pane and its tab stay as they
    /// are. A refused split leaves no trace in the history.
    /// </summary>
    public PaneSplitCheck SplitActive(PaneSplitDirection direction, double width, double height)
    {
        var check = CheckSplit(direction, width, height);
        if (check != PaneSplitCheck.Allowed) return check;
        var origin = _active;
        var parent = origin.Parent;
        var added = new Pane(_nextPaneId++);
        var split = new Split(_nextSplitId++, direction, origin, added);
        Replace(parent, origin, split);
        origin.Parent = split;
        added.Parent = split;
        return check;
    }

    /// <summary>
    /// Joins the newest remaining split: the tabs of the pane it added go, in order, after the
    /// tabs of the pane it came from. Returns false with a single pane.
    /// </summary>
    public bool MergeNewest()
    {
        if (Splits(_root).MaxBy(split => split.Id) is not { First: Pane origin, Second: Pane added } newest)
            return false;
        origin.Tabs.AddRange(added.Tabs);
        // The session in use stays selected. An empty origin shows what the added pane showed.
        if ((ReferenceEquals(_active, added) && added.Selected is not null) || origin.Selected is null)
            origin.Selected = added.Selected;
        if (ReferenceEquals(_active, added)) _active = origin;
        Replace(newest.Parent, newest, origin);
        return true;
    }

    /// <summary>Moves a boundary so that its first side gets <paramref name="firstExtent"/>.</summary>
    public bool MoveBoundary(long splitId, double firstExtent, double width, double height)
    {
        if (!double.IsFinite(firstExtent) ||
            Splits(_root).FirstOrDefault(item => item.Id == splitId) is not { } split)
            return false;
        var area = Arrange(width, height).Boundaries.First(item => item.SplitId == splitId).Area;
        var total = Extent(area, split.Direction) - BoundarySize;
        var firstMinimum = Minimum(split.First, split.Direction);
        var secondMinimum = Minimum(split.Second, split.Direction);
        if (total <= 0 || firstMinimum + secondMinimum > total) return false;
        split.Ratio = Math.Clamp(firstExtent, firstMinimum, total - secondMinimum) / total;
        return true;
    }

    /// <summary>
    /// Places every pane. Minimum sizes win over the stored ratios while they fit, and the
    /// ratios themselves do not change, so a window that grows back shows them again.
    /// </summary>
    public PaneArrangement Arrange(double width, double height)
    {
        var panes = new Dictionary<int, PaneRect>();
        var boundaries = new List<PaneBoundary>();
        Place(_root, new PaneRect(0, 0, Math.Max(0, width), Math.Max(0, height)), panes, boundaries);
        return new PaneArrangement(panes, boundaries);
    }

    private static void Place(
        Node node, PaneRect area, Dictionary<int, PaneRect> panes, List<PaneBoundary> boundaries)
    {
        if (node is Pane pane)
        {
            panes[pane.Id] = area;
            return;
        }
        var split = (Split)node;
        var total = Math.Max(0, Extent(area, split.Direction) - BoundarySize);
        var firstMinimum = Minimum(split.First, split.Direction);
        var secondMinimum = Minimum(split.Second, split.Direction);
        var first = firstMinimum + secondMinimum <= total
            ? Math.Clamp(split.Ratio * total, firstMinimum, total - secondMinimum)
            : total * firstMinimum / (firstMinimum + secondMinimum);
        var second = total - first;
        if (split.Direction == PaneSplitDirection.Right)
        {
            Place(split.First, area with { Width = first }, panes, boundaries);
            boundaries.Add(new(split.Id, split.Direction,
                new(area.X + first, area.Y, BoundarySize, area.Height), area));
            Place(split.Second, area with { X = area.X + first + BoundarySize, Width = second }, panes, boundaries);
        }
        else
        {
            Place(split.First, area with { Height = first }, panes, boundaries);
            boundaries.Add(new(split.Id, split.Direction,
                new(area.X, area.Y + first, area.Width, BoundarySize), area));
            Place(split.Second, area with { Y = area.Y + first + BoundarySize, Height = second }, panes, boundaries);
        }
    }

    private static double Extent(PaneRect area, PaneSplitDirection direction) =>
        direction == PaneSplitDirection.Right ? area.Width : area.Height;

    private readonly record struct LayoutSize(int Columns, int Rows, int Panes)
    {
        public double Width => Columns * MinPaneWidth + (Columns - 1) * BoundarySize;
        public double Height => Rows * MinPaneHeight + (Rows - 1) * BoundarySize;
    }

    // Preview a split by counting its two leaves in place of the target. Ratios and tabs
    // never affect how many columns or rows a subtree occupies.
    private static LayoutSize Measure(Node node, Pane? target = null, PaneSplitDirection direction = default)
    {
        if (node is not Split split)
        {
            if (node != target) return new(1, 1, 1);
            return direction == PaneSplitDirection.Right ? new(2, 1, 2) : new(1, 2, 2);
        }
        var first = Measure(split.First, target, direction);
        var second = Measure(split.Second, target, direction);
        var panes = first.Panes + second.Panes;
        return split.Direction == PaneSplitDirection.Right
            ? new(first.Columns + second.Columns, Math.Max(first.Rows, second.Rows), panes)
            : new(Math.Max(first.Columns, second.Columns), first.Rows + second.Rows, panes);
    }

    private static double Minimum(Node node, PaneSplitDirection direction)
    {
        var size = Measure(node);
        return direction == PaneSplitDirection.Right ? size.Width : size.Height;
    }

    // The neighbour takes the selection, as in any tab strip.
    private static void TakeOut(Pane pane, TTab tab)
    {
        var index = pane.Tabs.IndexOf(tab);
        pane.Tabs.RemoveAt(index);
        if (ReferenceEquals(pane.Selected, tab))
            pane.Selected = pane.Tabs.Count == 0 ? null : pane.Tabs[Math.Min(index, pane.Tabs.Count - 1)];
    }

    // Only the split around the pane disappears, and what was beside it moves up. Older splits
    // then name the first pane of that side, which is the one that outlives its own splits.
    private bool Fold(Pane pane)
    {
        if (pane.Parent is not { } split) return false;
        var sibling = ReferenceEquals(split.First, pane) ? split.Second : split.First;
        Replace(split.Parent, split, sibling);
        if (ReferenceEquals(_active, pane)) _active = Panes(sibling).First();
        return true;
    }

    private void Replace(Split? parent, Node current, Node next)
    {
        if (parent is null) _root = next;
        else if (ReferenceEquals(parent.First, current)) parent.First = next;
        else parent.Second = next;
        next.Parent = parent;
    }

    private Pane Get(int paneId) => Panes(_root).First(pane => pane.Id == paneId);

    private Pane? FindOwner(TTab tab) => Panes(_root).FirstOrDefault(pane => pane.Tabs.Contains(tab));

    private static IEnumerable<Pane> Panes(Node node) => node is Split split
        ? Panes(split.First).Concat(Panes(split.Second)) : [(Pane)node];

    private static IEnumerable<Split> Splits(Node node) => node is Split split
        ? Splits(split.First).Concat(Splits(split.Second)).Append(split) : [];
}
