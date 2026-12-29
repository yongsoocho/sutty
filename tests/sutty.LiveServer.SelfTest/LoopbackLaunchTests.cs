using sutty.Core.Diagnostics;
using sutty.Core.Models;
using sutty.Core.Routing;
using sutty.Core.Security;
using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.Core.Terminal;
using System.Net;
using System.Net.Sockets;

internal static class LoopbackLaunchTests
{
    // A real Linux sshd, restricted to one fixed exec response. The desktop
    // fixture separately checks the interactive PTY and process lifetime.
    public static async Task RunOpenSshAsync(string root, string username, int port, string pin)
    {
        // First: recent sshd versions refuse a client for a while after several failed logins, as below.
        await OpenSshSftpTests.RunAsync(root, username, port, pin);
        await ProbeAsync("테스트 키.pem", pin, null);
        await ProbeAsync("ubuntu", pin, null);
        await TestSilentAgentAsync(root, username, port, pin);
        await ProbeAsync("rsa-v2.ppk", pin, null);
        await ProbeAsync("rsa-v3.ppk", pin, null);
        await ProbeAsync("rejected", pin, ConnectionDiagnosticErrorCodes.AuthenticationFailed);
        await ProbeAsync("ubuntu", "SHA256:" + new string('A', 43), ConnectionDiagnosticErrorCodes.HostKeyRejected);

        async Task ProbeAsync(string identity, string requiredPin, string? expectedError)
        {
            var session = new SshNetSession(new SshConnectionInfo
            {
                Host = "127.0.0.1", Port = port, Username = username, Mode = SessionMode.TerminalOnly,
                AuthMethod = SshAuthMethod.PublicKey, PrivateKeyPath = Path.Combine(root, identity),
                RequiredHostKey = requiredPin,
                HostKeyPromptAsync = (key, _) => Task.FromResult(key.PresentedKey.Sha256Fingerprint == pin
                    ? HostKeyDecision.TrustOnce : HostKeyDecision.Cancel),
            }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await session.ConnectAsync(timeout.Token);
                if (expectedError != null)
                {
                    Check(session.State == SessionState.Failed && session.LastDiagnostic?.ErrorCode == expectedError &&
                          session.NegotiatedInfo == null, $"Expected {expectedError}, got {session.LastDiagnostic?.ErrorCode}");
                    Console.WriteLine($"OpenSSH rejection passed: {expectedError}");
                    return;
                }
                Check(session.State == SessionState.Connected && session.NegotiatedInfo?.HostKeySha256Fingerprint == pin,
                    $"Direct OpenSSH connection failed: {session.LastDiagnostic?.ErrorCode}");
                var reply = await session.ExecuteCommandAsync("sutty-probe", timeout.Token);
                Check(reply.Succeeded && reply.StandardOutput.Trim() == "sutty-ready", "OpenSSH exec response");
                await CheckCommandEncodingAsync(session, timeout.Token);
                Console.WriteLine($"Direct OpenSSH key and exec passed: {identity}");
            }
            finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        }
    }

    // R16: what the server gets and what it answers are both in the encoding of the tab. Commands of
    // one connection run at the same time, each in its own encoding.
    private static async Task CheckCommandEncodingAsync(ISshSession session, CancellationToken ct)
    {
        await Task.WhenAll(new[] { ("EUC-KR", "c7d1b1db"), ("CP949", "c7d1b1db"), ("UTF-8", "ed959ceab880"), (null, "ed959ceab880") }
            .Select(async item =>
            {
                var (encoding, bytes) = item;
                var reply = await session.ExecuteCommandAsync("sutty-echo 한글", ct, encoding);
                Check(reply.Succeeded && reply.StandardOutput == $"73757474792d6563686f20{bytes}\nsutty-echo 한글" &&
                      reply.StandardError == "sutty-echo 한글", $"a command and its output in {encoding ?? "the default encoding"}");
            }));
        // Nothing in a text makes it a command in another encoding.
        const string marked = "sutty-echo \uFFFFEUC-KR\uFFFF한글";
        var plain = await session.ExecuteCommandAsync(marked, ct);
        Check(plain.Succeeded && plain.StandardOutput ==
              $"{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(marked)).ToLowerInvariant()}\n{marked}", "a UTF-8 command is sent as it is");
        var refused = false;
        try { await session.ExecuteCommandAsync("sutty-echo 한글", ct, "ISO-8859-1"); }
        catch (InvalidOperationException) { refused = true; }
        Check(refused, "a command that the encoding cannot write is not sent");
        Console.WriteLine("Command encodings passed.");
    }

