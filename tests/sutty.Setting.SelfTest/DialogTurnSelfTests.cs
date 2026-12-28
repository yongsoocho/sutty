using sutty.UI.Services;

/// <summary>Dialogs of connections take turns, and disappear with their tab or window.</summary>
internal static class DialogTurnSelfTests
{
    public static async Task RunAsync()
    {
        // Host A failed and its report is open. Host B, C and a host-key question come up meanwhile.
        var screen = new Screen();
        using var window = new CancellationTokenSource();
        using var tabB = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
        using var tabC = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
        var cIsOpen = true;
        var a = screen.ShowInTurnAsync("A", window.Token);
        var b = screen.ShowInTurnAsync("B", tabB.Token);
        var c = screen.ShowInTurnAsync("C", tabC.Token, () => cIsOpen);
        var key = screen.ShowInTurnAsync("key", window.Token);
        Assert(screen.Shown is ["A"] && !b.IsCompleted && !c.IsCompleted, "a second failure waits for the first report");

        tabB.Cancel();
        Assert(!await b, "closing the waiting tab ends its report at once");
        screen.Answer("A");
        Assert(await a, "the first report was shown");
        await UntilAsync(() => screen.Shown.Count == 2);
        Assert(screen.Shown is ["A", "C"], "the next open tab has its turn, the closed one never");
        screen.Answer("C");
        Assert(await c, "the second report was shown");
        await UntilAsync(() => screen.Shown.Count == 3);
        screen.Answer("key");
        Assert(await key && screen.Shown is ["A", "C", "key"], "the host-key question follows");

        // Asked again right before it would open, also without a cancellation.
        var user = screen.ShowNow("delete?");
        cIsOpen = false;
        var stale = screen.ShowInTurnAsync("stale", window.Token, () => cIsOpen);
        var reconnect = screen.ShowInTurnAsync("reconnect", window.Token);
        Assert(!stale.IsCompleted, "a report also waits for a dialog the user opened");
        screen.Answer("delete?");
        await user;
        Assert(!await stale, "a report nobody needs any more is dropped");
        await UntilAsync(() => screen.Shown[^1] == "reconnect");

        // A dialog the user asks for never waits: it fails at once, as before.
        var refused = false;
        try { await screen.ShowNow("paste?"); }
        catch (InvalidOperationException) { refused = true; }
        Assert(refused, "a dialog the user asks for does not come up later");

        screen.Answer("reconnect");
        Assert(await reconnect, "the reconnect question was answered");

        // The tab goes away while its own dialog is open. The next one has its turn.
        using var tabD = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
        var d = screen.ShowInTurnAsync("D", tabD.Token);
        var next = screen.ShowInTurnAsync("next", window.Token);
        Assert(screen.IsOpen("D"), "the report of tab D is open");
        tabD.Cancel();
        Assert(!await d && !screen.IsOpen("D"), "closing a tab closes its open report");
        await UntilAsync(() => screen.IsOpen("next"));

        // The answer and the closing tab meet: the answer is for a connection that is gone.
        screen.Answer("next");
        Assert(await next, "the next report was answered");
        using var tabE = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
        screen.IgnoresHide = true;
        var e = screen.ShowInTurnAsync("E", tabE.Token);
        tabE.Cancel();
        screen.Answer("E");
        Assert(!await e, "an answer for a closed tab does nothing");
        screen.IgnoresHide = false;

        // A dialog that was answered is not touched by a tab that closes later.
        using var tabF = CancellationTokenSource.CreateLinkedTokenSource(window.Token);
        var f = screen.ShowInTurnAsync("F", tabF.Token);
        screen.Answer("F");
        Assert(await f, "the report of tab F was answered");
        var hidden = screen.HideCount;
        tabF.Cancel();
        Assert(screen.HideCount == hidden, "a finished dialog leaves no cancellation behind");

        // Closing the window ends the open report and everything that waits.
        var open = screen.ShowInTurnAsync("open", window.Token);
        var late = screen.ShowInTurnAsync("late", window.Token);
        window.Cancel();
        Assert(!await open && !await late && !await screen.ShowInTurnAsync("later", window.Token), "a closing window shows nothing more");
        Assert(!screen.Shown.Contains("stale") && !screen.Shown.Contains("late"), "nothing stale was shown");
        Console.WriteLine("Connection dialog turn, cancellation and stale report self-tests passed.");
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var attempt = 0; attempt < 200 && !done(); attempt++) await Task.Delay(10);
        Assert(done(), "the next dialog opens");
    }

    // Like WinUI: a second dialog throws.
    private sealed class Screen
    {
        private readonly DialogTurn _turn = new();
        private readonly Dictionary<string, TaskCompletionSource<bool>> _open = [];
        public List<string> Shown { get; } = [];
        public int HideCount { get; private set; }
        public bool IgnoresHide { get; set; }

        public bool IsOpen(string name) => _open.ContainsKey(name);

        public Task<bool> ShowNow(string name)
        {
            if (_open.Count > 0) throw new InvalidOperationException("Only a single ContentDialog can be open at any time.");
            Shown.Add(name);
            _open[name] = new TaskCompletionSource<bool>();
            return _turn.Track(_open[name].Task);
        }

        public async Task<bool> ShowInTurnAsync(string name, CancellationToken ct, Func<bool>? wanted = null) =>
            (await _turn.ShowAsync(() => ShowNow(name), () => Hide(name), wanted ?? (() => true), ct)).Result;

        // Like ContentDialog.Hide, which ends the dialog without an answer.
        private void Hide(string name)
        {
            HideCount++;
            if (!IgnoresHide && _open.Remove(name, out var dialog)) dialog.SetResult(false);
        }

        public void Answer(string name)
        {
            _open.Remove(name, out var dialog);
            dialog!.SetResult(true);
        }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Dialog turn self-test failed: {name}.");
    }
}
