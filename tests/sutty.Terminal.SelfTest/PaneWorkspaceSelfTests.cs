using sutty.Core.Terminal;
using sutty.UI.Controls;

internal static class PaneWorkspaceSelfTests
{
    private const double Width = 1200;
    private const double Height = 900;
    private const PaneSplitDirection Right = PaneSplitDirection.Right;
    private const PaneSplitDirection Down = PaneSplitDirection.Down;

    public static void Run()
    {
        MergesInReverseOrderOfCreation(Right);
        MergesInReverseOrderOfCreation(Down);
        FindsNeighbors();
        RoutesOnlyPendingPaneKeys();
        KeepsTabOrderAndSelection();
        PromotesTheSiblingOfAFoldedPane();
        PromotesAWholeLayout();
        HandlesEmptyPanes();
        LimitsSplitsWithoutHistory();
        SplitsEveryColumnAndJoinsInReverse();
        SplitsBothRowsIndependently();
        RechecksAfterMoveAndFold();
        KeepsFocusOnMerge();
        MovesAndReorders();
        RestoresRatios();
        SurvivesRandomUse();
        DragEndsOnce();
        ConsecutiveDragsAreIndependent();
        DragSurvivesALostSource();
        NumbersTabsFromTheLeft();
    }

    private static void RoutesOnlyPendingPaneKeys()
    {
        var (panes, left) = Create("A");
        var right = Split(panes, left);
        panes.ActivatePane(right);
        panes.Add("B");
        panes.ActivatePane(left);
        var received = new Dictionary<string, string> { ["A"] = "", ["B"] = "" };
        PaneKeyRoute<string> Move(long id, PaneFocusDirection direction)
        {
            if (panes.Neighbor(direction, Width, Height) is int neighbor) panes.ActivatePane(neighbor);
            return new(id, panes.ActiveTab!, () => panes.ActiveTab);
        }
        void Type(PaneKeyRoute<string> route, long id, string text)
        {
            foreach (var key in text)
                if (route.Resolve(id) is { } tab) received[tab] += key;
        }

        var forward = Move(1, PaneFocusDirection.Right);
        Type(forward, 1, "x");
        Check(received["A"] == "" && received["B"] == "x", "right delivers once");
        var back = Move(2, PaneFocusDirection.Left);
        Type(back, 2, "x");
        Check(received["A"] == "x" && received["B"] == "x", "left delivers once");
        Type(Move(3, PaneFocusDirection.Left), 3, "abc");
        Check(received["A"] == "xabc", "edge preserves input order");
        var latest = Move(4, PaneFocusDirection.Right);
        Type(latest, 3, "stale");
        Type(latest, 4, "abc한글\r");
        Check(received["B"] == "xabc한글\r", "only the latest move delivers in order");
        panes.ActivatePane(left);
        Type(latest, 4, "변경");
        panes.ActivatePane(right);
        panes.Remove("B");
        panes.Add("replacement");
        Type(latest, 4, "종료");
        Check(received["A"] == "xabc" && received["B"] == "xabc한글\r", "no IME fallback after target change or close");
        Check(latest.Resolve(4) == null, "a closed target cannot redirect keys");
    }

    private static void FindsNeighbors()
    {
        var (panes, left) = Create("shell");
        int? Find(PaneFocusDirection direction) => panes.Neighbor(direction, Width, Height);
        Check(Find(PaneFocusDirection.Right) is null, "single pane");
        var top = Split(panes, left);
        var bottom = Split(panes, top, Down);
        Check(Find(PaneFocusDirection.Down) == bottom, "move down");
        panes.ActivatePane(bottom);
        Check(Find(PaneFocusDirection.Up) == top && Find(PaneFocusDirection.Left) == left, "move up or left");
        Check(Find(PaneFocusDirection.Right) is null, "no wrap");
        panes.ActivatePane(left);
        Check(Find(PaneFocusDirection.Right) == top, "equal spans prefer first");
        var divider = panes.Arrange(Width, Height).Boundaries.Single(b => b.Direction == Down);
        panes.MoveBoundary(divider.SplitId, 300, Width, Height);
        Check(Find(PaneFocusDirection.Right) == bottom && panes.ActiveTab == "shell", "prefer larger overlap");
    }