    // A real login that waits for an SSH agent whose user never answers. Cancelling the attempt
    // and disconnecting the session both have to end it at once.
    public static async Task TestSilentAgentAsync(string root, string username, int port, string pin)
    {
        var path = Path.Combine(root, "agent.sock");
        var key = Convert.FromBase64String(File.ReadAllText(Path.Combine(root, "ubuntu.pub")).Split(' ')[1]);
        byte[] Frame(byte[] data) => [(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length, .. data];
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        var signing = System.Threading.Channels.Channel.CreateUnbounded<bool>();
        async Task ServeAsync(Socket client)
        {
            using var stream = new NetworkStream(client, ownsSocket: true);
            var header = new byte[4];
            await stream.ReadExactlyAsync(header, stop.Token);
            var request = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header)];
            await stream.ReadExactlyAsync(request, stop.Token);
            if (request[0] == 11)
                await stream.WriteAsync(Frame([12, 0, 0, 0, 1, .. Frame(key), .. Frame("test"u8.ToArray())]), stop.Token);
            else
            {
                await signing.Writer.WriteAsync(true, stop.Token);
                try { _ = await stream.ReadAsync(header, stop.Token); } catch (IOException) { }
            }
        }
        var agent = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested) _ = ServeAsync(await listener.AcceptAsync(stop.Token));
        });
        var previous = Environment.GetEnvironmentVariable("SSH_AUTH_SOCK");
        Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", path);
        try
        {
            foreach (var disconnect in new[] { false, true })
            {
                var session = new SshNetSession(new SshConnectionInfo
                {
                    Host = "127.0.0.1", Port = port, Username = username, Mode = SessionMode.TerminalOnly,
                    AuthMethod = SshAuthMethod.Agent, RequiredHostKey = pin,
                    HostKeyPromptAsync = (presented, _) => Task.FromResult(presented.PresentedKey.Sha256Fingerprint == pin
                        ? HostKeyDecision.TrustOnce : HostKeyDecision.Cancel),
                }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")));
                using var tab = new CancellationTokenSource();
                var connecting = session.ConnectAsync(tab.Token);
                await signing.Reader.ReadAsync(stop.Token);
                Check(!connecting.IsCompleted && session.State == SessionState.Connecting, "the login waits for the agent");
                var wait = System.Diagnostics.Stopwatch.StartNew();
                if (disconnect) await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(10));
                else tab.Cancel();
                var cancelled = false;
                try { await connecting.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (OperationCanceledException) { cancelled = true; }
                await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Check(cancelled && session.State == SessionState.Disconnected && wait.Elapsed < TimeSpan.FromSeconds(3),
                    $"a silent agent does not hold up closing (disconnect: {disconnect}, {wait.Elapsed}, {session.State})");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("SSH_AUTH_SOCK", previous);
            stop.Cancel();
            try { await agent; } catch (Exception) when (stop.IsCancellationRequested) { }
        }
        Console.WriteLine("Closing during a silent SSH agent approval passed.");
    }

    public static async Task RunAsync(string root, int port, string pin)
    {
        var timeouts = TestTimeoutsAsync(root);
        await TestDedicatedSessionsAsync(root, port, pin);
        await TestSavedSessionAuthenticationAsync(root, port, pin);
        await TestKeyWithLeftoverPasswordAsync(root, port, pin);
        await timeouts;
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
            var tab = new ShellTabLifetimePolicy(remote: true);
            var session = CreateSession(name);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var ct = timeout.Token;
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += (_, state) =>
            {
                launch.ObserveSession(state);
                tab.ObserveSession(state);
                if (state == SessionState.Connected) connected.TrySetResult();
            };
            session.TerminalStateChanged += (_, state) =>
            {
                launch.ObserveTerminal(state);
                tab.ObserveTerminal(state);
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
                    if (expected == InteractiveLaunchResult.Ready)
                    {
                        await closed.Task.WaitAsync(ct);
                        Check(tab.HasEnded && !tab.TryRequestClose(true), "an ended shell keeps its tab: " + name);
                    }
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

    // The server would accept this password. Choosing a private key must not offer it.
    private static async Task TestKeyWithLeftoverPasswordAsync(string root, int port, string pin)
    {
        var session = new SshNetSession(new SshConnectionInfo
        {
            Mode = SessionMode.TerminalOnly, Host = "127.0.0.1", Port = port, Username = "key-only",
            AuthMethod = SshAuthMethod.PublicKey, PrivateKeyPath = Path.Combine(root, "identity"),
            Password = File.ReadAllText(Path.Combine(root, "challenge")), RequiredHostKey = pin,
            HostKeyPromptAsync = (_, _) => Task.FromResult(HostKeyDecision.TrustOnce),
        }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await session.ConnectAsync(limit.Token);
            Check(session.State == SessionState.Failed &&
                session.LastDiagnostic?.ErrorCode == ConnectionDiagnosticErrorCodes.AuthenticationFailed,
                "rejected key: " + session.State + "/" + session.LastDiagnostic?.ErrorCode);
            Check(File.Exists(Path.Combine(root, "attempt-key-only")) &&
                !File.Exists(Path.Combine(root, "password-key-only")), "a rejected key fell back to the password");
            Console.WriteLine("Rejected key did not fall back to a leftover password.");
        }
        finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    // Local peers accept the connection and then stall, before or after identifying as SSH.
    private static async Task TestTimeoutsAsync(string root)
    {
        // Each stalled connection holds a pool thread. A 4-core runner starts with four and adds them
        // slowly, so later connections would miss their own deadlines before reaching the peer.
        ThreadPool.GetMinThreads(out var workers, out var completionPorts);
        ThreadPool.SetMinThreads(Math.Max(workers, 32), completionPorts);
        try
        {
            await Task.WhenAll(
                StallAsync("", false, ConnectionDiagnosticErrorCodes.TcpTimedOut),
                StallAsync("SSH-2.0-stalled\r\n", false, ConnectionDiagnosticErrorCodes.SshHandshakeTimedOut),
                StallAsync("", true, ConnectionDiagnosticErrorCodes.ConnectionCancelled),
                StallAsync("", false, ConnectionDiagnosticErrorCodes.RouteTimedOut, ConnectionRouteType.HttpConnect),
                StallAsync("", false, ConnectionDiagnosticErrorCodes.RouteTimedOut, ConnectionRouteType.Socks4),
                StallAsync("", false, ConnectionDiagnosticErrorCodes.RouteTimedOut, ConnectionRouteType.Socks5),
                StallAsync("", true, ConnectionDiagnosticErrorCodes.ConnectionCancelled, ConnectionRouteType.HttpConnect),
                StallAsync("", true, ConnectionDiagnosticErrorCodes.ConnectionCancelled, ConnectionRouteType.Socks4),
                StallAsync("", true, ConnectionDiagnosticErrorCodes.ConnectionCancelled, ConnectionRouteType.Socks5),
                // The proxy opens the tunnel, then the server behind it stays silent.
                StallAsync("HTTP/1.1 200 OK\r\n\r\n", false, ConnectionDiagnosticErrorCodes.SshHandshakeTimedOut,
                    ConnectionRouteType.HttpConnect));
        }
        finally { ThreadPool.SetMinThreads(workers, completionPorts); }
        Console.WriteLine("Connection timeouts and user cancellation are reported separately.");

        async Task StallAsync(string banner, bool cancel, string expected,
            ConnectionRouteType route = ConnectionRouteType.Direct)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var accepting = listener.AcceptTcpClientAsync();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var direct = route == ConnectionRouteType.Direct;
            var session = new SshNetSession(new SshConnectionInfo
            {
                // Behind a proxy the target is only a name in the request, never contacted.
                Mode = SessionMode.TerminalOnly, Host = direct ? "127.0.0.1" : "192.0.2.1",
                Port = direct ? port : 22, Username = "stalled", Password = "synthetic",
                Route = direct ? new() : new() { Id = "stalled", Type = route, Host = "127.0.0.1", Port = port },
            }, new KnownHostsStore(Path.Combine(root, "stalled-hosts.json")));
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(cancel ? 2 : 40));
            var connecting = session.ConnectAsync(limit.Token);
            using var peer = await accepting.WaitAsync(TimeSpan.FromSeconds(10));
            await peer.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(banner));
            try
            {
                await connecting;
                Check(!cancel, "user cancellation was not raised");
            }
            catch (OperationCanceledException) when (cancel && limit.IsCancellationRequested) { }
            Check(session.LastDiagnostic?.ErrorCode == expected,
                $"{route} expected {expected}, got {session.LastDiagnostic?.ErrorCode}");
            await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task TestDedicatedSessionsAsync(string root, int port, string pin)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = limit.Token;
        // The transfers below must not touch the resume records of the person running this test.
        var checkpoints = Path.Combine(root, "state", "checkpoints.json");
        SshNetSession Create(SessionMode mode) => new(new SshConnectionInfo
        {
            Mode = mode, Host = "127.0.0.1", Port = port, RequiredHostKey = pin,
            Username = mode == SessionMode.TerminalOnly ? "terminal" : "files",
            Password = File.ReadAllText(Path.Combine(root, "challenge")),
            HostKeyPromptAsync = (_, _) => Task.FromResult(HostKeyDecision.TrustOnce),
        }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")), new SftpTransferCheckpointStore(checkpoints));
        var terminal = Create(SessionMode.TerminalOnly);
        var files = Create(SessionMode.SftpOnly);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Task.WhenAll(terminal.ConnectAsync(ct), files.ConnectAsync(ct));
            Check(terminal.State == SessionState.Connected && terminal.SftpState == SftpConnectionState.NotConnected &&
                files.SftpState == SftpConnectionState.Ready, "dedicated session readiness");
            await terminal.OpenTerminalAsync(new TerminalSize(100, 30), ct);
            terminal.TerminalStateChanged += (_, state) =>
            {
                if (state == TerminalState.Closed) closed.TrySetResult();
            };
            // Echoed input is not proof that the server sent a response. Allow
            // the reply to span multiple SSH data events before requesting logout.
            var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var output = new System.Text.StringBuilder();
            void OnData(object? sender, TerminalDataReceivedEventArgs args)
            {
                output.Append(System.Text.Encoding.ASCII.GetString(args.Data.Span));
                if (output.ToString().Contains("fixture acknowledged", StringComparison.Ordinal))
                    acknowledged.TrySetResult();
            }
            terminal.TerminalDataReceived += OnData;
            try
            {
                await terminal.SendTerminalInputAsync("probe\n"u8.ToArray(), ct);
                await acknowledged.Task.WaitAsync(ct);
            }
            finally { terminal.TerminalDataReceived -= OnData; }

            // A terminal view that is behind makes the reader wait. Typing must go on meanwhile, and
            // all of the output must arrive afterwards.
            using var room = new ManualResetEventSlim();
            var flooded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var flood = 0;
            void Hold(object? sender, EventArgs args) => room.Wait(ct);
            void Count(object? sender, TerminalDataReceivedEventArgs args)
            {
                flood += args.Data.Span.Count((byte)'x');
                if (flood == 3 * 1024 * 1024) flooded.TrySetResult();
            }
            terminal.TerminalDataArriving += Hold;
            terminal.TerminalDataReceived += Count;
            try
            {
                await terminal.SendTerminalInputAsync("flood\n"u8.ToArray(), ct);
                await Task.Delay(300, ct);
                await Task.Run(() => terminal.SendTerminalInputAsync("more\n"u8.ToArray(), ct), ct)
                    .WaitAsync(TimeSpan.FromSeconds(5), ct);
                Check(!flooded.Task.IsCompleted, "the reader waits for the terminal view");
                room.Set();
                await flooded.Task.WaitAsync(ct);
            }
            finally
            {
                room.Set();
                terminal.TerminalDataArriving -= Hold;
                terminal.TerminalDataReceived -= Count;
            }
            await terminal.SendTerminalInputAsync("exit\n"u8.ToArray(), ct);
            await closed.Task.WaitAsync(ct);
            await terminal.DisconnectAsync();
            const string folder = "/한 글";
            const string remote = folder + "/payload.txt";
            var source = Path.Combine(root, "source.txt");
            var copy = Path.Combine(root, "copy.txt");
            File.WriteAllText(source, "전송 확인");
            var options = new SftpTransferOptions { VerifyChecksum = true, RetryEnabled = false };
            await files.Sftp.UploadPathAsync(source, remote, options, null, ct);
            Check((await files.Sftp.ListDirectoryAsync(folder, ct)).Any(x => x.Name == "payload.txt"), "listing");
            await files.Sftp.DownloadPathAsync(remote, copy, options, null, ct);
            Check(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copy)), "SFTP round trip");
            Check(File.Exists(checkpoints), "resume records were not kept in the test folder");
            Console.WriteLine("Dedicated terminal logout and concurrent SFTP round trip passed.");
        }
        finally { await Task.WhenAll(terminal.DisconnectAsync(), files.DisconnectAsync()); }
    }

    private static async Task TestSavedSessionAuthenticationAsync(string root, int port, string pin)
    {
        var answer = File.ReadAllText(Path.Combine(root, "challenge"));
        foreach (var user in new[] { "no-agent", "no-keys", "rejected-key", "interactive-fallback",
            "agent-ok", "strict-agent", "cancel-prompt", "wrong-pin", "no-agent-option" })
        {
            int queries = 0, prompts = 0;
            var strict = user == "strict-agent";
            var session = new SshNetSession(new SshConnectionInfo
            {
                Host = "127.0.0.1", Port = port, Username = user,
                RequiredHostKey = user == "wrong-pin" ? "SHA256:" + new string('A', 43) : pin,
                HostKeyPromptAsync = (key, _) => Task.FromResult(key.PresentedKey.Sha256Fingerprint == pin
                    ? HostKeyDecision.TrustOnce : HostKeyDecision.Cancel),
                AuthMethod = strict ? SshAuthMethod.Agent : SshAuthMethod.Password,
                TryAgentBeforePassword = !strict && user != "no-agent-option",
                Password = user == "no-agent-option" ? answer : "",
                KeyboardInteractivePromptAsync = (_, _) =>
                {
                    prompts++;
                    return Task.FromResult<IReadOnlyList<string>?>(user == "cancel-prompt" ? null : [answer]);
                },
            }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")))
            {
                RequestAgentKeys = () =>
                {
                    queries++;
                    return user switch
                    {
                        "no-agent" => throw new IOException(),
                        "no-keys" => [],
                        _ => [new Renci.SshNet.PrivateKeyFile(Path.Combine(root, "identity"))],
                    };
                },
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                try
                {
                    await session.ConnectAsync(timeout.Token);
                    Check(user != "cancel-prompt", "dismissal ignored");
                    Check(strict || user == "wrong-pin" ? session.State == SessionState.Failed :
                        session.State == SessionState.Connected && session.SftpState == SftpConnectionState.Ready,
                        user + " connection status: " + session.State + "/" + session.SftpState);
                }
                catch (OperationCanceledException) when (user == "cancel-prompt" && !timeout.IsCancellationRequested) { }
                // Strict mode obtains identities when building each client, including the trust retry.
                Check(strict ? queries > 0 : queries == (user is "no-agent-option" or "wrong-pin" ? 0 : 1),
                    user + " agent queries: " + queries);
                Check(prompts == (user switch
                {
                    "agent-ok" or "strict-agent" or "no-agent-option" or "wrong-pin" => 0,
                    "interactive-fallback" => 2, // independent interactive challenges for SSH and SFTP
                    _ => 1,
                }), user + " prompt count");
                Check(File.Exists(Path.Combine(root, "attempt-" + user)) ==
                    (user is "agent-ok" or "strict-agent" or "rejected-key" or "interactive-fallback" or "cancel-prompt"),
                    user + " public key attempt");
                Console.WriteLine($"Authentication fixture passed: {user}");
            }
            finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
        }
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
