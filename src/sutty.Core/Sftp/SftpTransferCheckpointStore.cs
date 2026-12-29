using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace sutty.Core.Sftp;

/// <summary>
/// Non-secret restart checkpoints for resumable transfers. The document is replaced
/// atomically and contains paths, sizes and offsets only; credentials are never stored.
/// Every Sutty process of a user shares one document, so each change reads and replaces it
/// under a lock file.
/// </summary>
public sealed class SftpTransferCheckpointStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _lockPath;
    // Records of finished transfers that could not be removed while the document was busy.
    // The next change of the document removes them. Records compare by value, time of the save
    // included, and saves are made one at a time under the lock file.
    private readonly HashSet<SftpTransferCheckpoint> _finished = [];

    public static SftpTransferCheckpointStore Default { get; } = new();

    public SftpTransferCheckpointStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "sutty",
            "sftp-transfer-checkpoints.json");
        _lockPath = _path + ".lock";
    }

    /// <summary>
    /// Holds one partial file while it is written. Another app instance that starts the same transfer
    /// is refused instead of writing into the same file. The system releases it if the app ends.
    /// </summary>
    internal IDisposable ClaimStagedFile(string id)
    {
        var directory = Path.ChangeExtension(_path, null) + "-active";
        Directory.CreateDirectory(directory);
        try
        {
            return new FileStream(Path.Combine(directory, id + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        // Sharing or lock violation on Windows, EAGAIN on Unix. Anything else is a real storage problem.
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33 or 11) { throw new SftpTransferBusyException(error); }
        // A file that is just being deleted on close.
        catch (UnauthorizedAccessException error) { throw new SftpTransferBusyException(error); }
    }

    /// <summary>Where <see cref="SftpTransferJobRecord"/> keeps its files, next to this document.</summary>
    internal string JobRecordDirectory => Path.ChangeExtension(_path, null) + "-jobs";

    public SftpTransferCheckpoint? Load(string id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return null;
            using var documentLock = AcquireDocumentLock(cancellationToken);
            return ReadDocument().Items.FirstOrDefault(item => item.Id == id);
        }
    }

    /// <summary>Saves the checkpoint and returns the record as it was written.</summary>
    public SftpTransferCheckpoint Save(SftpTransferCheckpoint checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        lock (_gate)
        {
            using var documentLock = AcquireDocumentLock(cancellationToken);
            var document = ReadDocument();
            RemoveFinished(document);
            document.Items.RemoveAll(item => item.Id == checkpoint.Id);
            var saved = checkpoint with { UpdatedAtUtc = DateTimeOffset.UtcNow };
            document.Items.Add(saved);
            WriteDocument(document);
            _finished.Clear();
            return saved;
        }
    }

    /// <summary>Removes whatever checkpoint has this id, for a transfer that starts over.</summary>
    public void Delete(string id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return;
            using var documentLock = AcquireDocumentLock(cancellationToken);
            var document = ReadDocument();
            if (document.Items.RemoveAll(item => item.Id == id) + RemoveFinished(document) > 0)
                WriteDocument(document);
            _finished.Clear();
        }
    }

    /// <summary>
    /// Removes the checkpoint of a transfer that is over: the record that transfer last read or
    /// saved, which it passes here, and no other. A record saved under the same id since, by
    /// another process or by another transfer in this one, stays. A busy document or a
    /// cancellation must not change what the transfer reports, so neither is thrown; the record
    /// then leaves with the next change. Until then it is harmless: a transfer resumes only
    /// while its partial file exists.
    /// </summary>
    public bool TryDelete(SftpTransferCheckpoint? own, CancellationToken cancellationToken = default)
    {
        if (own is null) return true;
        lock (_gate)
        {
            _finished.Add(own);
            try
            {
                if (File.Exists(_path))
                {
                    using var documentLock = AcquireDocumentLock(cancellationToken);
                    var document = ReadDocument();
                    if (RemoveFinished(document) > 0) WriteDocument(document);
                }
                _finished.Clear();
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                return false;
            }
        }
    }

    private int RemoveFinished(SftpTransferCheckpointDocument document) =>
        _finished.Count == 0 ? 0 : document.Items.RemoveAll(_finished.Contains);

    public static string CreateId(
        string scope,
        SftpTransferDirection direction,
        string sourcePath,
        string destinationPath)
    {
        var material = string.Join('\n', scope, direction, sourcePath, destinationPath);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
    }

    private FileStream AcquireDocumentLock(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_lockPath)!);
        var wait = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (IOException error)
            {
                // A free document is changed even after a cancellation; only the waiting ends.
                cancellationToken.ThrowIfCancellationRequested();
                if (wait.Elapsed >= TimeSpan.FromSeconds(5))
                    throw new IOException("The transfer checkpoints are busy in another process.", error);
                Thread.Sleep(10);
            }
        }
    }

    private SftpTransferCheckpointDocument ReadDocument()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return JsonSerializer.Deserialize(
                           File.ReadAllText(_path),
                           SftpCheckpointJsonContext.Default.SftpTransferCheckpointDocument)
                       ?? new SftpTransferCheckpointDocument();
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
            {
                // A missing or corrupt document holds nothing to resume and must not block a transfer.
                return new SftpTransferCheckpointDocument();
            }
            catch (IOException) when (attempt < 4)
            {
                // Another program, such as a backup, may hold the file for a moment. If it stays
                // unreadable, fail: an empty document would replace the checkpoints of every transfer.
                Thread.Sleep(25 << attempt);
            }
        }
    }

    private void WriteDocument(SftpTransferCheckpointDocument document)
    {
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.Serialize(
                document,
                SftpCheckpointJsonContext.Default.SftpTransferCheckpointDocument);
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       16 * 1024,
                       FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            Storage.AtomicSnapshot.Publish(temporaryPath, _path);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
        }
    }
}

public sealed record SftpTransferCheckpoint
{
    public string Id { get; init; } = "";
    public string Scope { get; init; } = "";
    public SftpTransferDirection Direction { get; init; }
    public string SourcePath { get; init; } = "";
    public string DestinationPath { get; init; } = "";
    public string PartialPath { get; init; } = "";
    public long TotalBytes { get; init; }
    public long TransferredBytes { get; init; }
    public long SourceLastWriteUtcTicks { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class SftpTransferCheckpointDocument
{
    public List<SftpTransferCheckpoint> Items { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SftpTransferCheckpointDocument))]
internal sealed partial class SftpCheckpointJsonContext : JsonSerializerContext;
