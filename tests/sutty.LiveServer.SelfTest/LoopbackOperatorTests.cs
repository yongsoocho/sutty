using System.Net;
using System.Net.Sockets;
using System.Text;
using sutty.Core.Models;
using sutty.Core.Routing;
using sutty.Core.Sessions;
using sutty.Core.Sftp;

internal static class LoopbackOperatorTests
{
    internal static async Task RunAsync(bool jump, string scratch)
    {
        var route = jump ? "jump" : "direct";
        await CheckRecoveryAsync(jump, scratch);
        // The ordinary trust callback accepts this fixture, but a different caller pin must veto it.
        var mismatch = LoopbackTransferTests.CreateSession(jump,
            requiredHostKey: LoopbackTransferTests.Setting("GATEWAY_KEY"));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await mismatch.ConnectAsync(deadline.Token);
            Check(mismatch.State == SessionState.Failed && mismatch.SftpState != SftpConnectionState.Ready,
                "A mismatched target pin must reject both transports.");
        }
        finally { await mismatch.DisconnectAsync(); }
        await CheckUnapprovedLoginAsync(jump);
        var session = LoopbackTransferTests.CreateSession(jump, jump ? "otp-user" : "key-user",
            jump ? SshAuthMethod.KeyboardInteractive : SshAuthMethod.PublicKey,
            requiredHostKey: LoopbackTransferTests.Setting("TARGET_KEY"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        string workingCopy;
        try
        {
            await session.ConnectAsync(ct);
            Check(session.State == SessionState.Connected && session.SftpState == SftpConnectionState.Ready,
                "The terminal transport and SFTP must both authenticate.");
            await VerifyLocalForwardAsync(session, ct);
            await CheckIdleSftpAsync(session, route, ct);
            await CheckRetainedOriginalAsync(session.Sftp, scratch, route, ct);
            var path = $"/edit-{route}.txt";
            var edit = new RemoteEditSession($"loopback-{route}", path, scratch);
            var before = await RemoteEditSession.ReadRemoteStampAsync(session.Sftp, path, ct);
            Check(before is not null, "Fixture file must exist.");
            workingCopy = edit.AllocateWorkingCopy();
            await session.Sftp.DownloadPathAsync(path, workingCopy, SftpTransferOptions.Default, ct: ct);
            await edit.AcceptDownloadAsync(before!, await RemoteEditSession.ReadRemoteStampAsync(session.Sftp, path, ct), ct);
            Check(!edit.HasRemoteContentConflict(await edit.ReadRemoteVersionAsync(session.Sftp, ct)), "Baseline must match.");
            await File.WriteAllTextAsync(workingCopy, "local edit", ct);
            var savedTime = new DateTime(2020, 4, 5, 6, 7, 8, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(workingCopy, savedTime.AddMilliseconds(750));
            var snapshot = await edit.CreateUploadAsync(ct);
            await session.Sftp.UploadPathAsync(snapshot.LocalPath, path, SftpTransferOptions.Default, ct: ct);
            var after = await RemoteEditSession.ReadRemoteStampAsync(session.Sftp, path, ct);
            Check(after?.Modified == savedTime, "An editor upload must preserve the actual save time to the second.");
            await edit.AcceptUploadAsync(snapshot, path, after, ct);
            Check(!edit.HasRemoteContentConflict(await edit.ReadRemoteVersionAsync(session.Sftp, ct)), "Saved edit must verify.");
            await File.WriteAllTextAsync(workingCopy, "pending edit", ct);
            var changed = Path.Combine(scratch, $"other-{route}.txt");
            await File.WriteAllTextAsync(changed, "other", ct);
            await session.Sftp.UploadPathAsync(changed, path,
                SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite }, ct: ct);
            Check(await edit.HasChangesAsync(ct) && edit.HasRemoteContentConflict(await edit.ReadRemoteVersionAsync(session.Sftp, ct)),
                "A conflicting remote edit must require review and retain the working copy.");
            await CheckMetadataFailureAsync(session.Sftp, changed, route, ct);
            await CheckFileTimesAsync(session.Sftp, scratch, route, ct);
            await CheckParallelTransfersAsync((SshNetSftpService)session.Sftp, scratch, route, ct);
            await CheckBusyCheckpointsAsync(session.Sftp, scratch, route, timeout);
            await CheckUnicodeTreeAsync(session.Sftp, scratch, route, timeout);
        }
        finally { await session.DisconnectAsync(); }
        Check(await File.ReadAllTextAsync(workingCopy, ct) == "pending edit", "The working copy must survive disconnect.");
        Console.WriteLine($"Operator checks via {route} passed: authentication, SFTP edit conflict/recovery, tunnel collision/restart/stop.");
    }

    // The code was sent and the server waits for something that never comes. Closing the tab must
    // not wait with it.
    private static async Task CheckUnapprovedLoginAsync(bool jump)
    {
        var session = LoopbackTransferTests.CreateSession(jump, "slow-otp", SshAuthMethod.KeyboardInteractive);
        var connecting = session.ConnectAsync();
        // Longer than the scripted answer, which can take 17 seconds.
        await Task.Delay(TimeSpan.FromSeconds(20));
        Check(!connecting.IsCompleted, "A login may wait for the server longer than 15 seconds after the code.");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var cancelled = false;
        try { await connecting; }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && wait.Elapsed < TimeSpan.FromSeconds(5) && session.State == SessionState.Disconnected,
            $"Closing must end a login that waits for approval at once ({wait.Elapsed}, {session.State}).");
    }

