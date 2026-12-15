using sutty.Core.Models;
using sutty.Core.Security;
using sutty.Core.Sessions;
using sutty.Core.Terminal;

internal static class LoopbackLaunchTests
{
    public static async Task RunAsync(string root, int port, string pin)
    {
        var cancelled = new InteractiveLaunch();
        cancelled.Cancel();
        cancelled.ObserveSession(SessionState.Connected);
        cancelled.RendererReady();
        cancelled.ObserveTerminal(TerminalState.Open);
        Check(await cancelled.Completion == InteractiveLaunchResult.Cancelled, "late Open replaced cancellation");
        var renderer = new InteractiveLaunch();
        renderer.ObserveSession(SessionState.Connected);
        renderer.ObserveTerminal(TerminalState.Open);
        Check(!renderer.Completion.IsCompleted, "unready renderer reported success");
        renderer.FailTerminal();
        Check(await renderer.Completion == InteractiveLaunchResult.TerminalFailed, "renderer failure ignored");
        var stalled = new InteractiveLaunch();
        stalled.ObserveSession(SessionState.Connected);
        Check(await stalled.WaitAsync(TimeSpan.Zero) == InteractiveLaunchResult.TerminalFailed, "startup timeout ignored");

        SshNetSession CreateSession(string name) => new(new SshConnectionInfo
        {
            Host = "127.0.0.1", Port = port, Username = name, RequiredHostKey = pin,
            PrivateKeyPath = Path.Combine(root, "identity"), AuthMethod = SshAuthMethod.PublicKey,
            HostKeyPromptAsync = (key, _) => Task.FromResult(key.PresentedKey.Sha256Fingerprint == pin
                ? HostKeyDecision.TrustOnce : HostKeyDecision.Cancel),
        }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")));

        foreach (var name in new[] { "denied", "pty-denied", "shell-denied", "logout", "rapid", "slow-sftp" })
        {
            var launch = new InteractiveLaunch();
            var session = CreateSession(name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var ct = timeout.Token;
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += (_, state) =>
            {
                launch.ObserveSession(state);
                if (state == SessionState.Connected) connected.TrySetResult();
            };
            session.TerminalStateChanged += (_, state) =>
            {
                launch.ObserveTerminal(state);
                if (state == TerminalState.Closed) closed.TrySetResult();
            };
            launch.RendererReady();
            try
            {
                var connection = session.ConnectAsync(ct);
                if (name == "denied")
                {
                    await connection;
                    Check(await launch.Completion.WaitAsync(ct) == InteractiveLaunchResult.ConnectionFailed, name);
                }
                else
                {
                    await connected.Task.WaitAsync(ct);
                    Check(!launch.Completion.IsCompleted, "SSH authentication alone reported success");
                    await session.OpenTerminalAsync(new TerminalSize(100, 30), ct);
                    var expected = name.EndsWith("-denied", StringComparison.Ordinal)
                        ? InteractiveLaunchResult.TerminalFailed : InteractiveLaunchResult.Ready;
                    Check(await launch.Completion.WaitAsync(ct) == expected, name);
                    if (expected == InteractiveLaunchResult.Ready) await closed.Task.WaitAsync(ct);
                    Check(File.Exists(Path.Combine(root, name)), "server did not observe " + name);
                    if (name == "slow-sftp") Check(!connection.IsCompleted, "SFTP did not overlap logout");
                    await connection;
                    Check(await launch.Completion == expected, "late SFTP changed " + name);
                }
                Console.WriteLine($"Launch fixture passed: {name}");
            }
            finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
        }

        var manual = CreateSession("manual");
        var command = CreateSession("command");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            await Task.WhenAll(manual.ConnectAsync(limit.Token), command.ConnectAsync(limit.Token));
            await manual.OpenTerminalAsync(new TerminalSize(100, 30), limit.Token);
            Check((await command.ExecuteCommandAsync("success", limit.Token)).Succeeded, "exec failed");
            var failed = await command.ExecuteCommandAsync("failure", limit.Token);
            Check(!failed.Succeeded && failed.ExitCode == 19, "nonzero status lost");
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                await command.ExecuteCommandAsync("timeout", cancel.Token).WaitAsync(limit.Token);
                throw new InvalidOperationException("command timeout reported success");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested && !limit.IsCancellationRequested) { }
            await command.DisconnectAsync().WaitAsync(limit.Token);
            Check(manual.TerminalState == TerminalState.Open, "independent terminal closed");
            Console.WriteLine("Concurrent shell, exec success, nonzero exit and cancellation passed.");
        }
        finally
        {
            await Task.WhenAll(command.DisconnectAsync(), manual.DisconnectAsync()).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