    private static (PaneWorkspace<string> Panes, int A) Create(params string[] tabs)
    {
        var panes = new PaneWorkspace<string>();
        foreach (var tab in tabs) panes.Add(tab);
        return (panes, panes.ActivePane);
    }

    private static int Split(PaneWorkspace<string> panes, int from, PaneSplitDirection direction = Right)
    {
        var before = panes.PaneIds;
        panes.ActivatePane(from);
        Check(panes.SplitActive(direction, Width, Height) == PaneSplitCheck.Allowed, "the split is allowed");
        Check(panes.ActivePane == from, "splitting keeps the active pane");
        return panes.PaneIds.Except(before).Single();
    }

    private static void MergesInReverseOrderOfCreation(PaneSplitDirection direction)
    {
        var (panes, a) = Create("a");
        var b = Split(panes, a);
        var c = Split(panes, b, direction);
        var d = Split(panes, a, direction);
        Check(panes.PaneIds.SequenceEqual([a, d, b, c]), "each new pane is beside the pane it came from");
        foreach (var (pane, tab) in new[] { (b, "b"), (c, "c"), (d, "d") })
        {
            panes.ActivatePane(pane);
            panes.Add(tab);
        }
        panes.ActivatePane(b);

        Check(panes.MergeNewest() && Tabs(panes, a) == "a,d" && panes.ActivePane == b, "D joins A first");
        Check(panes.MergeNewest() && Tabs(panes, b) == "b,c" && panes.ActivePane == b, "C joins B next");
        Check(panes.MergeNewest() && Tabs(panes, a) == "a,d,b,c" && panes.ActiveTab == "b",
            "B joins A last and the session in use stays selected");
        Check(!panes.MergeNewest() && panes.PaneCount == 1 && panes.ActiveTab == "b",
            "joining a single pane does nothing");
    }

    private static void KeepsTabOrderAndSelection()
    {
        var (panes, a) = Create("1", "2", "3", "4");
        var b = Split(panes, a);
        Check(panes.Move("3", b, 0) && panes.Move("4", b, 1), "tabs move to the new pane");
        Check(panes.Reorder(b, ["4", "3"]) && Tabs(panes, b) == "4,3", "the new pane keeps its own order");
        panes.Select("2");
        Check(panes.MergeNewest() && Tabs(panes, a) == "1,2,4,3" && panes.ActiveTab == "2",
            "joined tabs follow the origin's tabs and the selection stays");
    }

    private static void PromotesTheSiblingOfAFoldedPane()
    {
        var (panes, a) = Create("a", "b");
        var b = Split(panes, a);
        panes.Move("b", b, 0);
        var c = Split(panes, b);
        Check(panes.Move("b", c, 0), "the last tab of B moves to C");
        Check(panes.PaneIds.SequenceEqual([a, c]) && panes.ActivePane == c, "B folds and C takes its place");
        Check(panes.MergeNewest() && panes.PaneCount == 1 && Tabs(panes, a) == "a,b" && panes.ActiveTab == "b",
            "the next join puts C into A");
        Check(!panes.MergeNewest(), "the folded split left no history");

        (panes, a) = Create("a", "b");
        b = Split(panes, a);
        panes.Move("b", b, 0);
        Check(panes.Move("a", b, 1) && panes.PaneIds.SequenceEqual([b]) && Tabs(panes, b) == "b,a",
            "the original pane can fold as well");
        panes.Remove("a");
        panes.Remove("b");
        Check(panes.PaneCount == 1 && panes.ActiveTab is null, "the only pane stays when its last tab closes");
    }

    private static void PromotesAWholeLayout()
    {
        // Z | (A | (B / C)): removing A moves B and C up, and the first split still ends in Z.
        var (panes, z) = Create("z");
        var a = Split(panes, z);
        panes.ActivatePane(a);
        panes.Add("a");
        var b = Split(panes, a);
        panes.ActivatePane(b);
        panes.Add("b");
        var c = Split(panes, b, Down);
        panes.ActivatePane(c);
        panes.Add("c");
        panes.ActivatePane(a);
        Check(panes.Remove("a") && panes.PaneIds.SequenceEqual([z, b, c]) && panes.ActivePane == b,
            "a closed last tab folds its pane and promotes the layout beside it");
        Check(panes.MergeNewest() && Tabs(panes, b) == "b,c", "C joins B");
        Check(panes.MergeNewest() && Tabs(panes, z) == "z,b,c" && !panes.MergeNewest(), "B joins Z");
    }