    // Another process keeps the checkpoint document busy from the moment a transfer puts its
    // file in place or finds a wrong checksum. The transfer must still report what happened to
    // the file, without sending it again, and the checkpoints of other transfers must stay.
    private static async Task CheckBusyCheckpointsAsync(
        ISftpService sftp, string scratch, string route, CancellationTokenSource timeout)
    {
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var document = Path.Combine(LoopbackTransferTests.Setting("STATE_ROOT"), "checkpoints.json");
        var store = new SftpTransferCheckpointStore(document);
        var other = "other-transfer-" + route;
        store.Save(new SftpTransferCheckpoint
        {
            Id = other, SourcePath = "from", DestinationPath = "to", TotalBytes = 2, TransferredBytes = 1,
        });
        var local = Path.Combine(scratch, $"busy-{route}.bin");
        var copy = Path.Combine(scratch, $"busy-copy-{route}.bin");
        var remote = $"/busy-{route}.bin";
        await File.WriteAllBytesAsync(local, System.Security.Cryptography.RandomNumberGenerator.GetBytes(64 * 1024), ct);

        async Task<T> WithBusyDocumentAsync<T>(SftpTransferPhase from, Func<IProgress<SftpTransferProgress>, Task<T>> transfer)
        {
            FileStream? busy = null;
            try
            {
                return await transfer(new InlineProgress<SftpTransferProgress>(item =>
                {
                    if (item.Phase == from)
                        busy ??= new FileStream(document + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }));
            }
            finally
            {
                Check(busy is not null, $"The transfer never reached {from}.");
                busy?.Dispose();
            }
        }

        var upload = await WithBusyDocumentAsync(SftpTransferPhase.Promoting, progress =>
            sftp.UploadPathAsync(local, remote, SftpTransferOptions.Default, progress, ct));
        var download = await WithBusyDocumentAsync(SftpTransferPhase.Promoting, progress =>
            sftp.DownloadPathAsync(remote, copy, SftpTransferOptions.Default, progress, ct));
        var sent = await File.ReadAllBytesAsync(local, ct);
        var returned = await File.ReadAllBytesAsync(copy, ct);
        Check(upload is { FilesTransferred: 1, BytesTransferred: 64 * 1024 } &&
              download is { FilesTransferred: 1, BytesTransferred: 64 * 1024 } && sent.AsSpan().SequenceEqual(returned),
            "A file that is in place must be reported as transferred once while the checkpoints are busy.");

        var mismatch = false;
        try
        {
            await WithBusyDocumentAsync(SftpTransferPhase.Verifying, progress => sftp.UploadPathAsync(
                local, $"/checksum-{route}.txt", SftpTransferOptions.Default with { Resume = false, RetryEnabled = false },
                progress, ct));
        }
        catch (SftpChecksumMismatchException) { mismatch = true; }
        Check(mismatch, "Busy checkpoints must not replace the checksum error of a transfer.");

        Check(store.Load(other) is not null, "Busy checkpoints must keep the record of another transfer.");
        store.Delete(other);
        Console.WriteLine($"Verified results of transfers with busy checkpoints via {route}.");
    }

    private static async Task CheckUnicodeTreeAsync(
        ISftpService sftp, string scratch, string route, CancellationTokenSource timeout)
    {
        // Bound each direction independently. On hosted Windows, the 1,000-file
        // upload can consume most of a shared deadline before download even starts.
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var ct = timeout.Token;
        var source = Path.Combine(scratch, "tree-" + route);
        var returned = Path.Combine(scratch, "copy-" + route);
        var remote = "/자료-" + route;
        var nested = string.Join(Path.DirectorySeparatorChar,
            Enumerable.Repeat(OperatingSystem.IsWindows() ? "한글測試" : "한글-測試-abcdef", 22));
        Directory.CreateDirectory(Path.Combine(source, nested));
        // One recursive job, independent of the number of queue slots.
        var count = route == "direct" ? 1000 : 8;
        for (int i = 0; i < count; i++)
        {
            var name = Path.Combine(i == 0 ? nested : "", $"파일-{i:D4}-🧪-e\u0301.txt");
            await File.WriteAllTextAsync(Path.Combine(source, name), $"검증-{i}", ct);
        }
        var upload = await sftp.UploadPathAsync(source, remote, SftpTransferOptions.Default, ct: ct);
        ct.ThrowIfCancellationRequested();
        Console.WriteLine($"Uploaded {upload.FilesTransferred} files via {route}. Starting download.");
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var download = await sftp.DownloadPathAsync(remote, returned, SftpTransferOptions.Default, ct: ct);
        Check(upload.FilesTransferred == count && download.FilesTransferred == count,
            "Recursive transfer changed the file count.");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(returned, Path.GetRelativePath(source, file));
            Check(await File.ReadAllTextAsync(file, ct) == await File.ReadAllTextAsync(copy, ct),
                "Unicode names and file contents must survive a recursive round trip.");
        }
        Console.WriteLine($"Verified {count} files including a deep Unicode path via {route}.");
    }

