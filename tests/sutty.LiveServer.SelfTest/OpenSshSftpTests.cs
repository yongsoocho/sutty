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
                         ("files that grow", CheckGrowingFileAsync),
                         ("search past a private folder", CheckSearchAsync),
                     })
            {
                await check(session.Sftp, folder, timeout.Token);
                Console.WriteLine($"OpenSSH SFTP passed: {problem}.");
            }
            var server = Directory.CreateDirectory(Path.Combine(folder, "jobs")).FullName;
            await FolderJobTests.RunAsync(session.Sftp, server, server, Path.Combine(root, "jobs-local"),
                Path.Combine(root, "checkpoints-jobs"), timeout.Token);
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

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("OpenSSH SFTP test failed: " + message);
    }
}
