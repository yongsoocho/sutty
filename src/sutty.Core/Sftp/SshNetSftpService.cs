using Renci.SshNet;
using Renci.SshNet.Sftp;
using sutty.Core.Models;

namespace sutty.Core.Sftp;

/// <summary>
/// Each SSH.NET client has one owner at a time. Interactive listings can use a
/// separately verified read-only connection while a transfer owns the main client.
/// </summary>
public sealed partial class SshNetSftpService : ISftpService
{
    private readonly Func<SftpClient?> _clientProvider;
    private readonly Func<CancellationToken, Task<SftpClient?>>? _reconnectAsync;
    private readonly SftpTransferCheckpointStore _checkpointStore;
    private string _checkpointScope;
    internal void BindVerifiedEndpoint(string identity) => _checkpointScope = identity;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly SemaphoreSlim _browseGate = new(1, 1);
    private readonly Func<CancellationToken, Task<SftpClient>>? _openBrowseClient;
    private CancellationTokenSource _browseLifetime = new();
    private SftpClient? _browseClient;
    private readonly SemaphoreSlim _workerSlots = new(4, 4);
    private readonly object _workerLifetimeGate = new();
    private CancellationTokenSource _workerLifetime = new();

    public async Task<SftpTransferResult> RunIndependentTransferAsync(
        Func<ISftpService, CancellationToken, Task<SftpTransferResult>> transfer, CancellationToken ct)
    {
        if (_openBrowseClient is null) return await transfer(this, ct).ConfigureAwait(false);
        CancellationTokenSource linked;
        lock (_workerLifetimeGate)
            linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _workerLifetime.Token);
        using (linked)
        {
            var token = linked.Token;
            await _workerSlots.WaitAsync(token).ConfigureAwait(false);
            SftpClient? client = null;
            try
            {
                async Task<SftpClient?> OpenAsync(CancellationToken attempt)
                {
                    client?.Dispose();
                    client = null;
                    return client = await _openBrowseClient(attempt).ConfigureAwait(false);
                }
                await OpenAsync(token).ConfigureAwait(false);
                var service = new SshNetSftpService(() => client, _checkpointScope, OpenAsync, _checkpointStore);
                return await transfer(service, token).ConfigureAwait(false);
            }
            finally { try { client?.Dispose(); } finally { _workerSlots.Release(); } }
        }
    }

    public SshNetSftpService(
        Func<SftpClient?> clientProvider,
        string checkpointScope = "default",
        Func<CancellationToken, Task<SftpClient?>>? reconnectAsync = null,
        SftpTransferCheckpointStore? checkpointStore = null,
        Func<CancellationToken, Task<SftpClient>>? openBrowseClient = null)
    {
        _clientProvider = clientProvider;
        _openBrowseClient = openBrowseClient;
        _checkpointScope = string.IsNullOrWhiteSpace(checkpointScope) ? "default" : checkpointScope;
        _reconnectAsync = reconnectAsync;
        _checkpointStore = checkpointStore ?? SftpTransferCheckpointStore.Default;
    }

    private const string NotConnected = "SFTP 채널이 연결되어 있지 않습니다.";

    private SftpClient Client =>
        _clientProvider() is { IsConnected: true } client
            ? client
            : throw new InvalidOperationException(NotConnected);

    public async Task<IReadOnlyList<RemoteFileEntry>> ListDirectoryAsync(
        string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // Ordinary navigation needs no additional SSH authentication. On contention, or when the
        // main connection was lost, only listing uses the auxiliary connection; it never writes or
        // retries a job.
        if (_openBrowseClient is null || (_clientProvider() is { IsConnected: true } && _operationGate.Wait(0, ct)))
        {
            if (_openBrowseClient is null) await _operationGate.WaitAsync(ct).ConfigureAwait(false);
            try { return await ReadDirectoryAsync(Client, path, ct).ConfigureAwait(false); }
            finally { _operationGate.Release(); }
        }

        await _browseGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _browseLifetime.Token);
            linked.Token.ThrowIfCancellationRequested();
            if (_browseClient is not { IsConnected: true })
            {
                _browseClient?.Dispose();
                _browseClient = null;
                _browseClient = await _openBrowseClient(linked.Token).ConfigureAwait(false);
            }
            return await ReadDirectoryAsync(_browseClient, path, linked.Token).ConfigureAwait(false);
        }
        finally { _browseGate.Release(); }
    }

    private static async Task<IReadOnlyList<RemoteFileEntry>> ReadDirectoryAsync(
        SftpClient client, string path, CancellationToken ct)
    {
        var entries = new List<RemoteFileEntry>();
        await foreach (var file in client.ListDirectoryAsync(path, ct).ConfigureAwait(false))
        {
            if (file.Name is "." or "..") continue;
            DirectoryListingLimit.CheckNext(entries.Count);
            entries.Add(new RemoteFileEntry
            {
                Name = file.Name, FullPath = file.FullName, IsDirectory = file.IsDirectory,
                IsSymbolicLink = file.IsSymbolicLink, IsRegularFile = file.IsRegularFile,
                Size = file.Length, Modified = file.LastWriteTimeUtc,
            });
        }
        return entries.OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
    }

    public Task UploadFileAsync(string localPath, string remoteDirectory, bool overwrite = false,
        IProgress<double>? progress = null, CancellationToken ct = default) => SerializedAsync(() =>
    {
        var client = Client;
        var remotePath = RemotePath.Combine(remoteDirectory, Path.GetFileName(localPath));
        var temporaryPath = remotePath + $".sutty-{Guid.NewGuid():N}.part";

        var existing = client.Exists(remotePath) ? client.GetAttributes(remotePath) : null;
        if (existing is not null)
        {
            if (existing.IsDirectory)
                throw new IOException($"A remote directory already exists: {remotePath}");
            if (!overwrite)
                throw new IOException($"Remote file already exists: {remotePath}");
        }

        progress?.Report(0.0);
        try
        {
            DateTime sourceTime;
            using (var local = File.OpenRead(localPath))
            using (var remote = client.Open(temporaryPath, FileMode.CreateNew, FileAccess.Write))
            {
                SftpFileMetadata.ProtectStagedUpload(client, temporaryPath, existing);
                sourceTime = File.GetLastWriteTimeUtc(local.SafeFileHandle);
                var total = local.Length;
                var buffer = new byte[81920];
                int read;
                while ((read = local.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    remote.Write(buffer, 0, read);
                    progress?.Report(total == 0 ? 1.0 : (double)local.Position / total);
                }
            }

            PromoteRemoteFile(client, temporaryPath, remotePath, overwrite, sourceTime, ct);
            progress?.Report(1.0);
        }
        catch
        {
            DeleteRemoteIfExists(client, temporaryPath);
            throw;
        }
    }, ct);

    public Task DownloadFileAsync(string remotePath, string localPath, bool overwrite = false,
        IProgress<double>? progress = null, CancellationToken ct = default) => SerializedAsync(() =>
    {
        if (!overwrite && File.Exists(localPath))
            throw new IOException($"Local file already exists: {localPath}");

        progress?.Report(0.0);
        var temporaryPath = localPath + $".sutty-{Guid.NewGuid():N}.part";
        try
        {
            var sourceTime = Client.GetAttributes(remotePath).LastWriteTimeUtc;
            using (var remote = Client.OpenRead(remotePath))
            using (var local = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var total = remote.Length;
                var transferred = 0L;
                var buffer = new byte[81920];
                int read;
                while ((read = remote.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    local.Write(buffer, 0, read);
                    transferred += read;
                    progress?.Report(total == 0 ? 1.0 : (double)transferred / total);
                }
                local.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            SftpFileMetadata.SetLocalWriteTime(temporaryPath, sourceTime);
            ct.ThrowIfCancellationRequested();
            File.Move(temporaryPath, localPath, overwrite);
            progress?.Report(1.0);
        }
        catch
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            throw;
        }
    }, ct);

    public Task MoveAsync(string sourcePath, string destinationPath, CancellationToken ct = default)
        => SerializedAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            var client = Client;
            var source = NormalizeRemoteMovePath(sourcePath);
            var destination = NormalizeRemoteMovePath(destinationPath);
            if (source == "/")
                throw new IOException("The remote root cannot be moved.");
            if (source == destination)
                throw new IOException("The source and destination paths are the same.");
            var entry = FindEntry(client, source);
            var destinationParent = RemotePath.GetDirectory(destination);
            if (!client.Exists(destinationParent) ||
                !client.GetAttributes(destinationParent).IsDirectory)
            {
                throw new DirectoryNotFoundException(
                    $"Remote destination directory does not exist: {destinationParent}");
            }
            // Exists follows links, so it misses a link whose target is gone.
            var destinationName = RemotePath.GetName(destination);
            if (client.ListDirectory(destinationParent).Any(item => item.Name == destinationName))
                throw new IOException($"Remote path already exists: {destination}");
            if (entry.IsDirectory && !entry.IsSymbolicLink &&
                destination.StartsWith(source + "/", StringComparison.Ordinal))
            {
                throw new IOException("A remote directory cannot be moved inside itself.");
            }

            entry.MoveTo(destination);
        }, ct);

    /// <summary>
    /// SSH.NET resolves links in a path before it deletes or renames, so DeleteFile and RenameFile
    /// on a link change the file it points to. An entry read from its folder keeps its own path.
    /// </summary>
    private static ISftpFile FindEntry(SftpClient client, string path)
    {
        var name = RemotePath.GetName(path);
        return client.ListDirectory(RemotePath.GetDirectory(path)).FirstOrDefault(item => item.Name == name)
            ?? throw new FileNotFoundException($"Remote path does not exist: {path}", path);
    }

    private static string NormalizeRemoteMovePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = RemotePath.Normalize(path);
        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
            ValidateRemotePathSegment(segment);
        return normalized;
    }

    public Task DeleteFileAsync(string path, CancellationToken ct = default)
        => SerializedAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            var entry = FindEntry(Client, RemotePath.Normalize(path));
            if (entry.IsDirectory && !entry.IsSymbolicLink)
                throw new IOException($"Remote path is a directory: {path}");
            entry.Delete();
        }, ct);

    public Task DeleteDirectoryAsync(string path, CancellationToken ct = default)
        => SerializedAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            var entry = FindEntry(Client, RemotePath.Normalize(path));
            if (!entry.IsDirectory || entry.IsSymbolicLink)
                throw new IOException($"Remote path is not a directory: {path}");
            entry.Delete();
        }, ct);

    public Task CreateDirectoryAsync(string path, CancellationToken ct = default)
        => SerializedAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            var client = Client;
            if (client.Exists(path))
                throw new IOException($"Remote path already exists: {path}");
            client.CreateDirectory(path);
        }, ct);

    /// <summary>
    /// Waits for the current SFTP operation to leave the shared client, then runs the
    /// supplied transport shutdown while holding the same exclusivity gate. Operations
    /// queued behind shutdown will observe the cleared/disconnected client afterwards.
    /// </summary>
    public async Task ShutdownAsync(Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(shutdown);
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _browseLifetime.CancelAsync().ConfigureAwait(false);
            await _workerLifetime.CancelAsync().ConfigureAwait(false);
            for (var i = 0; i < 4; i++) await _workerSlots.WaitAsync().ConfigureAwait(false);
            await _browseGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await Task.Run(() =>
                {
                    try { _browseClient?.Dispose(); }
                    finally { _browseClient = null; shutdown(); }
                }).ConfigureAwait(false);
            }
            finally
            {
                _browseLifetime.Dispose();
                _browseLifetime = new();
                _browseGate.Release();
                lock (_workerLifetimeGate)
                {
                    _workerLifetime.Dispose();
                    _workerLifetime = new();
                }
                _workerSlots.Release(4);
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    // Under _operationGate and before anything is sent, so nothing can run twice.
    private Task EnsureConnectedAsync(CancellationToken ct) =>
        _reconnectAsync is null || _clientProvider() is { IsConnected: true }
            ? Task.CompletedTask : ReconnectForRetryAsync(ct);

    private async Task SerializedAsync(Action operation, CancellationToken ct)
    {
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureConnectedAsync(ct).ConfigureAwait(false);
            await Task.Run(operation, ct).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task<T> SerializedAsync<T>(Func<T> operation, CancellationToken ct)
    {
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureConnectedAsync(ct).ConfigureAwait(false);
            return await Task.Run(operation, ct).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }
}