    private static async Task CheckParallelTransfersAsync(SshNetSftpService sftp, string scratch, string route, CancellationToken ct)
    {
        var admission = new SftpQueueAdmission(scratch);
        var data = System.Security.Cryptography.RandomNumberGenerator.GetBytes(256 * 1024);
        var source = Path.Combine(scratch, "parallel-source.bin");
        await File.WriteAllBytesAsync(source, data, ct);
        foreach (var limit in new[] { 1, 2, 3, 4 })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(0, 4).Select(async index =>
            {
                var name = $"parallel-{route}-{limit}-{index}";
                var remote = "/" + name;
                var local = Path.Combine(scratch, name);
                var job = new SftpQueuedJob { SourcePath = source, DestinationPath = remote };
                using var lease = await admission.EnterAsync(job, limit, ct);
                async Task<SftpTransferResult> RoundTrip(ISftpService worker, CancellationToken token)
                {
                    await worker.UploadPathAsync(source, remote, SftpTransferOptions.Default, ct: token);
                    return await worker.DownloadPathAsync(remote, local, SftpTransferOptions.Default, ct: token);
                }
                if (limit == 1 || index == 0) await RoundTrip(sftp, ct);
                else await sftp.RunIndependentTransferAsync(RoundTrip, ct);
                var saved = await File.ReadAllBytesAsync(local, ct);
                Check(data.SequenceEqual(saved), "Parallel round trip changed file contents.");
            }));
            Console.WriteLine($"Verified four 256 KiB round trips via {route}, workers={limit}, elapsed_ms={watch.ElapsedMilliseconds}.");
        }
    }

    private static async Task CheckFileTimesAsync(ISftpService sftp, string scratch, string route, CancellationToken ct)
    {
        var local = Path.Combine(scratch, $"new-{route}.txt");
        var name = Path.GetFileName(local);
        var remote = "/" + name;
        var modified = new DateTime(2018, 6, 15, 12, 30, 0, DateTimeKind.Utc);
        await File.WriteAllTextAsync(local, "new file", ct);
        File.SetLastWriteTimeUtc(local, modified.AddMilliseconds(250));
        await sftp.UploadFileAsync(local, "/", ct: ct);
        Check((await RemoteEditSession.ReadRemoteStampAsync(sftp, remote, ct))?.Modified == modified,
            "A new single-file upload must preserve modification time.");
        var copy = local + ".copy";
        await sftp.DownloadFileAsync(remote, copy, ct: ct);
        Check(File.GetLastWriteTimeUtc(copy) == modified, "A new single-file download must preserve modification time.");

        // Same bytes with a stale timestamp must not take the checksum fast path.
        var updated = modified.AddDays(1);
        File.SetLastWriteTimeUtc(local, updated.AddMilliseconds(900));
        var result = await sftp.UploadPathAsync(local, remote, SftpTransferOptions.Default, ct: ct);
        var stamp = await RemoteEditSession.ReadRemoteStampAsync(sftp, remote, ct);
        Check(result.FilesTransferred == 1 && stamp?.Modified == updated, "An overwrite must synchronize identical content's timestamp.");
        await sftp.DownloadPathAsync(remote, copy, SftpTransferOptions.Default, ct: ct);
        Check(File.GetLastWriteTimeUtc(copy) == updated, "A verified download must correct a stale timestamp.");
        var info = new FileInfo(local);
        var localEntry = new DirectoryEntryMetadata(name, DirectoryEntryKind.File, info.Length, info.LastWriteTimeUtc);
        var remoteEntry = new DirectoryEntryMetadata(name, DirectoryEntryKind.File, stamp!.Size, stamp.Modified);
        Check(DirectoryComparison.Compare([localEntry], [remoteEntry]).Single().Match == DirectoryMatch.SameMetadata,
            "The transferred file must compare equal at server precision.");
    }

    // The connection of SFTP can end alone. Whatever the user asks for next has to work.
    private static async Task CheckIdleSftpAsync(SshNetSession session, string route, CancellationToken ct)
    {
        var path = $"/edit-{route}.txt";
        Func<Task>[] requests =
        [
            async () => Check(await session.Sftp.GetPermissionsAsync(path, ct) == Convert.ToInt32("0750", 8) || OperatingSystem.IsWindows(),
                "The current permissions must be reported."),
            async () => Check((await session.Sftp.ListDirectoryAsync("/", ct)).Count > 0, "A listing must work after an idle drop."),
        ];
        foreach (var request in requests)
        {
            await session.ExecuteCommandAsync("sutty-test-drop-sftp", ct);
            while (!session.IsSftpConnectionLost) await Task.Delay(50, ct);
            Check(session.State == SessionState.Connected && session.TerminalState != sutty.Core.Terminal.TerminalState.Failed,
                "Losing SFTP must leave the SSH session alone.");
            await request();
        }
        await session.Sftp.GetPermissionsAsync(path, ct);
        Check(session.SftpState == SftpConnectionState.Ready && !session.IsSftpConnectionLost, "A request must restore the SFTP connection.");
    }

    private static async Task CheckRetainedOriginalAsync(ISftpService sftp, string scratch, string route, CancellationToken ct)
    {
        var name = $"retain-{route}.txt";
        var onServer = Path.Combine(scratch, "target-files", name);
        await File.WriteAllTextAsync(onServer, "original", ct);
        var local = Path.Combine(scratch, "replacement-" + route);
        await File.WriteAllTextAsync(local, "replacement", ct);
        try
        {
            await sftp.UploadPathAsync(local, "/" + name,
                SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite }, ct: ct);
        }
        catch (SftpOriginalRetainedException error)
        {
            var kept = Path.Combine(scratch, "target-files", error.BackupPath.TrimStart('/'));
            Check(!File.Exists(onServer) && await File.ReadAllTextAsync(kept, ct) == "original" && error.Message.Contains(error.BackupPath),
                "An interrupted overwrite must name the place of the original.");
            return;
        }
        throw new InvalidOperationException("An interrupted overwrite must not look like another failure.");
    }

    private static async Task CheckRecoveryAsync(bool jump, string scratch)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var known = new sutty.Core.Security.KnownHostsStore(Path.Combine(scratch, $"recovery-{jump}.json"));
        foreach (var persist in new[] { false, true })
        {
            var first = LoopbackTransferTests.CreateSession(jump, store: known, persistTrust: persist);
            try
            {
                await first.ConnectAsync(ct);
                var draft = ReconnectPolicy.CreateCredentialFreeDraft(first.Info);
                Check(draft.Password.Length == 0 && draft.Route.Password.Length == 0 &&
                      draft.HostKeyPromptAsync == null, "Disconnect must not retain login or trust callbacks in a new draft.");
                // Simulate fresh manual credential entry, with no further trust prompt.
                draft.Password = LoopbackTransferTests.Setting("TARGET_PASSWORD");
                if (jump) draft.Route.Password = LoopbackTransferTests.Setting("GATEWAY_PASSWORD");
                draft.PortForwardings.Add(new SshPortForwardingRule
                {
                    Type = SshPortForwardingType.Local, BindPort = 23456,
                    DestinationHost = "127.0.0.1", DestinationPort = 23457,
                });
                try
                {
                    // The shell of a tab, which has to outlive its lost connection either way.
                    var tab = new sutty.Core.Terminal.ShellTabLifetimePolicy();
                    tab.ObserveSession(first.State);
                    first.StateChanged += (_, state) => tab.ObserveSession(state);
                    first.TerminalStateChanged += (_, state) => tab.ObserveTerminal(state);
                    await first.OpenTerminalAsync(new sutty.Core.Terminal.TerminalSize(80, 24), ct);
                    Check(first.TerminalState == sutty.Core.Terminal.TerminalState.Open, "The fixture shell must open.");
                    // The fixture closes only this client's loopback SSH transport, once without a
                    // word and once with a disconnect message, which SSH.NET does not report.
                    try { await first.ExecuteCommandAsync(persist ? "sutty-test-goodbye" : "sutty-test-disconnect", ct); }
                    catch (Exception) when (!ct.IsCancellationRequested) { }
                    while (first.State != SessionState.Failed) await Task.Delay(25, ct);
                    Check(tab.HasEnded && !tab.TryRequestClose(true), "A lost connection must not close its tab.");
                    var fresh = new SshNetSession(draft, known);
                    try
                    {
                        await fresh.ConnectAsync(ct);
                        Check(fresh.Id != first.Id && fresh.State == (persist ? SessionState.Connected : SessionState.Failed),
                            "A recovery attempt must require persistent trust and a new transport.");
                        if (persist)
                            Check(fresh.TerminalState == sutty.Core.Terminal.TerminalState.Closed &&
                                fresh.SftpState == SftpConnectionState.Ready &&
                                fresh.Tunnels.Single().State == TunnelState.Stopped,
                                "A manual reconnect must not replay terminal input or start a tunnel.");
                    }
                    finally { await fresh.DisconnectAsync(); }
                }
                finally { draft.ClearTransientSecrets(); }
            }
            finally { await first.DisconnectAsync(); }
        }
    }

    private static async Task CheckMetadataFailureAsync(ISftpService sftp, string local, string route, CancellationToken ct)
    {
        File.SetLastWriteTimeUtc(local, new DateTime(2019, 5, 4, 3, 2, 1, DateTimeKind.Utc));
        foreach (var failure in new[] { "deny", "ignore", "capacity", "checksum" })
        {
            var destination = $"/{failure}-{route}.txt";
            try
            {
                await sftp.UploadPathAsync(local, destination, SftpTransferOptions.Default with { Resume = false, RetryEnabled = false }, ct: ct);
            }
            catch (SftpChecksumMismatchException) when (failure == "checksum") { continue; }
            catch (Exception error) when (failure == "capacity" && error.Message.Contains("fixture storage full", StringComparison.Ordinal)) { continue; }
            catch (InvalidOperationException error) when (error.Message.Contains("modification time", StringComparison.Ordinal))
            {
                continue;
            }
            throw new InvalidOperationException("The transfer must explain rejected or unapplied attributes.");
        }
    }

    private static async Task VerifyLocalForwardAsync(SshNetSession session, CancellationToken ct)
    {
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Server.ExclusiveAddressUse = true;
        occupied.Start();
        var port = ((IPEndPoint)occupied.LocalEndpoint).Port;
        var id = await session.AddTunnelAsync(new SshPortForwardingRule
        {
            Type = SshPortForwardingType.Local, BindPort = port, DestinationHost = "127.0.0.1",
            DestinationPort = int.Parse(LoopbackTransferTests.Setting("ECHO_PORT")),
        }, ct);
        try { await session.StartTunnelAsync(id, ct: ct); }
        catch (SocketException) { }
        Check(session.Tunnels.Single(t => t.Id == id).State == TunnelState.Failed && session.State == SessionState.Connected,
            "An occupied port must fail independently of its session.");
        occupied.Stop();
        await session.StartTunnelAsync(id, ct: ct);
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, port, ct);
            var stream = client.GetStream();
            var bytes = Encoding.ASCII.GetBytes("ping");
            await stream.WriteAsync(bytes, ct);
            var reply = new byte[bytes.Length];
            await stream.ReadExactlyAsync(reply, ct);
            Check(reply.SequenceEqual(bytes), "Tunnel must carry the actual echo reply.");
        }
        await session.StopTunnelAsync(id, ct);
        Check(session.Tunnels.Single(t => t.Id == id).State == TunnelState.Stopped, "Tunnel must stop.");
        using var reclaimed = new TcpListener(IPAddress.Loopback, port);
        reclaimed.Start();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
