using sutty.UI.Services;

internal static class MultiSessionSelectionSelfTests
{
    public static void Run()
    {
        AllSixteenTabsAreAccessibleWithPageLocalSelection();
        RefreshRetainsRunningSlotsWithoutRetargeting();
        EmptyAndDuplicateSessionsAreSafe();
        MixedSelectionRejectsHiddenAndUnavailableTargets();
        SelectionTracksScopeAndConnectionChanges();
        ReentryClearsTargetsWithoutLosingResults();
        FixedGridKeepsThreeColumnsAtFractionalWidths();
        DraftIsClearedOnlyAfterExactApproval();
        Console.WriteLine("Multi-session selection and paging self-tests passed.");
    }

    private static MultiSessionSelectionState<object, Slot> CreateState() => new(
        session => new Slot(session) { IsSelected = true },
        slot => slot.Session,
        slot => slot.IsSelected,
        (slot, selected) => slot.IsSelected = selected,
        slot => slot.IsEligible);

    private static void AllSixteenTabsAreAccessibleWithPageLocalSelection()
    {
        var state = CreateState();
        var sessions = Enumerable.Range(0, 16).Select(_ => new object()).ToArray();
        state.SetSessions(sessions);
        Assert(state.PageCount == 2 && state.AllSlots.Count == 16,
            "all sixteen supported tabs are available on two pages");
        Assert(state.GetSelectedSlots().Count == 0,
            "new sessions remain unchecked even if a slot factory defaults to selected");

        var suffixes = new Dictionary<Slot, string>();
        state.UpdateTabNumbers(_ => ("PowerShell", "local"), (slot, suffix) => suffixes[slot] = suffix);
        Assert(state.AllSlots.Select(slot => suffixes[slot]).SequenceEqual(
            Enumerable.Range(1, 16).Select(number => $" #{number}")), "absolute tab numbers span pages");
        state.UpdateTabNumbers(slot => ("SSH", slot == state.AllSlots[0] ? "root@other" : "root@host"),
            (slot, suffix) => suffixes[slot] = suffix);
        Assert(suffixes[state.AllSlots[0]] == "" && suffixes[state.AllSlots[1]] == " #2" &&
            suffixes[state.AllSlots[15]] == " #16", "only identical SSH labels share numbering");

        var firstPage = state.GetPageSlots();
        Assert(firstPage.Count == 9 && firstPage.All(slot => slot is not null),
            "the first page has exactly nine session cards");
        state.SelectEligibleOnPage();
        var firstPageTargets = state.GetSelectedSlots();
        Assert(firstPageTargets.Select(slot => slot.Session).SequenceEqual(sessions.Take(9)),
            "Select page on page one captures only its nine tabs");

        state.MovePage(1);
        var lastPage = state.GetPageSlots();
        Assert(lastPage.Take(7).Select(slot => slot?.Session).SequenceEqual(sessions.Skip(9)) &&
               lastPage.Skip(7).Count() == 2 && lastPage.Skip(7).All(slot => slot is null),
            "the second page shows tabs ten to sixteen and two empty cards");
        Assert(state.GetSelectedSlots().Count == 0 && state.AllSlots.All(slot => !slot.IsSelected),
            "switching pages clears every checked target");

        state.SelectEligibleOnPage();
        Assert(state.GetSelectedSlots().Select(slot => slot.Session).SequenceEqual(sessions.Skip(9)),
            "Select page on page two targets only tabs ten to sixteen");
        state.MovePage(1);
        Assert(state.PageIndex == 1 && state.GetSelectedSlots().Count == 7,
            "an out-of-bounds page request leaves the current selection intact");

        state.MovePage(-1);
        Assert(state.PageIndex == 0 && state.GetSelectedSlots().Count == 0,
            "returning to the first page cannot restore its old selection");
        Assert(firstPageTargets.Select(slot => slot.Session).SequenceEqual(sessions.Take(9)),
            "changing pages after capturing targets cannot change the approved target identities");
    }

