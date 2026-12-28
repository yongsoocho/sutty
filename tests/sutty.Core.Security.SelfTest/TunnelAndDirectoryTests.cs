using System.Diagnostics;
using sutty.Core.Models;
using sutty.Core.Routing;
using sutty.Core.Terminal;

internal static class TunnelAndDirectoryTests
{
    public static async Task RunAsync()
    {
        CheckDirectoryPreparation();
        await VerifyFollowedDirectoryAsync();
        await CheckOwnershipAndRecoveryAsync();
        await CheckCancellationAndShutdownAsync();
        await CheckCleanupFailureAsync();
        Console.WriteLine("Tunnel lifecycle and explicit directory command checks passed.");
    }

    private static void CheckDirectoryPreparation()
    {
        Check(TerminalDirectoryCommand.Prepare("/") == "cd '/'", "root command");
        Check(TerminalDirectoryCommand.Prepare("/한글 디렉터리/$HOME; `whoami` $(id)") ==
            "cd '/한글 디렉터리/$HOME; `whoami` $(id)'", "metacharacters remain literal");
        Check(TerminalDirectoryCommand.Prepare("/it's a path ") == "cd '/it'\"'\"'s a path '",
            "quotes escaped and significant trailing space retained");
        foreach (var invalid in new[] { "", "relative/path", "~/path", "/x\nreboot", "/x\r", "/x\0", "/x\u001b[0m", "/x\u2028id" })
        {
            try { TerminalDirectoryCommand.Prepare(invalid); throw new Exception("invalid path accepted"); }
            catch (ArgumentException) { }
        }
    }

    private static async Task CheckOwnershipAndRecoveryAsync()
    {
        var listeners = new List<TestListener>();
        var manager = new SessionTunnelManager(_ =>
        {
            var listener = new TestListener();
            listeners.Add(listener);
            return listener;
        });
        var source = Rule();
        var id = manager.Add(source);
        source.BindHost = "0.0.0.0";
        Check(manager.Snapshot().Single().Definition.BindHost == "127.0.0.1", "immutable captured definition");
        Check(!manager.Snapshot().Single().IsListening, "adding has no network side effect");
        await manager.StartAsync(id, false);
        await manager.StartAsync(id, false);
        Check(listeners.Count == 1 && manager.Snapshot().Single().State == TunnelState.Running,
            "repeated start retains exactly one listener");
        var staleFailure = listeners[0].CaptureFailureCallback();
        listeners[0].RaiseFailure();
        Check(manager.Snapshot().Single() is { State: TunnelState.Failed, IsListening: true, ErrorCode: "listener-failed" },
            "channel error reports that listener remains open");
        await manager.StartAsync(id, false);
        Check(listeners[0].Disposed && listeners[0].SubscriberCount == 0 && listeners.Count == 2,
            "retry retires and detaches previous listener first");
        staleFailure();
        Check(manager.Snapshot().Single().State == TunnelState.Running, "stale callback cannot fault new generation");
        await manager.StopAsync(id);
        await manager.StopAsync(id);
        Check(listeners[1].Disposed && manager.Snapshot().Single().State == TunnelState.Stopped,
            "stop is idempotent");

        var externalId = manager.Add(Rule("0.0.0.0"));
        await ExpectAsync<InvalidOperationException>(() => manager.StartAsync(externalId, false));
        Check(listeners.Count == 2, "external bind rejected before opening a listener");
        await manager.StartAsync(externalId, true);
        await manager.StopAllAsync();
        Check(listeners.All(l => l.Disposed && l.SubscriberCount == 0), "shutdown releases every listener callback");

        var failures = new List<TestListener>();
        var failing = new SessionTunnelManager(_ =>
        {
            var listener = new TestListener { FailStart = true };
            failures.Add(listener);
            return listener;
        });
        var failId = failing.Add(Rule());
        await ExpectAsync<IOException>(() => failing.StartAsync(failId, false));
        Check(failures.Single().Disposed && failing.Snapshot().Single() is
            { State: TunnelState.Failed, IsListening: false, ErrorCode: "start-failed" },
            "partial start disposes resource and records actionable failure");
        await failing.StopAllAsync();
        Check(failing.Snapshot().Single().ErrorCode == "start-failed", "disconnect retains last failure for review");

        try { manager.Add(Rule(port: 0)); throw new Exception("invalid port accepted"); }
        catch (ArgumentException) { }
        try { manager.Add(new SshPortForwardingRule { Type = (SshPortForwardingType)17, BindPort = 22 }); throw new Exception("invalid type accepted"); }
        catch (ArgumentException) { }
        var limits = new SessionTunnelManager(_ => throw new Exception("Adding must not create a listener."));
        for (var n = 0; n < 32; n++) limits.Add(Rule(port: n + 1000));
        try { limits.Add(Rule()); throw new Exception("unbounded tunnel count"); }
        catch (InvalidOperationException) { }
    }

