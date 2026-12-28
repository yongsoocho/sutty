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
            await CheckLinksAsync(session.Sftp, folder, timeout.Token);
            await CheckPermissionsAsync(session.Sftp, folder, timeout.Token);
            await CheckNamesDifferingInCaseAsync(session.Sftp, folder, timeout.Token);
            await CheckKeepBothTwiceAsync(session.Sftp, folder, timeout.Token);
            await CheckGrowingFileAsync(session.Sftp, folder, timeout.Token);
            await CheckSearchAsync(session.Sftp, folder, timeout.Token);
        }
        finally { await session.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        Console.WriteLine("OpenSSH SFTP checks passed: links, permissions, folder transfers.");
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

        var plain = Path.Combine(folder, "plain.txt");
        await File.WriteAllTextAsync(plain, "plain", ct);
        await sftp.MoveAsync(plain, plain + ".moved", ct);
        Check(!File.Exists(plain) && File.ReadAllText(plain + ".moved") == "plain", "a plain file is still renamed");
        await sftp.DeleteFileAsync(plain + ".moved", ct);
        Check(!File.Exists(plain + ".moved"), "a plain file is still deleted");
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