    private static void HandlesEmptyPanes()
    {
        var (panes, a) = Create("a");
        var b = Split(panes, a);
        Check(panes.TabsIn(b).Count == 0 && panes.SelectedIn(b) is null, "a new pane is empty and stays");
        Check(panes.MergeNewest() && Tabs(panes, a) == "a" && panes.ActiveTab == "a", "an empty pane joins at once");

        b = Split(panes, a);
        panes.ActivatePane(b);
        Check(panes.ActiveTab is null, "an empty active pane has no session");
        Check(panes.MergeNewest() && panes.ActiveTab == "a", "the origin's tab is selected after an empty pane");

        b = Split(panes, a);
        Check(!panes.RemoveEmptyPane(a) && panes.RemoveEmptyPane(b) && !panes.RemoveEmptyPane(a),
            "only an empty extra pane can be removed");
        Check(!panes.MergeNewest(), "a removed pane leaves no history");

        b = Split(panes, a);
        panes.Remove("a");
        Check(panes.PaneIds.SequenceEqual([b]) && panes.ActivePane == b, "an emptied pane folds beside an empty one");
        panes.Add("next");
        Check(Tabs(panes, b) == "next", "the remaining pane takes the replacement tab");
    }

    private static void LimitsSplitsWithoutHistory()
    {
        var (panes, a) = Create("a");
        var bottom = Split(panes, a, Down);
        panes.ActivatePane(bottom);
        Check(panes.SplitActive(Down, Width, Height) == PaneSplitCheck.TooManyRows &&
              panes.ActivePane == bottom && panes.ActiveTab is null, "no third row even from an empty pane");
        Split(panes, bottom);
        Check(panes.MergeNewest() && panes.MergeNewest() && !panes.MergeNewest(),
            "the other direction works and a refused split adds no history");

        (panes, _) = Create("a");
        Check(panes.SplitActive(Right, PaneWorkspace<string>.MinPaneWidth * 2, Height) == PaneSplitCheck.TooSmall &&
              panes.SplitActive(Down, Width, PaneWorkspace<string>.MinPaneHeight * 2) == PaneSplitCheck.TooSmall &&
              panes.SplitActive(Right, Width, 199) == PaneSplitCheck.TooSmall &&
              panes.SplitActive(Down, 239, Height) == PaneSplitCheck.TooSmall &&
              panes.PaneCount == 1, "both dimensions and the divider must fit");
        Check(panes.SplitActive(Right, 486, 200) == PaneSplitCheck.Allowed &&
              panes.SplitActive(Down, 485, Height) == PaneSplitCheck.TooSmall &&
              panes.SplitActive(Down, 486, 406) == PaneSplitCheck.Allowed,
            "the whole layout must fit, including dividers, even when only one column is split");
        Check(panes.SplitActive(Right, 800, Height) == PaneSplitCheck.TooSmall,
            "room elsewhere cannot compensate for a narrow active pane");
    }

    private static int[] FourColumns(PaneWorkspace<string> panes, int first)
    {
        var third = Split(panes, first);
        var second = Split(panes, first);
        var fourth = Split(panes, third);
        return [first, second, third, fourth];
    }

