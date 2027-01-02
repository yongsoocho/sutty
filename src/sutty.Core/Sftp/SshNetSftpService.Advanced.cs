using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using sutty.Core.Models;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace sutty.Core.Sftp;

public sealed partial class SshNetSftpService
{
    private const int TransferBufferSize = 128 * 1024;
    private const int MaxTreeEntries = 100_000;
    private const int MaxTreeDepth = 256;
    private const long CheckpointByteInterval = 1024 * 1024;
    private static readonly TimeSpan CheckpointTimeInterval = TimeSpan.FromSeconds(1);

    public Task<IReadOnlyList<RemoteTreeEntry>> EnumerateTreeAsync(
        string path,
        CancellationToken ct = default) => SerializedAsync<IReadOnlyList<RemoteTreeEntry>>(
        () => EnumerateRemoteTreeCore(Client, path, ct),
        ct);

    public Task<IReadOnlyList<RemoteTreeEntry>> SearchByNameAsync(
        string path,
        string query,
        int maximumResults = 500,
        CancellationToken ct = default) => SerializedAsync<IReadOnlyList<RemoteTreeEntry>>(() =>
    {
        var normalized = SftpSearchRules.Normalize(query, maximumResults);
        return EnumerateRemoteTreeCore(Client, path, ct, skipUnreadable: true)
            .Where(entry => entry.Entry.Name.Contains(
                normalized.Query,
                StringComparison.OrdinalIgnoreCase))
            .Take(normalized.MaximumResults)
            .ToList();
    }, ct);

    public Task<SftpDeletePreview> PreviewDeleteAsync(
        string path,
        CancellationToken ct = default) => SerializedAsync(
        () => CreateDeletePreview(Client, path, ct),
        ct);

    public Task DeletePathRecursiveAsync(string path, CancellationToken ct = default)
        => SerializedAsync(() => DeletePathRecursively(Client, path, ct), ct);

    public Task<int> GetPermissionsAsync(string path, CancellationToken ct = default) => SerializedAsync(
        () => Convert.ToInt32(SftpFileMetadata.Mode(Client.GetAttributes(RemotePath.Normalize(path))).ToString(CultureInfo.InvariantCulture), 8),
        ct);