    private static void RefreshRetainsRunningSlotsWithoutRetargeting()
    {
        var state = CreateState();
        var sessions = Enumerable.Range(0, 12).Select(_ => new object()).ToArray();
        state.SetSessions(sessions);
        state.MovePage(1);
        var runningSlot = state.AllSlots[10];
        state.SetSelected(runningSlot, true);
        runningSlot.Output = "running";

        state.SetSessions(sessions.Append(new object()).ToArray());
        Assert(state.PageIndex == 1 && state.GetSelectedSlots().SequenceEqual(new[] { runningSlot }),
            "adding a tab to the active page preserves only the explicitly selected session");

        var addedSession = new object();
        var reordered = new[] { sessions[10], addedSession, sessions[0], sessions[11] };
        state.SetSessions(reordered);
        Assert(ReferenceEquals(state.AllSlots[0], runningSlot) && state.GetSelectedSlots().Count == 0,
            "losing the final page retains slot identity and clears the old page's selection");
        Assert(!state.AllSlots[1].IsSelected,
            "a newly opened session does not inherit a closed or selected slot's checkbox");
        Assert(state.PageIndex == 0 && state.PageCount == 1,
            "closing sessions on the final page returns to the remaining page");
        runningSlot.Output = "completed after refresh";
        Assert(state.GetPageSlots()[0]!.Output == "completed after refresh",
            "an in-flight completion updates the retained card after a refresh");

        state.SetSessions(new[] { addedSession, sessions[0] });
        Assert(state.GetSelectedSlots().Count == 0 && ReferenceEquals(runningSlot.Session, sessions[10]),
            "closed targets are removed and their running slot is never retargeted");
        runningSlot.Output = "late completion from a closed session";
        Assert(state.AllSlots.All(slot => string.IsNullOrEmpty(slot.Output)),
            "late output from a closed session cannot appear on a replacement session");
        state.SetSessions(new[] { sessions[10] });
        Assert(!ReferenceEquals(state.AllSlots[0], runningSlot) && !state.AllSlots[0].IsSelected,
            "a removed and later registered session must be selected again");
    }

    private static void EmptyAndDuplicateSessionsAreSafe()
    {
        var state = CreateState();
        state.SetSessions(Array.Empty<object>());
        state.SelectEligibleOnPage();
        Assert(state.PageCount == 1 && state.GetPageSlots().Count == 9 &&
               state.GetPageSlots().All(slot => slot is null) && state.GetSelectedSlots().Count == 0,
            "an empty workspace keeps nine placeholders and cannot select a broadcast target");

        var session = new object();
        state.SetSessions(new[] { session, session });
        state.SelectEligibleOnPage();
        Assert(state.AllSlots.Count == 1 && state.GetSelectedSlots().Count == 1,
            "a duplicate session reference cannot receive the same broadcast twice");
    }

    private static void MixedSelectionRejectsHiddenAndUnavailableTargets()
    {
        var state = CreateState();
        var sessions = Enumerable.Range(0, 16).Select(_ => new object()).ToArray();
        state.SetSessions(sessions);
        // Running integrated SSH and local/external terminals are eligible. These
        // three entries model disconnected SSH and closed/starting local terminals.
        state.AllSlots[1].IsEligible = false;
        state.AllSlots[4].IsEligible = false;
        state.AllSlots[8].IsEligible = false;
        state.SelectEligibleOnPage();
        Assert(state.EligibleCount == 6 && state.GetSelectedSlots().Select(slot => slot.Session).SequenceEqual(
                new[] { sessions[0], sessions[2], sessions[3], sessions[5], sessions[6], sessions[7] }),
            "bulk selection counts and selects only eligible tabs on the visible page");
        state.SetSelected(state.AllSlots[1], true);
        state.SetSelected(state.AllSlots[12], true);
        Assert(!state.AllSlots[1].IsSelected && !state.AllSlots[12].IsSelected,
            "individual selection cannot bypass connection eligibility or select an invisible target");
        state.AllSlots[12].IsSelected = true;
        Assert(state.GetSelectedSlots().Count == 6,
            "the execution target snapshot excludes a stale hidden checkbox even before cleanup");
        state.ResetSelection();
        Assert(state.AllSlots.All(slot => !slot.IsSelected),
            "Clear all resets raw flags on eligible, ineligible and invisible slots");
    }

    private static void SelectionTracksScopeAndConnectionChanges()
    {
        var state = CreateState();
        var sessions = Enumerable.Range(0, 16).Select(_ => new object()).ToArray();
        state.SetSessions(sessions);
        state.SelectEligibleOnPage();
        var disconnected = state.AllSlots[2];
        disconnected.IsEligible = false;
        Assert(state.GetSelectedSlots().Count == 8,
            "a disconnect excludes the target immediately without requiring a checkbox refresh");
        state.ResetSelection();
        Assert(!disconnected.IsSelected && state.AllSlots.All(slot => !slot.IsSelected),
            "Clear all removes a selected flag after the slot becomes ineligible");
        disconnected.IsEligible = true;
        Assert(!disconnected.IsSelected,
            "reconnection does not restore a previously cleared target selection");

        state.SetSelected(state.AllSlots[0], true);
        var selectedMovedOut = state.AllSlots[0];
        state.SetSessions(sessions.Skip(1).Append(sessions[0]).ToArray());
        Assert(ReferenceEquals(state.AllSlots[15], selectedMovedOut) && !selectedMovedOut.IsSelected,
            "moving a selected tab out of the visible nine clears its selection without replacing its running slot");
        Assert(state.GetSelectedSlots().Count == 0 && !state.AllSlots[8].IsSelected,
            "a newly visible tab never inherits an outgoing selection");
    }

