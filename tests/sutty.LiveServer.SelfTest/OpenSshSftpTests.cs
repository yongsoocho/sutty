using sutty.Core.Models;
using sutty.Core.Security;
using sutty.Core.Sessions;
using sutty.Core.Sftp;

/// <summary>SFTP changes against a real OpenSSH server, checked on the server's own files.</summary>
internal static class OpenSshSftpTests
{
    public static async Task RunAsync(string root, string username, int port, string pin)
    {
        // The fixture runs on Linux only, and the checks below read links and Unix modes.
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var folder = Path.Combine(root, "sftp");
        Directory.CreateDirectory(folder);
        var session = new SshNetSession(new SshConnectionInfo
        {
            Host = "127.0.0.1", Port = port, Username = username, Mode = SessionMode.SftpOnly,
            AuthMethod = SshAuthMethod.PublicKey, PrivateKeyPath = Path.Combine(root, "ubuntu"),
            RequiredHostKey = pin,
            HostKeyPromptAsync = (key, _) => Task.FromResult(key.PresentedKey.Sha256Fingerprint == pin
                ? HostKeyDecision.TrustOnce : HostKeyDecision.Cancel),
        }, new KnownHostsStore(Path.Combine(root, "known-hosts.json")),
            new SftpTransferCheckpointStore(Path.Combine(root, "checkpoints.json")));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await session.ConnectAsync(timeout.Token);
            Check(session.SftpState == SftpConnectionState.Ready, $"SFTP connection failed: {session.LastError}");
            foreach (var (problem, check) in new (string, Func<ISftpService, string, CancellationToken, Task>)[]
                     {
                         ("deleting and renaming links", CheckLinksAsync),
                         ("file and folder deletion stay apart", CheckDeleteContractsAsync),
                         ("permissions", CheckPermissionsAsync),
                         ("names that differ only in case", CheckNamesDifferingInCaseAsync),
                         ("keep both, restarted", CheckKeepBothTwiceAsync),
                         ("keep both, same size and time but other content", CheckKeepBothOtherContentAsync),
                         ("files that grow", CheckGrowingFileAsync),
                         ("search past a private folder", CheckSearchAsync),
                     })
            {
                await check(session.Sftp, folder, timeout.Token);
                Console.WriteLine($"OpenSSH SFTP passed: {problem}.");
            }
        }
        finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    // A link is deleted or renamed itself. What it points to never changes.
    private static async Task CheckLinksAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var shared = Directory.CreateDirectory(Path.Combine(folder, "shared")).FullName;
        var config = Path.Combine(shared, "config.yml");
        await File.WriteAllTextAsync(config, "keep", ct);
        bool SharedIsKept() => File.ReadAllText(config) == "keep" && Directory.GetFileSystemEntries(shared).Length == 1;
        string Link(string name, string target) => File.CreateSymbolicLink(Path.Combine(folder, name), target).FullName;
        bool Gone(string path) => new FileInfo(path) is { Exists: false, LinkTarget: null };

        var file = Link("file-link", config);
        await sftp.DeleteFileAsync(file, ct);
        Check(Gone(file) && SharedIsKept(), "deleting a file link removes the link only");

        foreach (var (name, target) in new[] { ("folder-link", shared), ("dangling-link", Path.Combine(folder, "missing")) })
        {
            var link = Link(name, target);
            var preview = await sftp.PreviewDeleteAsync(link, ct);
            Check(preview is { FileCount: 1, DirectoryCount: 0 }, $"{name} is previewed as one entry");
            await sftp.DeletePathRecursiveAsync(link, ct);
            Check(Gone(link) && SharedIsKept(), $"deleting {name} removes the link only");
        }

        var release = Directory.CreateDirectory(Path.Combine(folder, "release", "nested")).Parent!.FullName;
        await File.WriteAllTextAsync(Path.Combine(release, "nested", "app.txt"), "app", ct);
        Link("release/config.yml", config);
        Link("release/nested/shared", shared);
        await sftp.DeletePathRecursiveAsync(release, ct);
        Check(!Directory.Exists(release) && SharedIsKept(), "deleting a folder keeps what its links point to");