    private static void SplitsEveryColumnAndJoinsInReverse()
    {
        var (panes, a) = Create("a");
        var columns = FourColumns(panes, a);
        var outer = panes.Arrange(Width, Height).Boundaries.Single(b => b.Area.Width == Width);
        Check(panes.MoveBoundary(outer.SplitId, 700, Width, Height), "resize the first pair of columns");
        var added = new List<int> { columns[2], columns[1], columns[3] };
        foreach (var column in columns)
        {
            panes.ActivatePane(column);
            Check(panes.CheckSplit(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns &&
                  panes.SplitActive(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns,
                "neither resizing nor changing focus allows a fifth column");
            added.Add(Split(panes, column, Down));
        }
        Check(panes.PaneCount == 8 && panes.Arrange(978, 406).Panes.Values.All(
            rect => rect.Width == 240 && rect.Height == 200), "eight panes fit exactly with their dividers");
        var drag = new PaneTabDrag<string>(panes);
        foreach (var id in added)
        {
            panes.ActivatePane(a);
            var tab = $"session-{id}";
            panes.Add(tab);
            Check(drag.Begin(tab, out var operation) && drag.ReserveDrop(operation, id, 0) &&
                  drag.Complete(operation, tab, a, panes.TabsIn(a)) &&
                  !drag.Complete(operation, tab, a, panes.TabsIn(a)) &&
                  panes.ActivePane == id && ReferenceEquals(panes.ActiveTab, tab) && panes.PaneCount == 8,
                "each empty pane accepts its tab once and becomes the active target");
        }
        var sessions = panes.AllTabs;
        var active = panes.ActiveTab;
        Check(panes.SplitActive(Down, Width, Height) == PaneSplitCheck.TooManyRows &&
              panes.SplitActive(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns &&
              panes.Arrange(200, 100).Panes.Count == 8 && panes.AllTabs.SequenceEqual(sessions) &&
              panes.ActiveTab == active && Near(panes.Arrange(Width, Height).Boundaries
                  .Single(b => b.SplitId == outer.SplitId).Bounds.X, 700),
            "failed splits and shrinking keep every tab, the selection and the outer ratio");
        foreach (var id in added.AsEnumerable().Reverse())
        {
            Check(panes.MergeNewest() && !panes.HasPane(id) && panes.ActiveTab == active &&
                  panes.AllTabs.SequenceEqual(sessions, ReferenceEqualityComparer.Instance),
                "each join removes the newest pane and keeps the same session objects in order");
        }
        Check(!panes.MergeNewest() && panes.ActivePane == a, "seven joins restore one pane");
        Split(panes, a);
    }

    private static void SplitsBothRowsIndependently()
    {
        var (panes, a) = Create("a");
        var bottom = Split(panes, a, Down);
        var top = FourColumns(panes, a);
        Check(panes.SplitActive(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns,
            "four columns in the top row block a fifth there");
        var lower = FourColumns(panes, bottom);
        Check(panes.PaneIds.SequenceEqual(top.Concat(lower)), "the shorter row can still grow to four columns");
        Check(panes.MergeNewest() && panes.CheckSplit(Right, Width, Height) == PaneSplitCheck.Allowed,
            "joining restores room in this row");
        panes.ActivatePane(top[0]);
        Check(panes.CheckSplit(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns,
            "joining in another row does not release a column here");
    }

    private static void RechecksAfterMoveAndFold()
    {
        var (panes, a) = Create("a", "b", "c");
        var right = Split(panes, a);
        var bottom = Split(panes, right, Down);
        var last = Split(panes, bottom);
        Split(panes, a);
        panes.Move("b", bottom, 0);
        panes.Move("c", last, 0);
        panes.ActivatePane(a);
        Check(panes.SplitActive(Right, Width * 4, Height) == PaneSplitCheck.TooManyColumns,
            "a nested wider row counts against a neighbouring subtree");
        Check(panes.Move("c", bottom, 0) && panes.ActiveTab == "c" && !panes.HasPane(last),
            "moving the last tab folds the older split");
        var replacement = Split(panes, bottom);
        Check(panes.Move("b", replacement, 0) && panes.MergeNewest() && Tabs(panes, bottom) == "c,b" &&
              panes.ActiveTab == "b" && panes.MergeNewest() && panes.ActivePane == bottom &&
              panes.MergeNewest() && panes.MergeNewest() && !panes.MergeNewest() &&
              Tabs(panes, a) == "a,c,b" && panes.ActiveTab == "b",
            "only the folded split drops out of history and the moved tab stays in place");
    }

    private static void KeepsFocusOnMerge()
    {
        var (panes, a) = Create("a", "b", "c");
        var b = Split(panes, a);
        panes.Move("b", b, 0);
        var c = Split(panes, b);
        panes.Move("c", c, 0);
        panes.Select("a");
        Check(panes.MergeNewest() && panes.ActiveTab == "a" && panes.SelectedIn(b) == "b",
            "a join elsewhere changes neither the focus nor the origin's selection");

        (panes, a) = Create("a", "b");
        b = Split(panes, a);
        panes.Move("b", b, 0);
        c = Split(panes, b);
        panes.Select("a");
        panes.Remove("a");
        Check(panes.ActiveTab == "b" && panes.PaneIds.SequenceEqual([b, c]), "the pane beside a folded one becomes active");
    }

    private static void MovesAndReorders()
    {
        var (panes, a) = Create("1", "2", "3");
        var b = Split(panes, a);
        Check(!panes.Move("1", a, 2) && !panes.Move("none", b, 0) && !panes.Move("1", 99, 0),
            "a drop outside another pane changes nothing");
        Check(Tabs(panes, a) == "1,2,3" && panes.ActiveTab == "3" && panes.ActivePane == a,
            "a cancelled move keeps position and focus");
        Check(!panes.Reorder(a, ["1", "2"]) && !panes.Reorder(a, ["1", "2", "2"]) &&
              !panes.Reorder(a, ["1", "2", "4"]) && !panes.Reorder(a, ["1", "2", "3"]),
            "an incomplete, foreign, or unchanged order is refused");
        Check(panes.Move("3", b, 99) && panes.Move("2", b, 0) && Tabs(panes, b) == "2,3" && panes.ActiveTab == "2",
            "a tab is inserted at the drop position and becomes active");
        Check(panes.SelectedIn(a) == "1", "the source selects a neighbour of the moved tab");
        Check(panes.SelectInPane(b, "3") && panes.ActivePane == b && !panes.SelectInPane(a, "3"),
            "a selection is restored only in the tab's own pane");
    }

    private static void RestoresRatios()
    {
        var (panes, a) = Create("a");
        var b = Split(panes, a);
        var layout = panes.Arrange(Width, Height);
        Check(layout.Panes[a].Width == layout.Panes[b].Width, "a split starts at one to one");
        var outer = layout.Boundaries.Single().SplitId;
        Check(panes.MoveBoundary(outer, 800, Width, Height) &&
              Near(panes.Arrange(Width, Height).Panes[a].Width, 800), "a boundary follows the pointer");
        var c = Split(panes, a, Down);
        var inner = panes.Arrange(Width, Height).Boundaries.Single(item => item.SplitId != outer).SplitId;
        Check(panes.MoveBoundary(inner, 0, Width, Height) &&
              Near(panes.Arrange(Width, Height).Panes[a].Height, PaneWorkspace<string>.MinPaneHeight),
            "a boundary stops at the minimum size");

        var small = panes.Arrange(560, 500);
        Check(Near(small.Panes[b].Width, PaneWorkspace<string>.MinPaneWidth), "a small window keeps the minimum size");
        var tiny = panes.Arrange(200, 100);
        Check(tiny.Panes.Values.All(pane => pane.Width >= 0 && pane.Height >= 0 && pane.X + pane.Width <= 200.001 &&
                                            pane.Y + pane.Height <= 100.001), "a tiny window still holds every pane");
        Check(!panes.MoveBoundary(outer, 50, 200, 100), "a boundary cannot move without room");
        Check(Near(panes.Arrange(Width, Height).Panes[a].Width, 800), "a window that grows back shows the same ratio");

        Check(panes.MergeNewest(), "the inner split is joined");
        layout = panes.Arrange(Width, Height);
        Check(Near(layout.Panes[a].Width, 800) && Near(layout.Panes[a].Height, Height) && !layout.Panes.ContainsKey(c),
            "the freed space goes back to the origin and the other ratio stays");
        Check(!panes.MoveBoundary(inner, 300, Width, Height) && !panes.MoveBoundary(outer, double.NaN, Width, Height),
            "a removed boundary or an invalid size is ignored");
    }

    // Whatever the order of operations: no tab is lost or doubled, and joining always ends in one pane.
    private static void SurvivesRandomUse()
    {
        var random = new Random(121);
        for (var round = 0; round < 300; round++)
        {
            var (panes, _) = Create("0", "1", "2", "3", "4");
            var open = panes.AllTabs.ToHashSet();
            for (var step = 0; step < 40; step++)
            {
                var pane = panes.PaneIds[random.Next(panes.PaneCount)];
                var tab = panes.AllTabs.Count > 0 ? panes.AllTabs[random.Next(panes.AllTabs.Count)] : null;
                switch (random.Next(7))
                {
                    case 0 or 1: panes.SplitActive(random.Next(2) == 0 ? Right : Down, 2400, 1800); break;
                    case 2 or 3 when tab is not null: panes.Move(tab, pane, random.Next(4)); break;
                    case 4: panes.MergeNewest(); break;
                    case 5: panes.ActivatePane(pane); break;
                    case 6 when tab is not null && open.Count > 2: panes.Remove(tab); open.Remove(tab); break;
                }
                var tabs = panes.AllTabs;
                Check(tabs.Count == open.Count && open.SetEquals(tabs), "every open tab is in exactly one pane");
                Check(panes.HasPane(panes.ActivePane) && panes.PaneCount is >= 1 and <= PaneWorkspace<string>.MaxPanes,
                    "the active pane exists within the pane limit");
                Check(panes.PaneIds.All(id => panes.TabsIn(id).Count == 0
                    ? panes.SelectedIn(id) is null : panes.TabsIn(id).Contains(panes.SelectedIn(id)!)),
                    "every pane with tabs has one of them selected");
                Check(panes.Arrange(Width, Height).Boundaries.Count == panes.PaneCount - 1, "one boundary per split");
            }
            var active = panes.ActiveTab;
            for (var left = panes.PaneCount - 1; left > 0; left--) Check(panes.MergeNewest(), "every split can be joined");
            Check(!panes.MergeNewest() && panes.PaneCount == 1 && (active is null || panes.ActiveTab == active),
                "joining everything keeps the session in use");
        }
    }

    private static void DragEndsOnce()
    {
        var (panes, a) = Create("1", "2", "3");
        var b = Split(panes, a);
        var drag = new PaneTabDrag<string>(panes);
        Check(!drag.Begin("none", out _) && !drag.IsActive, "an unknown tab starts no drag");

        Check(drag.Begin("2", out var id) && !drag.CanDropOn(id, a) && drag.CanDropOn(id, b) && drag.ReserveDrop(id, b, 0),
            "another pane accepts the tab");
        Check(Tabs(panes, a) == "1,2,3", "a reserved drop moves nothing yet");
        Check(drag.Complete(id, "2", a, panes.TabsIn(a)) && Tabs(panes, b) == "2" && panes.ActiveTab == "2" && !drag.IsActive,
            "the end of the drag moves the tab");
        Check(!drag.Complete(id, "2", a, panes.TabsIn(a)) && Tabs(panes, a) == "1,3", "a repeated end changes nothing");

        // The press on 1 selected it. Escape, or a drop outside a pane, undoes that.
        panes.Select("2");
        drag.RememberPress(panes.ActivePane, a, panes.SelectedIn(a));
        panes.Select("1");
        Check(drag.Begin("1", out id) && drag.Complete(id, "1", a, panes.TabsIn(a)) && panes.ActiveTab == "2" &&
              panes.SelectedIn(a) == "3" && Tabs(panes, a) == "1,3", "a cancelled drag restores place, selection, and pane");

        Check(drag.Begin("1", out id) && drag.Complete(id, "1", a, ["3", "1"]) && Tabs(panes, a) == "3,1" && panes.ActiveTab == "1",
            "a drop in the same strip keeps the new order");

        // The strip can still report a drop, or its own new order, after Escape.
        Check(drag.Begin("3", out id) && drag.ReserveDrop(id, b, 0), "a drop is reserved before Escape");
        drag.Refuse(id);
        Check(drag.IsActive && !drag.CanDropOn(id, b) && !drag.ReserveDrop(id, b, 0) && drag.Complete(id, "3", a, ["1", "3"]) &&
              Tabs(panes, a) == "3,1" && Tabs(panes, b) == "2" && panes.ActiveTab == "1", "Escape refuses every drop");
        Check(drag.Begin("3", out id) && drag.CanDropOn(id, b), "the next drag is accepted again");
        drag.Cancel(id);
    }

    private static void ConsecutiveDragsAreIndependent()
    {
        foreach (var cancel in new[] { false, true })
        {
            var (panes, a) = Create("1", "2");
            var b = Split(panes, a);
            var drag = new PaneTabDrag<string>(panes);
            Check(drag.Begin("1", out var first), "start the first drag");
            bool FinishFirst() => drag.Complete(first, "1", a, ["2", "1"]);
            if (cancel) drag.Cancel(first);
            else
            {
                drag.Refuse(first);
                Check(FinishFirst(), "Escape finishes without reordering");
            }

            Check(drag.Begin("1", out var second) && first != second && drag.ReserveDrop(second, b, 0),
                "drag the same tab from the same pane again");
            Check(!drag.Begin("1", out _) && !FinishFirst() && !drag.ReserveDrop(first, b, 0),
                "overlapping starts and late reports cannot replace the second drag");
            drag.Refuse(first);
            drag.Cancel(first);
            Check(drag.IsCurrent(second) && Tabs(panes, a) == "1,2" &&
                drag.Complete(second, "1", a, panes.TabsIn(a)) && Tabs(panes, b) == "1" && Tabs(panes, a) == "2",
                "only the second completion commits the reserved move");

            Check(drag.Begin("1", out var last) && drag.ReserveDrop(last, a, 0), "start before teardown");
            drag.Cancel(last);
            drag.Cancel(last);
            Check(!drag.IsActive && !drag.Complete(last, "1", b, []) && Tabs(panes, b) == "1",
                "teardown is idempotent and discards the pending move");
        }
    }

    private static void DragSurvivesALostSource()
    {
        // A has two tabs, B one whose session ends by itself, and C was split from A last.
        // The end is either never reported, reported late, or preceded by a reserved drop.
        foreach (var reserved in new[] { false, true })
        foreach (var late in new[] { false, true })
        {
            var (panes, a) = Create("1", "2", "b", "c");
            var b = Split(panes, a);
            panes.Move("b", b, 0);
            var c = Split(panes, a);
            panes.Move("c", c, 0);
            var drag = new PaneTabDrag<string>(panes);
            Check(drag.Begin("b", out var previous), "B's last tab is dragged");
            if (reserved) Check(drag.ReserveDrop(previous, a, 1), "a drop on A is reserved");

            Check(panes.Remove("b") && drag.CancelIfGone() && !drag.IsActive && !drag.CancelIfGone(),
                "the end of the session ends its drag once");
            Check(panes.PaneIds.SequenceEqual([a, c]), "B folds");
            Check(panes.Select("1") && panes.Select("2") && panes.ActivatePane(c), "tabs and panes can be chosen");

            Check(drag.Begin("1", out var id) && drag.ReserveDrop(id, c, 1), "the next drag starts");
            if (late)
                Check(!drag.Complete(previous, "b", b, []) && drag.IsActive && Tabs(panes, a) == "1,2",
                    "a late end of the old drag leaves the new one alone");
            Check(drag.Complete(id, "1", a, panes.TabsIn(a)) && Tabs(panes, c) == "c,1", "the next drag moves its tab");
            Check(panes.MergeNewest() && Tabs(panes, a) == "2,c,1" && !panes.MergeNewest(), "C still joins A");
            Split(panes, a);
            Check(panes.AllTabs.Order().SequenceEqual(["1", "2", "c"]), "no tab is lost or doubled after the next split");
        }

        // Closing something else leaves the drag running, except for a drop on a closed pane.
        var (others, first) = Create("1", "2", "3", "4");
        var second = Split(others, first);
        others.Move("4", second, 0);
        var running = new PaneTabDrag<string>(others);
        running.RememberPress(second, first, "3");
        Check(running.Begin("1", out var current) && running.ReserveDrop(current, second, 0), "a drop on the second pane is reserved");
        others.Remove("2");
        Check(!running.CancelIfGone() && running.IsActive, "an unrelated closed tab does not end the drag");
        others.Remove("4");
        Check(!running.CancelIfGone() && !running.CanDropOn(current, second), "a closed target pane takes no drop");
        others.Remove("3");
        running.CancelIfGone();
        Check(running.Complete(current, "1", first, others.TabsIn(first)) && Tabs(others, first) == "1" && others.ActiveTab == "1",
            "the drag ends without returning to a closed tab or pane");
    }

    private static void NumbersTabsFromTheLeft()
    {
        var (panes, a) = Create("1", "2", "3");
        var b = Split(panes, a);
        var c = Split(panes, b, Down);
        panes.Move("3", b, 0);
        Check(string.Join(',', panes.AllTabs) == "1,2,3", "tabs count from the left pane to the right one");
        panes.Move("1", b, 1);
        Check(string.Join(',', panes.AllTabs) == "2,3,1", "a dragged tab takes the number of its new place");
        panes.Move("2", c, 0);
        Check(string.Join(',', panes.AllTabs) == "3,1,2", "the upper pane comes before the lower one");
    }

    private static string Tabs(PaneWorkspace<string> panes, int pane) => string.Join(',', panes.TabsIn(pane));
    private static bool Near(double first, double second) => Math.Abs(first - second) < 0.001;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Split panes: {message}");
    }
}
