using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using sutty.Core.Routing;
using sutty.Core.Terminal;
using SshNet.Agent;

/// <summary>Programs the user starts or answers during a connection: an SSH agent and a ProxyCommand.</summary>
internal static class ConnectionHelperTests
{
    public static async Task RunAsync()
    {
        VerifyCommandEncodingLeavesTheRestAlone();
        await VerifySlowAgentApprovalAsync();
        await VerifyAgentCancellationAsync();
        if (OperatingSystem.IsWindows()) await VerifyQuotedProxyCommandAsync();
        Console.WriteLine("SSH agent approval and ProxyCommand self-tests passed.");
    }

    // One connection has one encoding. Only a command that was prepared is written in another one,
    // never a name or a password, whatever they say.
    private static void VerifyCommandEncodingLeavesTheRestAlone()
    {
        var encoding = new CommandTextEncoding();
        const string command = "echo 한글";
        Check(new TerminalTextEncoding(TerminalTextEncoding.EucKr).TryEncode(command, out var bytes), "EUC-KR can write the command");
        var prepared = encoding.Prepare(command, bytes);
        Check(encoding.GetBytes(prepared).AsSpan().SequenceEqual(bytes), "a prepared command is sent as the session reads it");
        foreach (var text in new[] { command, new string(prepared.AsSpan()), "\uFFFFEUC-KR\uFFFF한글", "\uFFFF", "", "비밀번호" })
            Check(encoding.GetBytes(text).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(text)), "any other text of the connection stays UTF-8");
        Check(encoding.Prepare("", []) == "" && encoding.GetBytes("").Length == 0, "an empty command stays empty");

        // SSH.NET reads names and passwords through the same connection. It gets them as they are.
        const string user = "\uFFFFEUC-KR\uFFFFuser";
        var info = new ConnectionInfo("127.0.0.1", user, new NoneAuthenticationMethod(user)) { Encoding = encoding };
        Check(info.Encoding.GetBytes(info.Username).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(info.Username)), "a user name stays UTF-8");
    }

    // The user can take a while to approve a key. Only a missing agent is given up on quickly.
    private static async Task VerifySlowAgentApprovalAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sutty-agent-{Guid.NewGuid():N}.sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        var blob = Join(Encoding.ASCII.GetBytes("ssh-ed25519"), new byte[32]);
        var signature = Join(Encoding.ASCII.GetBytes("ssh-ed25519"), new byte[64]);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var agent = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await listener.AcceptAsync(stop.Token);
                using var stream = new NetworkStream(client);
                var header = new byte[4];
                await stream.ReadExactlyAsync(header, stop.Token);
                var request = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header)];
                await stream.ReadExactlyAsync(request, stop.Token);
                if (request[0] == 13) await Task.Delay(TimeSpan.FromMilliseconds(900), stop.Token);
                byte[] reply = request[0] == 11
                    ? [12, 0, 0, 0, 1, .. Join(blob, Encoding.ASCII.GetBytes("test"))] // One identity.
                    : [14, .. Join(signature)];
                try { await stream.WriteAsync(Join(reply), stop.Token); }
                catch (IOException) { } // The client gave up.
            }
        });
        try
        {
            var client = new SshAgent(path, TimeSpan.FromMilliseconds(300));
            var key = ((IPrivateKeySource)client.RequestIdentities().Single()).HostKeyAlgorithms.First();
            Check(key.Sign([1, 2, 3]).Length > 0, "a signature that needs approval is waited for");
            client.SignTimeout = TimeSpan.FromMilliseconds(300);
            var stopped = false;
            try { key.Sign([1, 2, 3]); }
            catch (Exception error) when (error is TimeoutException or IOException) { stopped = true; }
            Check(stopped, "an agent that never answers is still given up on");
        }
        finally
        {
            stop.Cancel();
            try { await agent; } catch (Exception) when (stop.IsCancellationRequested) { }
            File.Delete(path);
        }
    }

    // Closing the tab must not wait for an approval that never comes. Real transports of each system.
    private static async Task VerifyAgentCancellationAsync()
    {
        var name = $"sutty-agent-{Guid.NewGuid():N}";
        var blob = Join(Encoding.ASCII.GetBytes("ssh-ed25519"), new byte[32]);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var signing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task AnswerAsync(Stream stream)
        {
            var header = new byte[4];
            await stream.ReadExactlyAsync(header, stop.Token);
            var request = new byte[System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header)];
            await stream.ReadExactlyAsync(request, stop.Token);
            if (request[0] == 11)
                await stream.WriteAsync(Join([12, 0, 0, 0, 1, .. Join(blob, Encoding.ASCII.GetBytes("test"))]), stop.Token);
            else
            {
                signing.TrySetResult();
                // The user does not answer. The client hangs up.
                try { Check(await stream.ReadAsync(header, stop.Token) == 0, "a cancelled request closes its connection"); }
                catch (IOException) { }
            }
        }

        Task agent;
        string path;
        if (OperatingSystem.IsWindows())
        {
            path = name;
            agent = Task.Run(async () =>
            {
                for (var request = 0; request < 2; request++)
                {
                    await using var pipe = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut,
                        1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
                    await pipe.WaitForConnectionAsync(stop.Token);
                    await AnswerAsync(pipe);
                }
            });
        }
        else
        {
            path = Path.Combine(Path.GetTempPath(), name + ".sock");
            var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen();
            agent = Task.Run(async () =>
            {
                using (listener)
                    for (var request = 0; request < 2; request++)
                    {
                        using var client = await listener.AcceptAsync(stop.Token);
                        using var stream = new NetworkStream(client);
                        await AnswerAsync(stream);
                    }
            });
        }

        using var tab = new CancellationTokenSource();
        var identity = new SshAgent(path, TimeSpan.FromSeconds(3)) { SignCancellation = () => tab.Token }
            .RequestIdentities().Single();
        var sign = Task.Run(() => ((IPrivateKeySource)identity).HostKeyAlgorithms.First().Sign([1, 2, 3]));
        await signing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(!sign.IsCompleted, "the signature waits for the user");
        var wait = Stopwatch.StartNew();
        tab.Cancel();
        var cancelled = false;
        try { await sign.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && wait.Elapsed < TimeSpan.FromSeconds(2), "closing the tab ends the wait at once");
        await agent;
    }

    // %h and %r are always quoted, and a program path with a space needs quotes as well.
    private static async Task VerifyQuotedProxyCommandAsync()
    {
        var folder = Directory.CreateTempSubdirectory("sutty proxy ").FullName;
        var script = Path.Combine(folder, "proxy test.cmd");
        await File.WriteAllTextAsync(script, "@echo host=%~1 raw=%1\r\n@set /p wait=\r\n");
        try
        {
            await using var bridge = new ProxyCommandBridge($"\"{script}\" %h %p", "server.internal", 22, "user");
            using var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await client.ConnectAsync(IPAddress.Loopback, bridge.Port, timeout.Token);
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            var line = await reader.ReadLineAsync(timeout.Token);
            Check(line == "host=server.internal raw=\"server.internal\"",
                $"the ProxyCommand runs as written, got '{line}' ({bridge.LastError})");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static byte[] Join(params byte[][] parts)
    {
        using var stream = new MemoryStream();
        foreach (var part in parts)
        {
            stream.Write([(byte)(part.Length >> 24), (byte)(part.Length >> 16), (byte)(part.Length >> 8), (byte)part.Length]);
            stream.Write(part);
        }
        return stream.ToArray();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Connection helper test failed: " + message);
    }
}