    private static async Task CheckCancellationAndShutdownAsync()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var listener = new TestListener
        {
            OnStart = () =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("test release timeout");
            },
        };
        var manager = new SessionTunnelManager(_ => listener);
        var id = manager.Add(Rule());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await ExpectAsync<OperationCanceledException>(() => manager.StartAsync(id, false, canceled.Token));
        Check(!listener.StartCalled && !listener.Disposed, "pre-cancellation does not create a listener");

        using var duringStart = new CancellationTokenSource();
        var pending = manager.StartAsync(id, false, duringStart.Token);
        Check(entered.Wait(TimeSpan.FromSeconds(5)), "start entered");
        var shutdown = manager.StopAllAsync();
        duringStart.Cancel();
        Check(!pending.IsCompleted && !shutdown.IsCompleted, "cancellation and shutdown drain in-flight start");
        release.Set();
        await ExpectAsync<OperationCanceledException>(() => pending);
        await shutdown;
        Check(listener.Disposed && listener.SubscriberCount == 0 &&
            manager.Snapshot().Single() is { State: TunnelState.Stopped, IsListening: false, ErrorCode: null },
            "late-created canceled listener is disposed and cancellation is not failure");
    }

    private static async Task CheckCleanupFailureAsync()
    {
        var good = new TestListener();
        var bad = new TestListener { FailDispose = true };
        var factoryIndex = 0;
        var manager = new SessionTunnelManager(_ => factoryIndex++ == 0 ? good : bad);
        var first = manager.Add(Rule(port: 9001));
        var second = manager.Add(Rule(port: 9002));
        await manager.StartAsync(first, false);
        await manager.StartAsync(second, false);
        await ExpectAsync<IOException>(() => manager.StopAllAsync());
        Check(good.Disposed && manager.Snapshot().Single(t => t.Id == second) is
            { State: TunnelState.Failed, IsListening: true, ErrorCode: "stop-failed" },
            "one cleanup failure does not strand other listeners or claim success");
        bad.FailDispose = false;
        await manager.StopAsync(second);
        Check(bad.Disposed && manager.Snapshot().All(t => !t.IsListening), "failed cleanup remains retryable");
    }

    private static SshPortForwardingRule Rule(string bind = "127.0.0.1", int port = 8080) => new()
    {
        Type = SshPortForwardingType.Local, BindHost = bind, BindPort = port,
        DestinationHost = "127.0.0.1", DestinationPort = 80,
    };

    private static async Task ExpectAsync<T>(Func<Task> operation) where T : Exception
    {
        try { await operation(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("Tunnel/link check failed: " + label);
    }

    // The Commands panel follows cd. The command itself always reaches the shell as it was typed.
    private static async Task VerifyFollowedDirectoryAsync()
    {
        foreach (var command in new[] { "cd", "cd /tmp", " cd ~ ", "cd\t/tmp", "cd /srv && git pull", "cd 'a;b'", "cd /tmp # comment" })
            Check(TerminalDirectoryCommand.ChangesDirectory(command) &&
                  TerminalDirectoryCommand.Follow(command, "~", "M").EndsWith("; " + command, StringComparison.Ordinal),
                $"'{command}' is followed and unchanged");
        foreach (var command in new[] { "cdrecord", "ls", "echo cd", "cd /a\nls", "CD /tmp" })
            Check(!TerminalDirectoryCommand.ChangesDirectory(command), $"'{command}' is an ordinary command");
        var plain = "files\n";
        Check(TerminalDirectoryCommand.ReadFollowed("M", ref plain) is null && plain == "files\n", "output without a folder stays");
        var relative = "x\nMrelative";
        Check(TerminalDirectoryCommand.ReadFollowed("M", ref relative) is null && relative == "x", "only an absolute folder is taken over");

        if (OperatingSystem.IsWindows()) return;
        // What a server's shell makes of it, in every POSIX shell of this machine.
        var root = Directory.CreateTempSubdirectory("sutty-cd-").FullName;
        try
        {
            foreach (var name in new[] { "a;b", "My Dir", "x", "x/sub", "it's" }) Directory.CreateDirectory(Path.Combine(root, name));
            foreach (var shell in new[] { "/bin/sh", "/bin/dash", "/bin/bash", "/bin/zsh", "/bin/ksh" }.Where(File.Exists))
            {
                async Task CaseAsync(string command, string? folder, string output, string from = "x", bool succeeds = true)
                {
                    var start = new ProcessStartInfo(shell) { RedirectStandardOutput = true, RedirectStandardError = true };
                    start.Environment["HOME"] = root;
                    start.ArgumentList.Add("-c");
                    start.ArgumentList.Add(TerminalDirectoryCommand.Follow(command, $"'{root}/{from}'", "__marker__"));
                    using var process = Process.Start(start)!;
                    var text = await process.StandardOutput.ReadToEndAsync();
                    var error = await process.StandardError.ReadToEndAsync();
                    await process.WaitForExitAsync();
                    var found = TerminalDirectoryCommand.ReadFollowed("__marker__", ref text);
                    Check(found == (folder is null ? null : folder.Length == 0 ? root : $"{root}/{folder}") &&
                          text == output && (process.ExitCode == 0) == succeeds,
                        $"{shell}: '{command}' from {from}: folder '{found}', output '{text}', exit {process.ExitCode}, error '{error}'");
                }
                await CaseAsync("cd", "", "");
                await CaseAsync("cd sub", "x/sub", "");
                await CaseAsync("cd ..", "", "");
                await CaseAsync("cd '../a;b'", "a;b", "");
                await CaseAsync("cd \"../My Dir\"", "My Dir", "");
                await CaseAsync("cd ../My\\ Dir", "My Dir", "");
                await CaseAsync("cd \"../it's\"", "it's", "");
                await CaseAsync("cd ~/x/sub", "x/sub", "");
                await CaseAsync("cd $HOME/x/sub", "x/sub", "");
                await CaseAsync("cd sub # comment", "x/sub", "");
                await CaseAsync("cd sub && echo done", "x/sub", "done\n");
                await CaseAsync("cd sub; echo one; cd ..", "x", "one\n");
                await CaseAsync("cd sub && exit 0", "x/sub", "");
                await CaseAsync("cd sub && false", null, "", succeeds: false);
                await CaseAsync("cd missing", null, "", succeeds: false);
                // The current folder is gone. Only a command that names an absolute folder leaves it.
                await CaseAsync("cd ~/x", "x", "", from: "deleted");
                await CaseAsync($"cd {root}/x", "x", "", from: "deleted");
                await CaseAsync("cd", "", "", from: "deleted");
                await CaseAsync("cd sub", null, "", from: "deleted", succeeds: false);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class TestListener : ITunnelListener
    {
        public bool IsStarted { get; private set; }
        public bool Disposed { get; private set; }
        public bool StartCalled { get; private set; }
        public bool FailStart { get; init; }
        public bool FailDispose { get; set; }
        public Action? OnStart { get; init; }
        public event EventHandler? Failed;
        public event EventHandler? Closing;
        public int SubscriberCount => (Failed?.GetInvocationList().Length ?? 0) + (Closing?.GetInvocationList().Length ?? 0);
        public Action CaptureFailureCallback() { var callback = Failed; return () => callback?.Invoke(this, EventArgs.Empty); }
        public void RaiseFailure() => Failed?.Invoke(this, EventArgs.Empty);
        public void Start()
        {
            StartCalled = true;
            OnStart?.Invoke();
            IsStarted = true;
            if (FailStart) throw new IOException("Synthetic start failure.");
        }
        public void Dispose()
        {
            if (FailDispose) throw new IOException("Synthetic cleanup failure.");
            Closing?.Invoke(this, EventArgs.Empty);
            IsStarted = false;
            Disposed = true;
        }
    }
}
