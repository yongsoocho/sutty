using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace sutty.Core.Sftp;

/// <summary>
/// The names that one queued transfer job has chosen under "keep both", and which of them it has
/// finished. A job that was paused or interrupted starts again from its first file and finds its
/// own copies here. Files of another job, or of the user, are never taken for its own, however
/// much they look alike.
/// <para>
/// One small file for each job and server, with one line for each choice, so a folder of many
/// files does not rewrite a growing document. It holds paths, sizes and times only and is removed
/// when the job is complete. A job without an id, and one whose file cannot be written, remembers
/// for as long as it runs; it can then make another copy after a restart, but loses nothing.
/// </para>
/// </summary>
internal sealed class SftpTransferJobRecord : IDisposable
{
    private static readonly TimeSpan Abandoned = TimeSpan.FromDays(30);
    private readonly Dictionary<string, SftpTransferJobEntry> _entries = new(StringComparer.Ordinal);
    private readonly string? _path;
    private StreamWriter? _writer;
    private bool _memoryOnly;

    private SftpTransferJobRecord(string? path) => _path = path;

    public static SftpTransferJobRecord Open(
        string directory,
        string? jobId,
        string scope,
        SftpTransferDirection direction,
        string sourcePath,
        string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(jobId)) return new SftpTransferJobRecord(null);
        var material = string.Join('\n', jobId, scope, direction, sourcePath, destinationPath);
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
        var record = new SftpTransferJobRecord(Path.Combine(directory, name + ".jsonl"));
        record.Read();
        return record;
    }

    /// <summary>The destination this job chose for a source before, or null.</summary>
    public string? Chosen(string source) => _entries.GetValueOrDefault(source)?.Destination;

    /// <summary>
    /// Whether this job has finished exactly this version of the source at the chosen destination.
    /// </summary>
    public bool IsFinished(string source, string destination, long size, long writeTicks) =>
        _entries.GetValueOrDefault(source) is { Finished: true } entry &&
        entry.Destination == destination && entry.Size == size && entry.WriteTicks == writeTicks;

    /// <summary>Notes a destination before anything is written to it.</summary>
    public void Choose(string source, string destination)
    {
        if (Chosen(source) != destination)
            Add(new SftpTransferJobEntry { Source = source, Destination = destination });
    }

    public void Finish(string source, string destination, long size, long writeTicks) =>
        Add(new SftpTransferJobEntry
        {
            Source = source, Destination = destination, Finished = true, Size = size, WriteTicks = writeTicks,
        });

    /// <summary>The whole job is done, so nothing will ask for its choices again.</summary>
    public void Complete()
    {
        Dispose();
        if (_path is null) return;
        try { File.Delete(_path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Harmless: the id of a complete job is not used again. It leaves with the abandoned ones.
            Debug.WriteLine($"Transfer job record was not removed: {error.GetType().Name}");
        }
    }

    public void Dispose()
    {
        _memoryOnly = true;
        try { _writer?.Dispose(); }
        catch (IOException error) { Debug.WriteLine($"Transfer job record was not closed: {error.GetType().Name}"); }
        _writer = null;
    }

    private void Read()
    {
        try
        {
            foreach (var line in File.ReadLines(_path!))
            {
                try
                {
                    if (JsonSerializer.Deserialize(line, SftpTransferJobJsonContext.Default.SftpTransferJobEntry) is
                        { Source.Length: > 0, Destination.Length: > 0 } entry)
                        _entries[entry.Source] = entry;
                }
                catch (JsonException)
                {
                    // The app ended in the middle of this line. What it was about is not proven.
                }
            }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Transfer job record is unreadable: {error.GetType().Name}");
        }
    }

    private void Add(SftpTransferJobEntry entry)
    {
        _entries[entry.Source] = entry;
        if (_path is null || _memoryOnly) return;
        try
        {
            _writer ??= OpenWriter(_path);
            _writer.WriteLine(JsonSerializer.Serialize(entry, SftpTransferJobJsonContext.Default.SftpTransferJobEntry));
            _writer.Flush();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The transfer itself is fine. Only a restart would copy these files once more.
            Debug.WriteLine($"Transfer job record is not kept: {error.GetType().Name}");
            Dispose();
        }
    }

    private static StreamWriter OpenWriter(string path)
    {
        var directory = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Jobs that were removed from the list, or never resumed, leave their record behind.
        foreach (var file in directory.EnumerateFiles("*.jsonl"))
        {
            try { if (DateTime.UtcNow - file.LastWriteTimeUtc > Abandoned && file.FullName != path) file.Delete(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        // An interrupted last line must not swallow the next one.
        if (writer.BaseStream.Length > 0) writer.WriteLine();
        return writer;
    }
}

internal sealed record SftpTransferJobEntry
{
    public string Source { get; init; } = "";
    public string Destination { get; init; } = "";
    public bool Finished { get; init; }
    public long Size { get; init; }
    public long WriteTicks { get; init; }
}

[JsonSerializable(typeof(SftpTransferJobEntry))]
internal sealed partial class SftpTransferJobJsonContext : JsonSerializerContext;
