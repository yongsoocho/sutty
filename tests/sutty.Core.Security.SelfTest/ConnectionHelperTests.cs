using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using sutty.Core.Routing;
using SshNet.Agent;

/// <summary>Programs the user starts or answers during a connection: an SSH agent and a ProxyCommand.</summary>
internal static class ConnectionHelperTests
{
    public static async Task RunAsync()
    {
        await VerifySlowAgentApprovalAsync();
        if (OperatingSystem.IsWindows()) await VerifyQuotedProxyCommandAsync();
        Console.WriteLine("SSH agent approval and ProxyCommand self-tests passed.");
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