        var before = Link("before", config);
        var after = Path.Combine(folder, "after");
        await sftp.MoveAsync(before, after, ct);
        Check(Gone(before) && new FileInfo(after).LinkTarget == config && SharedIsKept(), "renaming a link moves the link only");

        // A link in the way, also one whose target is gone, is never replaced.
        foreach (var (name, target) in new[] { ("taken", config), ("taken-dangling", Path.Combine(folder, "missing")) })
        {
            var taken = Link(name, target);
            foreach (var source in new[] { after, Directory.CreateDirectory(Path.Combine(folder, "moving")).FullName })
                await RefusedAsync(() => sftp.MoveAsync(source, taken, ct), $"moving onto the link {name}");
            Check(new FileInfo(taken).LinkTarget == target && new FileInfo(after).LinkTarget == config && SharedIsKept(),
                $"the link {name} stays");
        }

        var plain = Path.Combine(folder, "plain.txt");
        await File.WriteAllTextAsync(plain, "plain", ct);
        await sftp.MoveAsync(plain, plain + ".moved", ct);
        Check(!File.Exists(plain) && File.ReadAllText(plain + ".moved") == "plain", "a plain file is still renamed");
        await sftp.DeleteFileAsync(plain + ".moved", ct);
        Check(!File.Exists(plain + ".moved"), "a plain file is still deleted");
    }

    private static async Task CheckDeleteContractsAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var empty = Directory.CreateDirectory(Path.Combine(folder, "empty")).FullName;
        var file = Path.Combine(folder, "file.txt");
        await File.WriteAllTextAsync(file, "file", ct);
        var link = File.CreateSymbolicLink(Path.Combine(folder, "empty-link"), empty).FullName;
        await RefusedAsync(() => sftp.DeleteFileAsync(empty, ct), "deleting a folder as a file");
        await RefusedAsync(() => sftp.DeleteDirectoryAsync(file, ct), "deleting a file as a folder");
        await RefusedAsync(() => sftp.DeleteDirectoryAsync(link, ct), "deleting a folder link as a folder");
        Check(Directory.Exists(empty) && File.Exists(file) && new FileInfo(link).LinkTarget == empty, "refused deletions change nothing");
        await sftp.DeleteFileAsync(link, ct);
        await sftp.DeleteDirectoryAsync(empty, ct);
        Check(!Directory.Exists(empty) && new FileInfo(link).LinkTarget is null, "each deletion still works on its own kind");
    }

    private static async Task RefusedAsync(Func<Task> action, string what)
    {
        try { await action(); }
        catch (IOException) { return; }
        throw new InvalidOperationException("OpenSSH SFTP test failed: not refused: " + what);
    }

    private static async Task CheckPermissionsAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows()) return;
        var tree = Directory.CreateDirectory(Path.Combine(folder, "modes")).FullName;
        var file = Path.Combine(tree, "key");
        await File.WriteAllTextAsync(file, "key", ct);
        foreach (var mode in new[] { "0644", "0400", "0600", "0755", "0777", "4755" })
        {
            var value = Convert.ToInt32(mode, 8);
            await sftp.ChangePermissionsAsync(file, value, ct: ct);
            Check((int)File.GetUnixFileMode(file) == value,
                $"mode {mode} is applied as typed, found {Convert.ToString((int)File.GetUnixFileMode(file), 8)}");
        }
        await sftp.ChangePermissionsAsync(tree, Convert.ToInt32("0700", 8), recursive: true, ct);
        Check((int)File.GetUnixFileMode(tree) == Convert.ToInt32("0700", 8) &&
              (int)File.GetUnixFileMode(file) == Convert.ToInt32("0700", 8), "a recursive change reaches the files");
    }

    // Windows has one file for Makefile and makefile. The second must not replace the first.
    private static async Task CheckNamesDifferingInCaseAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var source = Directory.CreateDirectory(Path.Combine(folder, "case-source")).FullName;
        await File.WriteAllTextAsync(Path.Combine(source, "Makefile"), "upper", ct);
        await File.WriteAllTextAsync(Path.Combine(source, "makefile"), "lower", ct);
        var target = Path.Combine(folder, "case-target");
        // The second run is what a resumed job does. It must find both files again.
        for (var run = 0; run < 2; run++)
        {
            var result = await sftp.DownloadPathAsync(source, target,
                SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite }, ct: ct);
            Check(result.FilesTransferred == 2 && Contents(target) is ["Makefile=upper", "makefile (1)=lower"],
                $"both files are kept, found {string.Join(", ", Contents(target))}");
        }

        // "makefile (1)" exists on the server, and another one was on this PC before.
        await File.WriteAllTextAsync(Path.Combine(source, "makefile (1)"), "real one", ct);
        var other = Directory.CreateDirectory(Path.Combine(folder, "case-other")).FullName;
        await File.WriteAllTextAsync(Path.Combine(other, "makefile (2)"), "mine", ct);
        for (var run = 0; run < 2; run++)
        {
            await sftp.DownloadPathAsync(source, other,
                SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite }, ct: ct);
            Check(Contents(other) is ["Makefile=upper", "makefile (1)=real one", "makefile (2) (1)=lower", "makefile (2)=mine"],
                $"no other file gives way to a numbered name, found {string.Join(", ", Contents(other))}");
        }

        // Windows also has one folder for Dir and dir, and one name for a folder and a file.
        var tree = Directory.CreateDirectory(Path.Combine(folder, "case-tree")).FullName;
        foreach (var (name, text) in new[] { ("Dir/a", "1"), ("dir/b", "2"), ("Dir/same", "3"), ("dir/same", "4"), ("DIR", "5") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(tree, name))!);
            await File.WriteAllTextAsync(Path.Combine(tree, name), text, ct);
        }
        var copy = Path.Combine(folder, "case-tree-copy");
        await sftp.DownloadPathAsync(tree, copy,
            SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite }, ct: ct);
        var names = Directory.GetFiles(copy, "*", SearchOption.AllDirectories);
        Check(names.Select(File.ReadAllText).Order().SequenceEqual(["1", "2", "3", "4", "5"]) &&
              names.Concat(Directory.GetDirectories(copy)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length + 1,
            $"files of folders that differ in case all have a name of their own, found {string.Join(", ", names)}");
    }

    // A paused or failed folder job starts again from its first file.
    private static async Task CheckKeepBothTwiceAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var source = Directory.CreateDirectory(Path.Combine(folder, "both-source")).FullName;
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "new", ct);
        await File.WriteAllTextAsync(Path.Combine(source, "b.txt"), "b", ct);
        foreach (var upload in new[] { true, false })
        {
            var target = Directory.CreateDirectory(Path.Combine(folder, upload ? "both-sent" : "both-received")).FullName;
            await File.WriteAllTextAsync(Path.Combine(target, "a.txt"), "old", ct);
            for (var run = 0; run < 2; run++)
            {
                var options = SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Rename };
                if (upload) await sftp.UploadPathAsync(source, target, options, ct: ct);
                else await sftp.DownloadPathAsync(source, target, options, ct: ct);
                Check(Contents(target) is ["a (1).txt=new", "a.txt=old", "b.txt=b"],
                    $"run {run} keeps one copy of each file, found {string.Join(", ", Contents(target))}");
            }
        }

        // Asking for a second copy of one file is not a restarted job.
        var single = Path.Combine(source, "b.txt");
        await sftp.UploadPathAsync(single, Path.Combine(folder, "both-sent", "b.txt"),
            SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Rename }, ct: ct);
        Check(File.Exists(Path.Combine(folder, "both-sent", "b (1).txt")), "one file is still copied under a new name");
    }

    // Size and time to the second can agree by chance. Only the content shows that a file was sent.
    private static async Task CheckKeepBothOtherContentAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var time = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        async Task<string> FolderAsync(string name, string text)
        {
            var path = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            await File.WriteAllTextAsync(Path.Combine(path, "a.txt"), text, ct);
            File.SetLastWriteTimeUtc(Path.Combine(path, "a.txt"), time);
            return path;
        }

        foreach (var verify in new[] { true, false })
        foreach (var upload in new[] { true, false })
        {
            var id = $"{verify}-{upload}";
            var source = await FolderAsync("content-source-" + id, "AAAA");
            var options = SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Rename, VerifyChecksum = verify };
            Task RunAsync(string target) => upload
                ? sftp.UploadPathAsync(source, target, options, ct: ct) : sftp.DownloadPathAsync(source, target, options, ct: ct);

            var target = await FolderAsync("content-target-" + id, "BBBB");
            await RunAsync(target);
            Check(Contents(target) is ["a (1).txt=AAAA", "a.txt=BBBB"], $"another file is never taken for this one ({id})");
            await RunAsync(target);
            Check(verify ? Contents(target).Length == 2 : Contents(target) is ["a (1).txt=AAAA", "a (2).txt=AAAA", "a.txt=BBBB"],
                $"a restart sends again only what it cannot prove, found {string.Join(", ", Contents(target))} ({id})");

            // A new job onto the very same content: one copy with verification, two without.
            var same = await FolderAsync("content-same-" + id, "AAAA");
            await RunAsync(same);
            Check(Contents(same).Length == (verify ? 1 : 2) && Contents(same).All(item => item.EndsWith("=AAAA")),
                $"the same content is kept once only when it was compared ({id})");
        }
    }

    private static async Task CheckGrowingFileAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(3 * 1024 * 1024);
        foreach (var upload in new[] { true, false })
        {
            var log = Path.Combine(folder, $"growing-{upload}.log");
            var copy = log + ".copy";
            await File.WriteAllBytesAsync(log, bytes, ct);
            var attempts = 0;
            var progress = new Growth(item =>
            {
                attempts = Math.Max(attempts, item.Attempt);
                if (item.Phase is not (SftpTransferPhase.Transferring or SftpTransferPhase.Verifying)) return;
                using var stream = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write("one more line\n"u8);
            });
            if (upload) await sftp.UploadPathAsync(log, copy, SftpTransferOptions.Default, progress, ct);
            else await sftp.DownloadPathAsync(log, copy, SftpTransferOptions.Default, progress, ct);
            Check(attempts == 1 && File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes) && new FileInfo(log).Length > bytes.Length,
                $"a growing file is copied once up to its size at the start (upload: {upload}, attempts: {attempts})");
        }
    }

    private static async Task CheckSearchAsync(ISftpService sftp, string folder, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Directory.CreateDirectory(Path.Combine(folder, "search")).FullName;
        var closed = Directory.CreateDirectory(Path.Combine(root, "a-private")).FullName;
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "b")).FullName, "wanted.txt"), "", ct);
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            var matches = await sftp.SearchByNameAsync(root, "wanted", ct: ct);
            Check(matches.Count == 1, "a search goes on past a folder it may not read");
            var refused = false;
            try { await sftp.DownloadPathAsync(root, Path.Combine(folder, "search-copy"), SftpTransferOptions.Default, ct: ct); }
            catch (Exception error) when (error is not OperationCanceledException) { refused = true; }
            Check(refused, "a folder download still reports what it could not read");
        }
        finally { File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    private sealed class Growth(Action<SftpTransferProgress> report) : IProgress<SftpTransferProgress>
    {
        public void Report(SftpTransferProgress value) => report(value);
    }

    private static string[] Contents(string folder) => Directory.GetFiles(folder)
        .Select(path => Path.GetFileName(path) + "=" + File.ReadAllText(path)).Order(StringComparer.Ordinal).ToArray();

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("OpenSSH SFTP test failed: " + message);
    }
}