    public Task ChangePermissionsAsync(
        string path,
        int unixMode,
        bool recursive = false,
        CancellationToken ct = default) => SerializedAsync(() =>
    {
        if (unixMode is < 0 or > 0x0FFF)
            throw new ArgumentOutOfRangeException(nameof(unixMode), "Unix permissions must be between 0000 and 7777.");

        var root = RemotePath.Normalize(path);
        if (!Client.Exists(root))
            throw new FileNotFoundException($"Remote path does not exist: {root}", root);

        var entries = recursive && IsDirectoryNotLink(Client, root)
            ? EnumerateRemoteTreeCore(Client, root, ct)
            : [];
        ApplyPermissions(Client, root, unixMode, ct);
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!entry.Entry.IsSymbolicLink)
                ApplyPermissions(Client, entry.Entry.FullPath, unixMode, ct);
        }
    }, ct);

    public async Task<SftpTransferResult> UploadPathAsync(
        string localPath,
        string remotePath,
        SftpTransferOptions? options = null,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        var normalizedOptions = (options ?? SftpTransferOptions.Default).Normalize();
        var destination = RemotePath.Normalize(remotePath);
        var started = Stopwatch.GetTimestamp();

        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureConnectedAsync(ct).ConfigureAwait(false);
            if (File.Exists(localPath))
            {
                var info = new FileInfo(localPath);
                using var fileRecord = OpenJobRecord(normalizedOptions, SftpTransferDirection.Upload, info.FullName, destination);
                var file = await AskOnConflictAsync(normalizedOptions, fileOptions => UploadFileWithRetryAsync(
                    info.FullName,
                    destination,
                    info.Name,
                    fileOptions,
                    progress,
                    previousBytes: 0,
                    totalBytes: info.Length,
                    filesCompleted: 0,
                    totalFiles: 1,
                    KeepBoth.For(fileOptions, fileRecord, info.Name),
                    ct), ct).ConfigureAwait(false);
                fileRecord.Complete();
                ReportCompleted(
                    progress,
                    SftpTransferDirection.Upload,
                    info.Name,
                    info.Length,
                    1,
                    1);
                return new SftpTransferResult(
                    SftpTransferDirection.Upload,
                    info.FullName,
                    destination,
                    file.Skipped ? 0 : 1,
                    file.Bytes,
                    file.ResumedBytes,
                    file.Sha256,
                    Stopwatch.GetElapsedTime(started),
                    file.Skipped ? 1 : 0);
            }

            if (!Directory.Exists(localPath))
                throw new FileNotFoundException($"Local path does not exist: {localPath}", localPath);

            var root = new DirectoryInfo(localPath);
            normalizedOptions = normalizedOptions with { ExpectsPartial = false }; // That is about a single file.
            using var record = OpenJobRecord(normalizedOptions, SftpTransferDirection.Upload, root.FullName, destination);
            if (await ChooseFolderAsync(normalizedOptions, record, SftpTransferDirection.Upload, root.FullName, destination, path => Client.Exists(path), ct)
                    .ConfigureAwait(false) is not { } uploadFolder)
                return SkippedFolder(SftpTransferDirection.Upload, root.FullName, destination, record, started);
            destination = uploadFolder;
            progress?.Report(new SftpTransferProgress(
                SftpTransferDirection.Upload,
                SftpTransferPhase.Enumerating,
                root.Name,
                0,
                0,
                0,
                0,
                1));
            var tree = EnumerateLocalTree(root, ct);
            var totalBytes = tree.Files.Sum(file => file.Info.Length);
            var transferredBytes = 0L;
            var copiedBytes = 0L;
            var resumedBytes = 0L;
            var filesCompleted = 0;
            var filesSkipped = 0;

            await RunWithRetryAsync(
                SftpTransferDirection.Upload,
                root.Name,
                normalizedOptions,
                progress,
                transferredBytes,
                totalBytes,
                filesCompleted,
                tree.Files.Count,
                operation: () => EnsureRemoteDirectory(Client, destination),
                ct).ConfigureAwait(false);

            foreach (var directory in tree.Directories)
            {
                ct.ThrowIfCancellationRequested();
                var remoteDirectory = CombineRelative(destination, directory.RelativePath);
                await RunWithRetryAsync(
                    SftpTransferDirection.Upload,
                    directory.RelativePath,
                    normalizedOptions,
                    progress,
                    transferredBytes,
                    totalBytes,
                    filesCompleted,
                    tree.Files.Count,
                    operation: () => EnsureRemoteDirectory(Client, remoteDirectory),
                    ct).ConfigureAwait(false);
            }

            string? singleChecksum = null;
            foreach (var localFile in tree.Files)
            {
                ct.ThrowIfCancellationRequested();
                var remoteFile = CombineRelative(destination, localFile.RelativePath);
                var result = await AskOnConflictAsync(normalizedOptions, fileOptions => UploadFileWithRetryAsync(
                    localFile.Info.FullName,
                    remoteFile,
                    localFile.RelativePath,
                    fileOptions,
                    progress,
                    transferredBytes,
                    totalBytes,
                    filesCompleted,
                    tree.Files.Count,
                    KeepBoth.For(fileOptions, record, localFile.RelativePath),
                    ct), ct).ConfigureAwait(false);
                transferredBytes += localFile.Info.Length;
                copiedBytes += result.Bytes;
                resumedBytes += result.ResumedBytes;
                filesCompleted++;
                filesSkipped += result.Skipped ? 1 : 0;
                singleChecksum = tree.Files.Count == 1 ? result.Sha256 : null;
            }

            record.Complete();
            ReportCompleted(
                progress,
                SftpTransferDirection.Upload,
                root.Name,
                totalBytes,
                filesCompleted,
                tree.Files.Count);
            return new SftpTransferResult(
                SftpTransferDirection.Upload,
                root.FullName,
                destination,
                filesCompleted - filesSkipped,
                copiedBytes,
                resumedBytes,
                singleChecksum,
                Stopwatch.GetElapsedTime(started),
                filesSkipped,
                tree.Links);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<SftpTransferResult> DownloadPathAsync(
        string remotePath,
        string localPath,
        SftpTransferOptions? options = null,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        var normalizedOptions = (options ?? SftpTransferOptions.Default).Normalize();
        var source = RemotePath.Normalize(remotePath);
        var destination = Path.GetFullPath(localPath);
        var started = Stopwatch.GetTimestamp();

        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureConnectedAsync(ct).ConfigureAwait(false);
            var attributes = await RunWithRetryAsync(
                SftpTransferDirection.Download,
                RemotePath.GetName(source),
                normalizedOptions,
                progress,
                0,
                0,
                0,
                1,
                () => Client.GetAttributes(source),
                ct).ConfigureAwait(false);

            using var record = OpenJobRecord(normalizedOptions, SftpTransferDirection.Download, source, destination);
            if (!attributes.IsDirectory)
            {
                var name = Path.GetFileName(destination);
                var file = await AskOnConflictAsync(normalizedOptions, fileOptions => DownloadFileWithRetryAsync(
                    source,
                    destination,
                    RemotePath.GetName(source),
                    fileOptions,
                    progress,
                    previousBytes: 0,
                    totalBytes: attributes.Size,
                    filesCompleted: 0,
                    totalFiles: 1,
                    KeepBoth.For(fileOptions, record, name, () =>
                        new LocalDownloadNames(Path.GetDirectoryName(destination)!, [name], record)),
                    ct), ct).ConfigureAwait(false);
                record.Complete();
                ReportCompleted(
                    progress,
                    SftpTransferDirection.Download,
                    RemotePath.GetName(source),
                    attributes.Size,
                    1,
                    1);
                return new SftpTransferResult(
                    SftpTransferDirection.Download,
                    source,
                    destination,
                    file.Skipped ? 0 : 1,
                    file.Bytes,
                    file.ResumedBytes,
                    file.Sha256,
                    Stopwatch.GetElapsedTime(started),
                    file.Skipped ? 1 : 0);
            }

            if (await ChooseFolderAsync(normalizedOptions, record, SftpTransferDirection.Download, source, destination,
                    path => Directory.Exists(path) || File.Exists(path), ct).ConfigureAwait(false) is not { } downloadFolder)
                return SkippedFolder(SftpTransferDirection.Download, source, destination, record, started);
            destination = downloadFolder;
            progress?.Report(new SftpTransferProgress(
                SftpTransferDirection.Download,
                SftpTransferPhase.Enumerating,
                RemotePath.GetName(source),
                0,
                0,
                0,
                0,
                1));
            var tree = await Task.Run(
                () => EnumerateRemoteTreeCore(Client, source, ct),
                ct).ConfigureAwait(false);
            normalizedOptions = normalizedOptions with { ExpectsPartial = false }; // That is about a single file.
            var links = tree.Count(item => item.Entry.IsSymbolicLink);
            var files = tree.Where(item =>
                    !item.Entry.IsDirectory &&
                    !item.Entry.IsSymbolicLink &&
                    item.Entry.IsRegularFile)
                .ToList();
            var directories = tree.Where(item => item.Entry.IsDirectory && !item.Entry.IsSymbolicLink)
                .ToList();
            var totalBytes = files.Sum(item => item.Entry.Size);
            var transferredBytes = 0L;
            var copiedBytes = 0L;
            var resumedBytes = 0L;
            var filesCompleted = 0;
            var filesSkipped = 0;

            Directory.CreateDirectory(destination);
            var names = new LocalDownloadNames(
                destination, directories.Concat(files).Select(item => item.RelativePath), record);
            foreach (var directory in directories)
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(names.AddFolder(directory.RelativePath));
            }

            string? singleChecksum = null;
            foreach (var remoteFile in files)
            {
                ct.ThrowIfCancellationRequested();
                var (localFile, taken) = names.AddFile(remoteFile.RelativePath);
                // Nobody agreed to replace what has the numbered name, so there it always keeps both.
                var namedOptions = taken
                    ? normalizedOptions with { ConflictPolicy = SftpConflictPolicy.Rename }
                    : normalizedOptions;
                var result = await AskOnConflictAsync(namedOptions, fileOptions => DownloadFileWithRetryAsync(
                    remoteFile.Entry.FullPath,
                    localFile,
                    remoteFile.RelativePath,
                    fileOptions,
                    progress,
                    transferredBytes,
                    totalBytes,
                    filesCompleted,
                    files.Count,
                    KeepBoth.For(fileOptions, record, remoteFile.RelativePath, () => names, taken),
                    ct), ct).ConfigureAwait(false);
                transferredBytes += remoteFile.Entry.Size;
                copiedBytes += result.Bytes;
                resumedBytes += result.ResumedBytes;
                filesCompleted++;
                filesSkipped += result.Skipped ? 1 : 0;
                singleChecksum = files.Count == 1 ? result.Sha256 : null;
            }

            record.Complete();
            ReportCompleted(
                progress,
                SftpTransferDirection.Download,
                RemotePath.GetName(source),
                totalBytes,
                filesCompleted,
                files.Count);
            return new SftpTransferResult(
                SftpTransferDirection.Download,
                source,
                destination,
                filesCompleted - filesSkipped,
                copiedBytes,
                resumedBytes,
                singleChecksum,
                Stopwatch.GetElapsedTime(started),
                filesSkipped,
                links);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    /// Sends one file. If its name is taken and nobody has decided about that yet, asks, then sends it
    /// once more with the answer. Files without a conflict cost no question and no extra request.
    /// </summary>
    private static async Task<FileTransferResult> AskOnConflictAsync(
        SftpTransferOptions options, Func<SftpTransferOptions, Task<FileTransferResult>> transfer, CancellationToken ct)
    {
        while (true)
        {
            try { return await transfer(options).ConfigureAwait(false); }
            catch (SftpTransferConflictException conflict) when (
                options.AskConflict is not null && options.EffectiveConflictPolicy == SftpConflictPolicy.Ask)
            {
                if (await options.AskConflict(conflict.Conflict, ct)
                        .ConfigureAwait(false) is not { } answer || answer == SftpConflictPolicy.Ask) throw;
                options = options with { ConflictPolicy = answer };
            }
            catch (SftpTransferUnresumableException doubt) when (options is { AskRestart: not null, StartsOver: false })
            {
                if (!await options.AskRestart(doubt.Message, ct).ConfigureAwait(false)) throw;
                options = options with { StartsOver = true };
            }
        }
    }

    /// <summary>
    /// The user goes on with an earlier run, but its partial file is not proven to belong to this source.
    /// Copying from the beginning is then the user's choice, never a silent one.
    /// </summary>
    private static void RequireChoiceToStartOver(
        SftpTransferOptions options, string name, SftpTransferCheckpoint? checkpoint, long length, long sourceTicks, bool hasPartial)
    {
        if (options.AskRestart is null || options.StartsOver || !options.Resume) return;
        (string Korean, string English) reason;
        if (checkpoint is not null && (checkpoint.TotalBytes != length || checkpoint.SourceLastWriteUtcTicks != sourceTicks))
            reason = ("중단된 뒤 원본 파일이 바뀌었습니다.", "The source has changed since.");
        else if (checkpoint is not null && hasPartial)
            reason = ("임시 파일이 원본과 맞지 않습니다.", "The temporary file does not fit the source.");
        else if (checkpoint is { TransferredBytes: > 0 })
            reason = ("임시 파일이 없습니다.", "Its temporary file is gone.");
        else if (hasPartial)
            reason = ("이어받기 기록이 없어 임시 파일을 확인할 수 없습니다.", "Without its resume record the temporary file cannot be trusted.");
        else if (checkpoint is null && options.ExpectsPartial)
            reason = ("이어받기 기록과 임시 파일이 없습니다.", "Its resume record and its temporary file are gone.");
        else
            return; // Nothing of this file was copied before.
        throw new SftpTransferUnresumableException(name, reason.Korean, reason.English);
    }

    // No file of a folder has this name, so the record can hold the folder itself beside them.
    private const string FolderItself = "/";

    /// <summary>
    /// Where a folder goes when its name can be taken. A new name is chosen once, for the folder. What
    /// is inside keeps its names. An interrupted job finds its folder again. Null skips the folder.
    /// </summary>
    private static async Task<string?> ChooseFolderAsync(
        SftpTransferOptions options, SftpTransferJobRecord record, SftpTransferDirection direction, string source, string destination,
        Func<string, bool> exists, CancellationToken ct)
    {
        if (options.EffectiveConflictPolicy != SftpConflictPolicy.Ask || options.AskConflict is not { } ask) return destination;
        // The record is a file on this PC. It names this folder, a numbered one beside it, or nothing.
        if (record.Chosen(FolderItself) is { } chosen && (chosen == destination || NumberedFolders(destination).Contains(chosen)))
            return chosen;
        if (await Task.Run(() => exists(destination), ct).ConfigureAwait(false))
        {
            var conflict = new SftpConflict(source, destination, IsDirectory: true) { Direction = direction };
            switch (await ask(conflict, ct).ConfigureAwait(false))
            {
                case null: throw new SftpTransferConflictException(conflict);
                case SftpConflictPolicy.Skip: return null;
                case SftpConflictPolicy.Rename:
                    destination = await Task.Run(() => NumberedFolders(destination).First(path => !exists(path)), ct).ConfigureAwait(false);
                    break;
            }
        }
        record.Choose(FolderItself, destination);
        return destination;
    }

    // A folder has no extension: "v1.2" becomes "v1.2 (1)".
    private static IEnumerable<string> NumberedFolders(string path) =>
        Enumerable.Range(1, 9_999).Select(index => $"{path} ({index})");

    private static SftpTransferResult SkippedFolder(
        SftpTransferDirection direction, string source, string destination, SftpTransferJobRecord record, long started)
    {
        record.Complete();
        return new SftpTransferResult(direction, source, destination, 0, 0, 0, null, Stopwatch.GetElapsedTime(started), FilesSkipped: 1);
    }

    private async Task<FileTransferResult> UploadFileWithRetryAsync(
        string localPath,
        string remotePath,
        string relativePath,
        SftpTransferOptions options,
        IProgress<SftpTransferProgress>? progress,
        long previousBytes,
        long totalBytes,
        int filesCompleted,
        int totalFiles,
        KeepBoth? keepBoth,
        CancellationToken ct) => await RunWithRetryAsync(
        SftpTransferDirection.Upload,
        relativePath,
        options,
        progress,
        previousBytes,
        totalBytes,
        filesCompleted,
        totalFiles,
        (attempt, reportFileBytes, reportPhase) => UploadFileCore(
            Client,
            localPath,
            remotePath,
            options,
            keepBoth,
            attempt,
            reportFileBytes,
            reportPhase,
            ct),
        ct).ConfigureAwait(false);

    private async Task<FileTransferResult> DownloadFileWithRetryAsync(
        string remotePath,
        string localPath,
        string relativePath,
        SftpTransferOptions options,
        IProgress<SftpTransferProgress>? progress,
        long previousBytes,
        long totalBytes,
        int filesCompleted,
        int totalFiles,
        KeepBoth? keepBoth,
        CancellationToken ct) => await RunWithRetryAsync(
        SftpTransferDirection.Download,
        relativePath,
        options,
        progress,
        previousBytes,
        totalBytes,
        filesCompleted,
        totalFiles,
        (attempt, reportFileBytes, reportPhase) => DownloadFileCore(
            Client,
            remotePath,
            localPath,
            options,
            keepBoth,
            attempt,
            reportFileBytes,
            reportPhase,
            ct),
        ct).ConfigureAwait(false);

    private FileTransferResult UploadFileCore(
        SftpClient client,
        string localPath,
        string remotePath,
        SftpTransferOptions options,
        KeepBoth? keepBoth,
        int attempt,
        Action<long> reportBytes,
        Action<SftpTransferPhase> reportPhase,
        CancellationToken ct)
    {
        var source = new FileInfo(localPath);
        if (!source.Exists)
            throw new FileNotFoundException($"Local file does not exist: {localPath}", localPath);
        EnsureRemoteDirectory(client, RemotePath.GetDirectory(remotePath));

        var sourceTicks = source.LastWriteTimeUtc.Ticks;
        if (keepBoth is not null)
        {
            var choice = keepBoth.Choose(remotePath, source.Length, sourceTicks, client.Exists,
                next: own => NumberedPaths(own).Skip(1).FirstOrDefault(candidate => !client.Exists(candidate))
                    ?? throw new IOException($"Could not find an available remote name for: {own}"),
                isSame: candidate => IsSentFile(client, candidate, source, options.VerifyChecksum, ct));
            if (choice.GivenUp is { } givenUp)
            {
                var (oldId, oldPartial) = StagedNames(SftpTransferDirection.Upload, source.FullName, givenUp);
                DeleteRemoteIfExists(client, oldPartial);
                _checkpointStore.Delete(oldId, ct);
            }
            if (choice.Finished)
            {
                reportBytes(source.Length);
                return new FileTransferResult(source.Length, source.Length, null);
            }
            remotePath = choice.Path;
        }

        var (id, partialPath) = StagedNames(SftpTransferDirection.Upload, source.FullName, remotePath);
        using var claim = _checkpointStore.ClaimStagedFile(id);
        var checkpoint = _checkpointStore.Load(id, ct);
        var offset = 0L;

        var replaceExistingDestination = false;
        SftpFileAttributes? previousAccess = null;
        if (client.Exists(remotePath))
        {
            var destinationAttributes = client.GetAttributes(remotePath);
            if (destinationAttributes.IsDirectory)
                throw new IOException($"A remote directory already exists: {remotePath}");

            // A job that asks has not noted which files it finished before an interruption.
            if ((options.VerifyChecksum || options.AskConflict is not null) && options.EffectiveConflictPolicy is not (SftpConflictPolicy.Skip or SftpConflictPolicy.NewerOnly or SftpConflictPolicy.Rename) &&
                destinationAttributes.IsRegularFile && destinationAttributes.Size == source.Length &&
                destinationAttributes.LastWriteTimeUtc == SftpFileMetadata.WholeSecondUtc(source.LastWriteTimeUtc))
            {
                var localHash = ComputeLocalSha256(source.FullName, source.Length, ct);
                var remoteHash = ComputeRemoteSha256(client, remotePath, source.Length, ct);
                if (CryptographicOperations.FixedTimeEquals(localHash, remoteHash))
                {
                    DeleteRemoteIfExists(client, partialPath);
                    _checkpointStore.TryDelete(checkpoint, ct);
                    reportBytes(source.Length);
                    return new FileTransferResult(source.Length, source.Length, Convert.ToHexString(localHash));
                }
            }

            switch (options.EffectiveConflictPolicy)
            {
                case SftpConflictPolicy.Overwrite:
                    replaceExistingDestination = true;
                    previousAccess = destinationAttributes;
                    break;
                case SftpConflictPolicy.Skip:
                    reportBytes(source.Length);
                    return new FileTransferResult(0, 0, null, Skipped: true);
                case SftpConflictPolicy.Rename:
                    // Somebody took the chosen name just now. The next attempt chooses another one.
                    throw new IOException($"Remote file already exists: {remotePath}");
                case SftpConflictPolicy.NewerOnly:
                    if (SftpFileMetadata.WholeSecondUtc(source.LastWriteTimeUtc) <= destinationAttributes.LastWriteTimeUtc)
                    {
                        reportBytes(source.Length);
                        return new FileTransferResult(0, 0, null, Skipped: true);
                    }
                    replaceExistingDestination = true;
                    previousAccess = destinationAttributes;
                    break;
                default:
                    throw new SftpTransferConflictException(new SftpConflict(source.FullName, remotePath)
                    {
                        Direction = SftpTransferDirection.Upload,
                        Source = new(source.Length, source.LastWriteTimeUtc),
                        Destination = new(destinationAttributes.Size, destinationAttributes.LastWriteTimeUtc),
                    });
            }
        }

        var isProven = false;
        if (options.Resume && checkpoint is not null &&
            checkpoint.TotalBytes == source.Length &&
            checkpoint.SourceLastWriteUtcTicks == sourceTicks &&
            checkpoint.PartialPath == partialPath &&
            client.Exists(partialPath))
        {
            var partialLength = client.GetAttributes(partialPath).Size;
            isProven = partialLength >= 0 && partialLength <= source.Length;
            if (isProven)
                offset = partialLength;
        }
        if (!isProven && options.AskRestart is not null)
            RequireChoiceToStartOver(options, source.Name, checkpoint, source.Length, sourceTicks, client.Exists(partialPath));

        if (!options.Resume || offset == 0)
        {
            DeleteRemoteIfExists(client, partialPath);
            _checkpointStore.Delete(id, ct);
            checkpoint = null;
            offset = 0;
        }

        reportBytes(offset);
        checkpoint = SaveCheckpoint(id, SftpTransferDirection.Upload, source.FullName, remotePath,
            partialPath, source.Length, offset, sourceTicks, ct);
        try
        {
            if (offset == 0 || offset < source.Length)
            {
                using var local = source.OpenRead();
                local.Position = offset;
                using var remote = client.Open(
                    partialPath,
                    offset > 0 ? FileMode.Open : FileMode.CreateNew,
                    FileAccess.Write);
                SftpFileMetadata.ProtectStagedUpload(client, partialPath, previousAccess);
                if (offset > 0)
                    remote.Seek(offset, SeekOrigin.Begin);

                CopyWithCheckpoint(
                    local,
                    remote,
                    offset,
                    source.Length,
                    transferred =>
                    {
                        reportBytes(transferred);
                        checkpoint = SaveCheckpoint(id, SftpTransferDirection.Upload, source.FullName, remotePath,
                            partialPath, source.Length, transferred, sourceTicks, ct);
                    },
                    ct);
                remote.Flush();
            }

            ct.ThrowIfCancellationRequested();
            if (client.GetAttributes(partialPath).Size != source.Length)
                throw new IOException("Staged file size does not match the source.");

            string? checksum = null;
            if (options.VerifyChecksum)
            {
                reportPhase(SftpTransferPhase.Verifying);
                var localHash = ComputeLocalSha256(source.FullName, source.Length, ct);
                var remoteHash = ComputeRemoteSha256(client, partialPath, source.Length, ct);
                if (!CryptographicOperations.FixedTimeEquals(localHash, remoteHash))
                    throw new SftpChecksumMismatchException(source.FullName, remotePath);
                checksum = Convert.ToHexString(localHash);
            }

            ct.ThrowIfCancellationRequested();
            reportPhase(SftpTransferPhase.Promoting);
            PromoteRemoteFile(client, partialPath, remotePath, replaceExistingDestination, source.LastWriteTimeUtc, ct);
            keepBoth?.Record.Finish(keepBoth.Source, remotePath, source.Length, sourceTicks);
            _checkpointStore.TryDelete(checkpoint, ct);
            return new FileTransferResult(source.Length, offset, checksum);
        }
        catch (SftpChecksumMismatchException)
        {
            // A complete but corrupt partial cannot be repaired by resuming at EOF.
            // Remove only Sutty's deterministic partial/checkpoint so the retry starts fresh.
            DeleteRemoteIfExists(client, partialPath);
            _checkpointStore.TryDelete(checkpoint, ct);
            throw;
        }
        catch
        {
            if (!options.Resume)
            {
                DeleteRemoteIfExists(client, partialPath);
                _checkpointStore.TryDelete(checkpoint, ct);
            }
            throw;
        }
    }

    private FileTransferResult DownloadFileCore(
        SftpClient client,
        string remotePath,
        string localPath,
        SftpTransferOptions options,
        KeepBoth? keepBoth,
        int attempt,
        Action<long> reportBytes,
        Action<SftpTransferPhase> reportPhase,
        CancellationToken ct)
    {
        var attributes = client.GetAttributes(remotePath);
        if (attributes.IsDirectory)
            throw new IOException($"Remote path is a directory: {remotePath}");
        if (attributes.IsSymbolicLink)
            throw new IOException($"Symbolic-link downloads are not followed: {remotePath}");

        var destination = Path.GetFullPath(localPath);
        var sourceTicks = attributes.LastWriteTimeUtc.Ticks;
        if (keepBoth is not null)
        {
            var choice = keepBoth.Choose(destination, attributes.Size, sourceTicks,
                path => File.Exists(path) || Directory.Exists(path),
                next: own => keepBoth.Names!.Next(keepBoth.Source, own),
                isSame: candidate => IsReceivedFile(client, remotePath, attributes, candidate, options.VerifyChecksum, ct));
            if (choice.GivenUp is { } givenUp)
            {
                var (oldId, oldPartial) = StagedNames(SftpTransferDirection.Download, remotePath, givenUp);
                TryDeleteLocal(oldPartial);
                _checkpointStore.Delete(oldId, ct);
            }
            if (choice.Finished)
            {
                reportBytes(attributes.Size);
                return new FileTransferResult(attributes.Size, attributes.Size, null);
            }
            destination = choice.Path;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var replaceExistingDestination = false;
        if (File.Exists(destination) && (options.VerifyChecksum || options.AskConflict is not null) &&
            options.EffectiveConflictPolicy is not (SftpConflictPolicy.Skip or SftpConflictPolicy.NewerOnly or SftpConflictPolicy.Rename))
        {
            var existing = new FileInfo(destination);
            if (existing.Length == attributes.Size &&
                SftpFileMetadata.WholeSecondUtc(existing.LastWriteTimeUtc) == attributes.LastWriteTimeUtc)
            {
                var remoteHash = ComputeRemoteSha256(client, remotePath, attributes.Size, ct);
                var localHash = ComputeLocalSha256(destination, attributes.Size, ct);
                if (CryptographicOperations.FixedTimeEquals(localHash, remoteHash))
                {
                    reportBytes(attributes.Size);
                    return new FileTransferResult(attributes.Size, attributes.Size,
                        Convert.ToHexString(localHash));
                }
            }
        }

        if (File.Exists(destination))
        {
            switch (options.EffectiveConflictPolicy)
            {
                case SftpConflictPolicy.Overwrite:
                    replaceExistingDestination = true;
                    break;
                case SftpConflictPolicy.Skip:
                    reportBytes(attributes.Size);
                    return new FileTransferResult(0, 0, null, Skipped: true);
                case SftpConflictPolicy.Rename:
                    // Somebody took the chosen name just now. The next attempt chooses another one.
                    throw new IOException($"Local file already exists: {destination}");
                case SftpConflictPolicy.NewerOnly:
                    if (SftpFileMetadata.WholeSecondUtc(File.GetLastWriteTimeUtc(destination)) >= attributes.LastWriteTimeUtc)
                    {
                        reportBytes(attributes.Size);
                        return new FileTransferResult(0, 0, null, Skipped: true);
                    }
                    replaceExistingDestination = true;
                    break;
                default:
                    var local = new FileInfo(destination);
                    throw new SftpTransferConflictException(new SftpConflict(remotePath, destination)
                    {
                        Direction = SftpTransferDirection.Download,
                        Source = new(attributes.Size, attributes.LastWriteTimeUtc),
                        Destination = new(local.Length, local.LastWriteTimeUtc),
                    });
            }
        }

        var (id, partialPath) = StagedNames(SftpTransferDirection.Download, remotePath, destination);
        using var claim = _checkpointStore.ClaimStagedFile(id);
        var checkpoint = _checkpointStore.Load(id, ct);
        var offset = 0L;
        var isProven = false;
        if (options.Resume && checkpoint is not null &&
            checkpoint.TotalBytes == attributes.Size &&
            checkpoint.SourceLastWriteUtcTicks == sourceTicks &&
            checkpoint.PartialPath == partialPath &&
            File.Exists(partialPath))
        {
            var partialLength = new FileInfo(partialPath).Length;
            isProven = partialLength >= 0 && partialLength <= attributes.Size;
            if (isProven)
                offset = partialLength;
        }
        if (!isProven)
            RequireChoiceToStartOver(options, RemotePath.GetName(remotePath), checkpoint, attributes.Size, sourceTicks, File.Exists(partialPath));

        if (!options.Resume || offset == 0)
        {
            TryDeleteLocal(partialPath);
            _checkpointStore.Delete(id, ct);
            checkpoint = null;
            offset = 0;
        }

        reportBytes(offset);
        checkpoint = SaveCheckpoint(id, SftpTransferDirection.Download, remotePath, destination,
            partialPath, attributes.Size, offset, sourceTicks, ct);
        try
        {
            {
                using var remote = client.OpenRead(remotePath);
                remote.Seek(offset, SeekOrigin.Begin);
                using var local = new FileStream(
                    partialPath,
                    offset > 0 ? FileMode.Open : FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    TransferBufferSize,
                    FileOptions.SequentialScan);
                local.SetLength(offset);
                local.Position = offset;
                CopyWithCheckpoint(
                    remote,
                    local,
                    offset,
                    attributes.Size,
                    transferred =>
                    {
                        reportBytes(transferred);
                        checkpoint = SaveCheckpoint(id, SftpTransferDirection.Download, remotePath, destination,
                            partialPath, attributes.Size, transferred, sourceTicks, ct);
                    },
                    ct);
                local.Flush(flushToDisk: true);
            }

            ct.ThrowIfCancellationRequested();
            if (new FileInfo(partialPath).Length != attributes.Size)
                throw new IOException("Staged file size does not match the source.");

            string? checksum = null;
            if (options.VerifyChecksum)
            {
                reportPhase(SftpTransferPhase.Verifying);
                var remoteHash = ComputeRemoteSha256(client, remotePath, attributes.Size, ct);
                var localHash = ComputeLocalSha256(partialPath, attributes.Size, ct);
                if (!CryptographicOperations.FixedTimeEquals(localHash, remoteHash))
                    throw new SftpChecksumMismatchException(remotePath, destination);
                checksum = Convert.ToHexString(localHash);
            }

            ct.ThrowIfCancellationRequested();
            reportPhase(SftpTransferPhase.Promoting);
            SftpFileMetadata.SetLocalWriteTime(partialPath, attributes.LastWriteTimeUtc);
            ct.ThrowIfCancellationRequested();
            File.Move(partialPath, destination, replaceExistingDestination);
            keepBoth?.Record.Finish(keepBoth.Source, destination, attributes.Size, sourceTicks);
            _checkpointStore.TryDelete(checkpoint, ct);
            return new FileTransferResult(attributes.Size, offset, checksum);
        }
        catch (SftpChecksumMismatchException)
        {
            // A checksum retry must re-download bytes instead of repeatedly validating
            // the same corrupt completed partial.
            TryDeleteLocal(partialPath);
            _checkpointStore.TryDelete(checkpoint, ct);
            throw;
        }
        catch
        {
            if (!options.Resume)
            {
                TryDeleteLocal(partialPath);
                _checkpointStore.TryDelete(checkpoint, ct);
            }
            throw;
        }
    }

    private async Task<T> RunWithRetryAsync<T>(
        SftpTransferDirection direction,
        string relativePath,
        SftpTransferOptions options,
        IProgress<SftpTransferProgress>? progress,
        long previousBytes,
        long totalBytes,
        int filesCompleted,
        int totalFiles,
        Func<int, Action<long>, Action<SftpTransferPhase>, T> operation,
        CancellationToken ct)
    {
        var attempts = options.RetryEnabled ? options.MaxRetries + 1 : 1;
        Exception? lastError = null;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                long latestBytes = 0;
                return await Task.Run(() => operation(
                    attempt,
                    fileBytes =>
                    {
                        latestBytes = Math.Max(0, fileBytes);
                        ReportPhase(SftpTransferPhase.Transferring);
                    },
                    ReportPhase), ct).ConfigureAwait(false);

                void ReportPhase(SftpTransferPhase phase) => progress?.Report(new SftpTransferProgress(
                    direction,
                    phase,
                    relativePath,
                    Math.Min(totalBytes, previousBytes + latestBytes),
                    totalBytes,
                    filesCompleted,
                    totalFiles,
                    attempt));
            }
            catch (Exception error) when (
                attempt < attempts &&
                IsTransient(error) &&
                !ct.IsCancellationRequested)
            {
                lastError = error;
                progress?.Report(new SftpTransferProgress(
                    direction,
                    SftpTransferPhase.Retrying,
                    relativePath,
                    previousBytes,
                    totalBytes,
                    filesCompleted,
                    totalFiles,
                    attempt + 1,
                    error.Message));
                await ReconnectForRetryAsync(ct).ConfigureAwait(false);
                var delayMs = Math.Min(
                    30_000,
                    options.InitialRetryDelay.TotalMilliseconds * Math.Pow(2, attempt - 1));
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), ct).ConfigureAwait(false);
            }
        }

        throw lastError ?? new IOException("SFTP transfer failed.");
    }

    private async Task RunWithRetryAsync(
        SftpTransferDirection direction,
        string relativePath,
        SftpTransferOptions options,
        IProgress<SftpTransferProgress>? progress,
        long previousBytes,
        long totalBytes,
        int filesCompleted,
        int totalFiles,
        Action operation,
        CancellationToken ct) => await RunWithRetryAsync(
        direction,
        relativePath,
        options,
        progress,
        previousBytes,
        totalBytes,
        filesCompleted,
        totalFiles,
        (_, _, _) =>
        {
            operation();
            return true;
        },
        ct).ConfigureAwait(false);

    private async Task<T> RunWithRetryAsync<T>(
        SftpTransferDirection direction,
        string relativePath,
        SftpTransferOptions options,
        IProgress<SftpTransferProgress>? progress,
        long previousBytes,
        long totalBytes,
        int filesCompleted,
        int totalFiles,
        Func<T> operation,
        CancellationToken ct) => await RunWithRetryAsync(
        direction,
        relativePath,
        options,
        progress,
        previousBytes,
        totalBytes,
        filesCompleted,
        totalFiles,
        (_, _, _) => operation(),
        ct).ConfigureAwait(false);

    private async Task ReconnectForRetryAsync(CancellationToken ct)
    {
        if (_reconnectAsync is null)
            return;
        var reconnected = await _reconnectAsync(ct).ConfigureAwait(false);
        if (reconnected is not { IsConnected: true })
            throw new InvalidOperationException("SFTP reconnect did not produce a connected client.");
    }

    private static bool IsTransient(Exception error) => error switch
    {
        OperationCanceledException => false,
        SftpTransferConflictException => false,
        SftpTransferUnresumableException => false,
        SftpPathNotFoundException => false,
        SftpPermissionDeniedException => false,
        SshAuthenticationException => false,
        SftpChecksumMismatchException => true,
        SshConnectionException => true,
        SshOperationTimeoutException => true,
        SocketException => true,
        TimeoutException => true,
        EndOfStreamException => true,
        ObjectDisposedException => true,
        IOException => true,
        InvalidOperationException { Message: NotConnected } => true,
        InvalidOperationException invalid when invalid.Message.Contains(
            "not connected", StringComparison.OrdinalIgnoreCase) => true,
        _ => false,
    };

    private static IReadOnlyList<RemoteTreeEntry> EnumerateRemoteTreeCore(
        SftpClient client,
        string path,
        CancellationToken ct,
        Action<ISftpFile>? found = null,
        bool skipUnreadable = false)
    {
        var root = RemotePath.Normalize(path);
        var result = new List<RemoteTreeEntry>();
        Walk(root, "", 0);
        return result;

        void Walk(string directory, string relativeDirectory, int depth)
        {
            ct.ThrowIfCancellationRequested();
            IEnumerable<ISftpFile> listing;
            try { listing = client.ListDirectory(directory); }
            catch (SshException error) when (skipUnreadable && depth > 0 &&
                error is SftpPermissionDeniedException or SftpPathNotFoundException)
            {
                return; // One private or vanished folder must not end a whole search.
            }
            var entries = listing
                .Where(item => item.Name is not "." and not "..")
                .OrderByDescending(item => item.IsDirectory)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.Ordinal)
                .ToList();
            foreach (var item in entries)
            {
                ct.ThrowIfCancellationRequested();
                ValidateRemotePathSegment(item.Name);
                if (result.Count >= MaxTreeEntries)
                    throw new IOException($"Remote tree exceeds {MaxTreeEntries:N0} entries.");
                var relativePath = string.IsNullOrEmpty(relativeDirectory)
                    ? item.Name
                    : relativeDirectory + "/" + item.Name;
                var entry = new RemoteFileEntry
                {
                    Name = item.Name,
                    FullPath = item.FullName,
                    IsDirectory = item.IsDirectory,
                    IsSymbolicLink = item.IsSymbolicLink,
                    IsRegularFile = item.IsRegularFile,
                    Size = item.Length,
                    Modified = item.LastWriteTime,
                };
                result.Add(new RemoteTreeEntry(entry, relativePath, depth));
                found?.Invoke(item);
                if (item.IsDirectory && !item.IsSymbolicLink)
                {
                    if (depth >= MaxTreeDepth)
                        throw new IOException($"Remote tree exceeds the maximum depth of {MaxTreeDepth}.");
                    Walk(item.FullName, relativePath, depth + 1);
                }
            }
        }
    }

    private static SftpDeletePreview CreateDeletePreview(
        SftpClient client,
        string path,
        CancellationToken ct)
    {
        var root = RequireSafeDeleteRoot(path);
        var target = FindEntry(client, root);
        if (!target.IsDirectory || target.IsSymbolicLink)
        {
            return new SftpDeletePreview(
                root,
                FileCount: 1,
                DirectoryCount: 0,
                TotalBytes: Math.Max(0, target.Length),
                PreviewPaths: [RemotePath.GetName(root)]);
        }

        var tree = EnumerateRemoteTreeCore(client, root, ct);
        var files = tree.Where(entry => !entry.Entry.IsDirectory || entry.Entry.IsSymbolicLink).ToArray();
        var directories = tree.Count(entry => entry.Entry.IsDirectory && !entry.Entry.IsSymbolicLink) + 1;
        return new SftpDeletePreview(
            root,
            files.Length,
            directories,
            files.Sum(entry => Math.Max(0, entry.Entry.Size)),
            tree.Take(20).Select(entry => entry.RelativePath).ToArray());
    }

    private static void DeletePathRecursively(SftpClient client, string path, CancellationToken ct)
    {
        var root = RequireSafeDeleteRoot(path);
        // Parents come first. A link is one entry of its own and its target is never listed.
        var entries = new List<ISftpFile> { FindEntry(client, root) };
        if (entries[0].IsDirectory && !entries[0].IsSymbolicLink)
            EnumerateRemoteTreeCore(client, root, ct, entries.Add);
        for (var index = entries.Count - 1; index >= 0; index--)
        {
            ct.ThrowIfCancellationRequested();
            entries[index].Delete();
        }
    }

    private static string RequireSafeDeleteRoot(string path)
    {
        var root = RemotePath.Normalize(path);
        if (root == "/")
            throw new IOException("The remote root cannot be deleted.");
        return root;
    }

    private static bool IsDirectoryNotLink(SftpClient client, string path)
    {
        var attributes = client.GetAttributes(path);
        return attributes.IsDirectory && !attributes.IsSymbolicLink;
    }

    private static void ApplyPermissions(
        SftpClient client,
        string path,
        int unixMode,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // SSH.NET expects the octal digits written as a decimal number: 0644 is 644, not 420.
        client.ChangePermissions(path, short.Parse(Convert.ToString(unixMode, 8), CultureInfo.InvariantCulture));
    }

    private static LocalTree EnumerateLocalTree(DirectoryInfo root, CancellationToken ct)
    {
        var directories = new List<LocalDirectory>();
        var files = new List<LocalFile>();
        var links = 0;
        Walk(root, "");
        return new LocalTree(directories, files, links);

        void Walk(DirectoryInfo directory, string relativeDirectory)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var childDirectory in directory.EnumerateDirectories()
                         .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (LocalLink.IsLink(childDirectory))
                {
                    links++;
                    continue;
                }
                var relative = string.IsNullOrEmpty(relativeDirectory)
                    ? childDirectory.Name
                    : Path.Combine(relativeDirectory, childDirectory.Name);
                directories.Add(new LocalDirectory(childDirectory, relative));
                if (directories.Count + files.Count > MaxTreeEntries)
                    throw new IOException($"Local tree exceeds {MaxTreeEntries:N0} entries.");
                if (relative.Count(ch => ch == Path.DirectorySeparatorChar) >= MaxTreeDepth)
                    throw new IOException($"Local tree exceeds the maximum depth of {MaxTreeDepth}.");
                Walk(childDirectory, relative);
            }

            foreach (var file in directory.EnumerateFiles()
                         .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (LocalLink.IsLink(file))
                {
                    links++;
                    continue;
                }
                var relative = string.IsNullOrEmpty(relativeDirectory)
                    ? file.Name
                    : Path.Combine(relativeDirectory, file.Name);
                files.Add(new LocalFile(file, relative));
                if (directories.Count + files.Count > MaxTreeEntries)
                    throw new IOException($"Local tree exceeds {MaxTreeEntries:N0} entries.");
            }
        }
    }

    private static void EnsureRemoteDirectory(SftpClient client, string path)
    {
        var normalized = RemotePath.Normalize(path);
        if (normalized == "/")
            return;
        if (client.Exists(normalized))
        {
            if (!client.GetAttributes(normalized).IsDirectory)
                throw new IOException($"Remote path is not a directory: {normalized}");
            return;
        }
        EnsureRemoteDirectory(client, RemotePath.GetDirectory(normalized));
        client.CreateDirectory(normalized);
    }

    private static string CombineRelative(string remoteRoot, string relativePath)
    {
        var result = remoteRoot;
        foreach (var segment in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            result = RemotePath.Combine(result, segment);
        }
        return result;
    }

    internal static string CombineLocalRelative(string localRoot, string relativePath)
    {
        var root = Path.GetFullPath(localRoot);
        var result = root;
        foreach (var segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            ValidateLocalFileName(segment);
            result = Path.Combine(result, segment);
        }
        var candidate = Path.GetFullPath(result);
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!candidate.Equals(root, StringComparison.OrdinalIgnoreCase) &&
            !candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("The remote path would escape the selected local directory.");
        }
        return candidate;
    }

    private SftpTransferJobRecord OpenJobRecord(
        SftpTransferOptions options, SftpTransferDirection direction, string sourcePath, string destinationPath) =>
        SftpTransferJobRecord.Open(
            _checkpointStore.JobRecordDirectory, options.JobId, _checkpointScope, direction, sourcePath, destinationPath);

    private (string Id, string PartialPath) StagedNames(
        SftpTransferDirection direction, string sourcePath, string destinationPath)
    {
        var id = SftpTransferCheckpointStore.CreateId(_checkpointScope, direction, sourcePath, destinationPath);
        return (id, destinationPath + $".sutty-{id[..12]}.part");
    }

    /// <summary>
    /// "Keep both" for one file. The job sends it once under a free name of its own and finds that
    /// copy again after a pause, a retry or a restart. What any other job or the user has put
    /// there is left alone and never counts as this file, also when it has the same content.
    /// </summary>
    private sealed record KeepBoth(SftpTransferJobRecord Record, string Source, LocalDownloadNames? Names)
    {
        /// <summary>Null when the options do not keep both.</summary>
        public static KeepBoth? For(
            SftpTransferOptions options,
            SftpTransferJobRecord record,
            string source,
            Func<LocalDownloadNames>? names = null,
            bool taken = false)
        {
            if (options.EffectiveConflictPolicy != SftpConflictPolicy.Rename) return null;
            return new KeepBoth(record, source, names?.Invoke()) { Taken = taken, ComparesContent = options.VerifyChecksum };
        }

        // Another file of the same download has the own name of this one.
        private bool Taken { get; init; }

        // Whether isSame reads both files. Size and time alone prove nothing without a note.
        private bool ComparesContent { get; init; }

        /// <summary>
        /// The path to transfer to, or to the copy that is finished. GivenUp is a name this job
        /// had chosen before somebody else took it, with a partial file that is no use any more.
        /// </summary>
        public (string Path, bool Finished, string? GivenUp) Choose(
            string own,
            long size,
            long writeTicks,
            Func<string, bool> exists,
            Func<string, string> next,
            Func<string, bool> isSame)
        {
            var chosen = Record.Chosen(Source);
            // The record is a file on this PC. It names a file next to the own one or nothing.
            if (chosen is not null && !NumberedPaths(own).Contains(chosen, StringComparer.OrdinalIgnoreCase)) chosen = null;
            var path = chosen ?? (Taken ? next(own) : own);
            if (exists(path))
            {
                // The app can end between the last step of a file and the note about it. And either
                // file can have changed since the note, with the same size and time.
                var noted = chosen is not null && Record.IsFinished(Source, path, size, writeTicks);
                if (chosen is not null && (noted || ComparesContent) && isSame(path))
                {
                    if (!noted) Record.Finish(Source, path, size, writeTicks);
                    return (path, true, null);
                }
                path = next(own);
            }
            Record.Choose(Source, path);
            return (path, false, chosen is not null && chosen != path ? chosen : null);
        }
    }

    // The time is compared to the second, which is what SFTP keeps.
    private static bool IsSentFile(SftpClient client, string path, FileInfo source, bool compareContent, CancellationToken ct)
    {
        var sent = client.GetAttributes(path);
        return sent.IsRegularFile && sent.Size == source.Length &&
               sent.LastWriteTimeUtc == SftpFileMetadata.WholeSecondUtc(source.LastWriteTimeUtc) &&
               (!compareContent || CryptographicOperations.FixedTimeEquals(
                   ComputeLocalSha256(source.FullName, source.Length, ct), ComputeRemoteSha256(client, path, source.Length, ct)));
    }

    private static bool IsReceivedFile(
        SftpClient client, string remotePath, SftpFileAttributes source, string path, bool compareContent, CancellationToken ct)
    {
        var received = new FileInfo(path);
        return received.Exists && received.Length == source.Size &&
               SftpFileMetadata.WholeSecondUtc(received.LastWriteTimeUtc) == source.LastWriteTimeUtc &&
               (!compareContent || CryptographicOperations.FixedTimeEquals(
                   ComputeRemoteSha256(client, remotePath, source.Size, ct), ComputeLocalSha256(path, source.Size, ct)));
    }

    /// <summary>The path itself, then "name (1).ext", "name (2).ext" and so on.</summary>
    internal static IEnumerable<string> NumberedPaths(string path)
    {
        yield return path;
        var extension = Path.GetExtension(path);
        var stem = path[..^extension.Length];
        for (var index = 1; index <= 9_999; index++)
            yield return $"{stem} ({index}){extension}";
    }

    private static void ValidateRemotePathSegment(string name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            name is "." or ".." ||
            name.Contains('/') ||
            name.Contains('\0') ||
            name.Any(char.IsControl))
        {
            throw new IOException($"The server returned an unsafe remote path segment: {name}");
        }
    }

    private static void ValidateLocalFileName(string name)
    {
        ValidateRemotePathSegment(name);
        if (string.IsNullOrWhiteSpace(name) ||
            name.Length > 255 ||
            name is "." or ".." ||
            name.EndsWith(' ') ||
            name.EndsWith('.') ||
            name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/', '\\']) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Path.IsPathRooted(name) ||
            IsReservedWindowsDeviceName(name))
        {
            throw new IOException($"The server returned an unsafe file name: {name}");
        }
    }

    private static bool IsReservedWindowsDeviceName(string name)
    {
        var stem = name.Split('.', 2)[0].TrimEnd(' ', '.');
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
               stem.Length == 4 &&
               (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
               stem[3] is >= '1' and <= '9';
    }

    private static void CopyWithCheckpoint(
        Stream source,
        Stream destination,
        long initialOffset,
        long totalBytes,
        Action<long> checkpoint,
        CancellationToken ct)
    {
        var buffer = new byte[TransferBufferSize];
        var transferred = initialOffset;
        var lastCheckpointBytes = initialOffset;
        var lastCheckpointAt = Stopwatch.GetTimestamp();
        int read;
        while ((read = source.Read(buffer, 0, NextRead(buffer, totalBytes, transferred))) > 0)
        {
            ct.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
            transferred += read;
            var now = Stopwatch.GetTimestamp();
            if (transferred - lastCheckpointBytes >= CheckpointByteInterval ||
                Stopwatch.GetElapsedTime(lastCheckpointAt, now) >= CheckpointTimeInterval)
            {
                checkpoint(Math.Min(transferred, totalBytes));
                lastCheckpointBytes = transferred;
                lastCheckpointAt = now;
            }
        }
        checkpoint(Math.Min(transferred, totalBytes));
    }

    private SftpTransferCheckpoint SaveCheckpoint(
        string id,
        SftpTransferDirection direction,
        string sourcePath,
        string destinationPath,
        string partialPath,
        long totalBytes,
        long transferredBytes,
        long sourceLastWriteUtcTicks,
        CancellationToken ct) => _checkpointStore.Save(new SftpTransferCheckpoint
    {
        Id = id,
        Scope = _checkpointScope,
        Direction = direction,
        SourcePath = sourcePath,
        DestinationPath = destinationPath,
        PartialPath = partialPath,
        TotalBytes = totalBytes,
        TransferredBytes = transferredBytes,
        SourceLastWriteUtcTicks = sourceLastWriteUtcTicks,
    }, ct);

    // A log can grow while it is copied. Only the size seen at the start belongs to this transfer.
    // Files such as /proc entries report 0 bytes and are read to the end, which then fails the size check.
    private static int NextRead(byte[] buffer, long length, long done) =>
        length == 0 ? buffer.Length : (int)Math.Min(buffer.Length, length - done);

    private static byte[] ComputeLocalSha256(string path, long length, CancellationToken ct)
    {
        using var stream = File.OpenRead(path);
        return ComputeSha256(stream, length, ct);
    }

    private static byte[] ComputeRemoteSha256(SftpClient client, string path, long length, CancellationToken ct)
    {
        using var stream = client.OpenRead(path);
        return ComputeSha256(stream, length, ct);
    }

    private static byte[] ComputeSha256(Stream stream, long length, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[TransferBufferSize];
        var done = 0L;
        int read;
        while ((read = stream.Read(buffer, 0, NextRead(buffer, length, done))) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            done += read;
        }
        return hash.GetHashAndReset();
    }

    private static void PromoteRemoteFile(
        SftpClient client,
        string partialPath,
        string destinationPath,
        bool overwrite,
        DateTime sourceTime,
        CancellationToken ct)
    {
        string? backupPath = null;
        var destination = client.Exists(destinationPath) ? client.Get(destinationPath) : null;
        if (destination is not null && !overwrite)
            throw new IOException($"Remote file already exists: {destinationPath}");
        // SSH.NET canonicalizes the path before lstat. A symlinked parent is fine,
        // but replacing a resolved leaf could rename a different directory entry.
        if (destination is not null && destination.FullName != destinationPath &&
            destination.FullName != RemotePath.Combine(client.Get(RemotePath.GetDirectory(destinationPath)).FullName,
                RemotePath.GetName(destinationPath)))
            throw new InvalidOperationException("심볼릭 링크 대상은 교체할 수 없습니다. / Cannot replace a symbolic-link destination.");

        ct.ThrowIfCancellationRequested();
        SftpFileMetadata.PrepareRemoteFile(client, partialPath, sourceTime, destination?.Attributes);
        ct.ThrowIfCancellationRequested();
        if (destination is not null)
        {
            backupPath = destinationPath + $".sutty-{Guid.NewGuid():N}.backup";
            client.RenameFile(destinationPath, backupPath);
        }

        try
        {
            client.RenameFile(partialPath, destinationPath);
        }
        catch (Exception error) when (backupPath is not null)
        {
            try
            {
                if (client.Exists(backupPath) && !client.Exists(destinationPath))
                    client.RenameFile(backupPath, destinationPath);
            }
            catch (Exception restoreError)
            {
                // Often the connection is gone. The user has to know where the original is.
                throw new SftpOriginalRetainedException(destinationPath, backupPath,
                    new AggregateException(error, restoreError));
            }
            throw;
        }

        if (backupPath is not null)
            DeleteRemoteIfExists(client, backupPath);
    }

    private static void DeleteRemoteIfExists(SftpClient client, string path)
    {
        try
        {
            if (client.Exists(path) && !client.GetAttributes(path).IsDirectory)
                client.DeleteFile(path);
        }
        catch
        {
            // Cleanup must not hide the original transfer error.
        }
    }

    private static void TryDeleteLocal(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void ReportCompleted(
        IProgress<SftpTransferProgress>? progress,
        SftpTransferDirection direction,
        string relativePath,
        long totalBytes,
        int filesCompleted,
        int totalFiles) => progress?.Report(new SftpTransferProgress(
        direction,
        SftpTransferPhase.Completed,
        relativePath,
        totalBytes,
        totalBytes,
        filesCompleted,
        totalFiles,
        1));

    private sealed record FileTransferResult(
        long Bytes,
        long ResumedBytes,
        string? Sha256,
        bool Skipped = false);
    private sealed record LocalDirectory(DirectoryInfo Info, string RelativePath);
    private sealed record LocalFile(FileInfo Info, string RelativePath);
    private sealed record LocalTree(List<LocalDirectory> Directories, List<LocalFile> Files, int Links);
}

/// <summary>
/// Replacing a remote file stopped halfway, and the original could not be put back under its name.
/// Never retried by itself: another attempt would leave the original behind unnoticed.
/// </summary>
public sealed class SftpOriginalRetainedException(string destinationPath, string backupPath, Exception inner)
    : Exception($"덮어쓰기가 중단되었습니다. 원본은 서버에 '{backupPath}' 이름으로 남아 있을 수 있습니다. " +
        $"다시 연결한 뒤 '{destinationPath}'이(가) 없으면 이 파일의 이름을 되돌리세요. / " +
        $"Overwriting was interrupted. The original can still be on the server as '{backupPath}'. " +
        $"Reconnect and, if '{destinationPath}' is missing, rename that file back.", inner)
{
    public string DestinationPath { get; } = destinationPath;
    public string BackupPath { get; } = backupPath;
}

public sealed class SftpChecksumMismatchException(string sourcePath, string destinationPath)
    : IOException($"SHA-256 verification failed: {sourcePath} -> {destinationPath}")
{
    public string SourcePath { get; } = sourcePath;
    public string DestinationPath { get; } = destinationPath;
}

/// <summary>Another window or app instance runs this transfer. Not retried: the other one finishes it.</summary>
public sealed class SftpTransferBusyException(Exception inner)
    : Exception("다른 Sutty 창에서 같은 파일을 전송하고 있습니다. 끝난 뒤 다시 시도하세요. / " +
        "Another Sutty window is transferring this file. Try again when it has finished.", inner);

/// <summary>What an earlier run copied cannot be gone on with for certain. Only the user starts over.</summary>
public sealed class SftpTransferUnresumableException(string name, string korean, string english)
    : Exception($"'{name}'을(를) 이어받을 수 없습니다. {korean} 처음부터 다시 전송해야 합니다. / " +
        $"'{name}' cannot be resumed. {english} It has to be transferred again from the beginning.");

/// <summary>Raised when a job retained the interactive Ask policy but reaches a collision.</summary>
public sealed class SftpTransferConflictException(SftpConflict conflict)
    : IOException($"같은 이름이 있어 처리 방법을 선택해야 합니다. / The name is taken and needs a decision: {conflict.SourcePath} -> {conflict.DestinationPath}")
{
    public SftpTransferConflictException(string sourcePath, string destinationPath)
        : this(new SftpConflict(sourcePath, destinationPath)) { }

    public SftpConflict Conflict { get; } = conflict;
    public string SourcePath => Conflict.SourcePath;
    public string DestinationPath => Conflict.DestinationPath;
}