    private static void FixedGridKeepsThreeColumnsAtFractionalWidths()
    {
        var minimumWidth = 3 * MultiSessionGridGeometry.MinimumCellWidth + 2 * MultiSessionGridGeometry.Spacing;
        var minimumHeight = 3 * MultiSessionGridGeometry.MinimumCellHeight + 2 * MultiSessionGridGeometry.Spacing;
        Assert(MultiSessionGridGeometry.FromViewport(884, 643.3).Height <= 643.3 &&
               MultiSessionGridGeometry.FromViewport(884, 616).CellHeight == 200,
            "the standard 1280×800 viewport fits three rows while smaller windows retain readable cards");
        foreach (var width in new[] { 0d, 1d, 585d, 586d, 587d, 923.5d, 1000d, double.NaN, double.PositiveInfinity })
        foreach (var height in new[] { 0d, 400d, 615d, 616d, 643.3d, 646d, 801.75d, double.PositiveInfinity })
        {
            var geometry = MultiSessionGridGeometry.FromViewport(width, height);
            var positions = Enumerable.Range(0, 9).Select(geometry.Position).ToArray();
            Assert(double.IsFinite(geometry.Width) && double.IsFinite(geometry.Height) &&
                   geometry.Width >= minimumWidth && geometry.Height >= minimumHeight,
                "initial, narrow and unbounded measurements retain readable finite cell dimensions");
            Assert(positions.Select(position => position.X).Distinct().Count() == 3 &&
                   positions.Select(position => position.Y).Distinct().Count() == 3 &&
                   positions[0].Y == positions[2].Y && positions[3].X == positions[0].X &&
                   positions[8].X + geometry.CellWidth == geometry.Width &&
                   positions[8].Y + geometry.CellHeight == geometry.Height,
                "all nine cards occupy exactly three columns and three rows regardless of fractional viewport size");
            Assert(!double.IsFinite(width) || width < minimumWidth || geometry.Width <= width,
                "three columns including both gaps fit the usable viewport when it meets the minimum width");
            Assert(!double.IsFinite(height) || height < minimumHeight || geometry.Height <= height,
                "three rows including both gaps fit the usable viewport when it meets the minimum height");
        }
    }

    private static void ReentryClearsTargetsWithoutLosingResults()
    {
        var state = CreateState();
        var sessions = Enumerable.Range(0, 12).Select(_ => new object()).ToArray();
        state.SetSessions(sessions);
        state.MovePage(1);
        state.SelectEligibleOnPage();
        var resultSlot = state.AllSlots[9];
        resultSlot.Output = "previous result";
        state.AllSlots[10].IsEligible = false;
        state.ResetSelection();
        Assert(state.GetSelectedSlots().Count == 0 && state.AllSlots.All(slot => !slot.IsSelected),
            "a new Multi visit clears connected, unavailable and off-page targets");
        Assert(ReferenceEquals(state.GetPageSlots()[0], resultSlot) && resultSlot.Output == "previous result",
            "resetting targets retains slot identity and previous command results");
        state.SetSessions(sessions);
        Assert(state.GetSelectedSlots().Count == 0 && ReferenceEquals(state.GetPageSlots()[0], resultSlot),
            "refreshing after reentry cannot revive target selection");
    }

    private static void DraftIsClearedOnlyAfterExactApproval()
    {
        var draft = new BroadcastCommandDraft();
        draft.Update("  printf one\r\nprintf two\r  ");
        var submitted = draft.Submit();
        Assert(submitted.Command == "printf one\nprintf two",
            "preview command is normalized exactly once");
        Assert(draft.Text.Length > 0,
            "submitting without approval retains the draft on zero targets, invalid state or cancelled confirmation");
        Assert(!draft.TryApprove(new BroadcastCommandSubmission("saved command")) && draft.Text.Length > 0,
            "approving a saved command never clears an unrelated input draft");
        Assert(!draft.TryApprove(new BroadcastCommandSubmission(submitted.Command, TemplateId: 42)) && draft.Text.Length > 0,
            "approving a saved template with matching command text cannot clear the independently typed draft");
        draft.Update("new draft");
        Assert(!draft.TryApprove(submitted) && draft.Text == "new draft",
            "approving an old command cannot discard a newer draft");
        draft.Update("  printf one\r\nprintf two\r  ");
        Assert(!draft.TryApprove(submitted), "returning to old text does not approve a different revision");
        Assert(draft.TryApprove(draft.Submit()) && draft.Text.Length == 0,
            "the approved current draft is cleared once");
    }

    private static void Assert(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    private sealed class Slot(object session)
    {
        public object Session { get; } = session;
        public bool IsSelected { get; set; }
        public bool IsEligible { get; set; } = true;
        public string Output { get; set; } = "";
    }
}
