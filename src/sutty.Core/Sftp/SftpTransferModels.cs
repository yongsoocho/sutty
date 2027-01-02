namespace sutty.Core.Sftp;

/// <summary>Direction of a resumable SFTP transfer.</summary>
public enum SftpTransferDirection
{
    Upload,
    Download,
}

/// <summary>Current phase reported by the Core transfer engine.</summary>
public enum SftpTransferPhase
{
    Enumerating,
    Preparing,
    Transferring,
    Verifying,
    Retrying,
    Completed,
    // Append to retain the numeric values persisted by earlier queue versions.
    Promoting,
}

/// <summary>
/// Conflict behavior retained with a durable transfer job. <see cref="Ask"/> asks through
/// <see cref="SftpTransferOptions.AskConflict"/> when a name is really taken, and fails without it.
/// </summary>
public enum SftpConflictPolicy
{
    Ask,
    Overwrite,
    Skip,
    Rename,
    NewerOnly,
}

/// <summary>
/// Transfer behavior shared by single-session and multi-session SFTP operations.
/// MaxRetries is the number of retries after the initial attempt.
/// </summary>
public sealed record SftpTransferOptions
{
    public static SftpTransferOptions Default { get; } = new();

    public bool Overwrite { get; init; } = true;
    /// <summary>
    /// A durable per-job conflict policy. Null preserves the legacy <see cref="Overwrite"/>
    /// flag when reading queue files created by earlier Sutty versions.
    /// </summary>
    public SftpConflictPolicy? ConflictPolicy { get; init; }
    /// <summary>
    /// The queued job that runs. Each run of one job passes the same id, so that "keep both" finds
    /// the copies of an interrupted run. Two requests for the same files are two jobs and make two
    /// copies. Not stored: a queued job has its own id.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? JobId { get; init; }
    /// <summary>
    /// Asks what to do about a name that is already taken, for a job that still has
    /// <see cref="SftpConflictPolicy.Ask"/>. Called only for a real conflict. Null as the answer ends
    /// the transfer. Not stored: whoever runs the job sets it.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<SftpConflict, CancellationToken, Task<SftpConflictPolicy?>>? AskConflict { get; init; }
    /// <summary>
    /// Set when the user goes on with an earlier run. Asks whether to copy a file from its beginning, because what
    /// that run left cannot be trusted. The reason is its argument. False ends the transfer. Not stored.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<string, CancellationToken, Task<bool>>? AskRestart { get; init; }
    /// <summary>The earlier run had copied a part of this one file. Not stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ExpectsPartial { get; init; }
    /// <summary>
    /// The user agreed to copy this file from its beginning. A retry of that copy still goes on where it stopped.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool StartsOver { get; init; }
    public bool Resume { get; init; } = true;
    public bool VerifyChecksum { get; init; } = true;
    public bool RetryEnabled { get; init; } = true;
    public int MaxRetries { get; init; } = 3;
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    public static SftpConflictPolicy ParseConflictPolicy(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "overwrite" => SftpConflictPolicy.Overwrite,
            "skip" => SftpConflictPolicy.Skip,
            "rename" => SftpConflictPolicy.Rename,
            "neweronly" => SftpConflictPolicy.NewerOnly,
            _ => SftpConflictPolicy.Ask,
        };

    internal SftpConflictPolicy EffectiveConflictPolicy =>
        ConflictPolicy ?? (Overwrite ? SftpConflictPolicy.Overwrite : SftpConflictPolicy.Ask);

    internal SftpTransferOptions Normalize()
    {
        SftpConflictPolicy? conflictPolicy = ConflictPolicy is { } policy && Enum.IsDefined(policy)
            ? policy
            : null;
        return this with
        {
            ConflictPolicy = conflictPolicy,
            MaxRetries = Math.Clamp(MaxRetries, 0, 10),
            InitialRetryDelay = TimeSpan.FromMilliseconds(Math.Clamp(
                InitialRetryDelay.TotalMilliseconds,
                100,
                30_000)),
        };
    }
}

/// <summary>A name that a transfer needs and that is taken already.</summary>
/// <param name="Server">The server, when one request goes to several.</param>
public sealed record SftpConflict(string SourcePath, string DestinationPath, bool IsDirectory = false, string? Server = null)
{
    public SftpTransferDirection Direction { get; init; }
    public SftpConflictFile? Source { get; init; }
    public SftpConflictFile? Destination { get; init; }

    public string Name => Direction == SftpTransferDirection.Upload
        ? RemotePath.GetName(DestinationPath) : Path.GetFileName(DestinationPath);
    public string Folder => Direction == SftpTransferDirection.Upload
        ? RemotePath.GetDirectory(DestinationPath) : Path.GetDirectoryName(DestinationPath) ?? "";

    // The actual free name is chosen by the transfer engine only after approval.
    public string RenameExample => IsDirectory ? $"{Name} (1)" : SshNetSftpService.NumberedPaths(Name).Skip(1).First();
}

public sealed record SftpConflictFile(long Size, DateTime LastWriteTimeUtc);

public sealed record SftpConflictAnswer(SftpConflictPolicy Policy, bool ApplyToRest);

/// <summary>
/// The decisions of one transfer request. Every conflict is a question of its own unless the user
/// applies an answer to the rest of this request. Nothing carries over to the next request.
/// </summary>
public sealed class SftpConflictAnswers(
    Func<SftpConflict, CancellationToken, Task<SftpConflictAnswer?>> ask, SftpConflictPolicy? always = null)
{
    private readonly SemaphoreSlim _oneQuestion = new(1, 1);
    private SftpConflictPolicy? _rest = always;

    public async Task<SftpConflictPolicy?> DecideAsync(SftpConflict conflict, CancellationToken ct)
    {
        // Several files of the request can meet a conflict at the same time.
        await _oneQuestion.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_rest is { } decided) return decided;
            if (await ask(conflict, ct).ConfigureAwait(false) is not { } answer) return null;
            if (answer.ApplyToRest) _rest = answer.Policy;
            return answer.Policy;
        }
        finally { _oneQuestion.Release(); }
    }
}

/// <summary>Byte-accurate progress for one path, including recursive directory transfers.</summary>
public sealed record SftpTransferProgress(
    SftpTransferDirection Direction,
    SftpTransferPhase Phase,
    string RelativePath,
    long BytesTransferred,
    long TotalBytes,
    int FilesCompleted,
    int TotalFiles,
    int Attempt,
    string? Message = null)
{
    public double Fraction => TotalBytes <= 0
        ? Phase == SftpTransferPhase.Completed ? 1.0 : 0.0
        : Math.Clamp((double)BytesTransferred / TotalBytes, 0.0, 1.0);
}

/// <summary>Successful result of a file or recursive directory transfer.</summary>
public sealed record SftpTransferResult(
    SftpTransferDirection Direction,
    string SourcePath,
    string DestinationPath,
    int FilesTransferred,
    long BytesTransferred,
    long ResumedBytes,
    string? Sha256,
    TimeSpan Duration,
    int FilesSkipped = 0,
    int LinksExcluded = 0);

/// <summary>
/// A bounded, non-destructive preview shown before a remote directory is removed.
/// Symbolic links are counted as leaf entries and are never traversed.
/// </summary>
public sealed record SftpDeletePreview(
    string RootPath,
    int FileCount,
    int DirectoryCount,
    long TotalBytes,
    IReadOnlyList<string> PreviewPaths);

/// <summary>One flattened entry produced while enumerating a remote folder tree.</summary>
public sealed record RemoteTreeEntry(
    Models.RemoteFileEntry Entry,
    string RelativePath,
    int Depth);
