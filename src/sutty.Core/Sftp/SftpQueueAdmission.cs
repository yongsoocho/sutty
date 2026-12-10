namespace sutty.Core.Sftp;

/// <summary>FIFO admission for persistent Files jobs, shared by all panels and hosts.</summary>
public sealed class SftpQueueAdmission(string directory)
{
    public static SftpQueueAdmission Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sutty"));

    private readonly SemaphoreSlim _entry = new(1, 1);
    private readonly List<Lease> _active = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FileStream? _owner;

    public async Task<IDisposable> EnterAsync(SftpQueuedJob job, int limit, CancellationToken ct)
    {
        var download = job.Direction == SftpTransferDirection.Download;
        var local = Path.TrimEndingDirectorySeparator(Path.GetFullPath(download ? job.DestinationPath : job.SourcePath))
            .Replace(Path.DirectorySeparatorChar, '/');
        var remote = RemotePath.Normalize(download ? job.SourcePath : job.DestinationPath);
        var lease = new Lease(this, local, remote, download,
            job.Options.EffectiveConflictPolicy == SftpConflictPolicy.Rename ||
            job.DestinationPath.Contains(".sutty-", StringComparison.OrdinalIgnoreCase) ||
            job.SourcePath.Contains(".sutty-", StringComparison.OrdinalIgnoreCase));
        await _entry.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                Task? wait = null;
                lock (_active)
                {
                    if (_active.Count >= Math.Clamp(limit, 1, 4) || _active.Any(lease.Conflicts))
                        wait = _changed.Task;
                    else if (_owner != null || TryOwnQueue())
                    {
                        _active.Add(lease);
                        return lease;
                    }
                }
                if (wait != null) await wait.WaitAsync(ct).ConfigureAwait(false);
                else await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
        finally { _entry.Release(); }
    }

    private bool TryOwnQueue()
    {
        Directory.CreateDirectory(directory);
        try
        {
            _owner = new FileStream(Path.Combine(directory, "files-workers.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 or 11) { return false; }
    }

    private sealed record Lease(SftpQueueAdmission Owner, string Local, string Remote, bool Download, bool Exclusive) : IDisposable
    {
        public bool Conflicts(Lease other) => Exclusive || other.Exclusive ||
            ((Download || other.Download) && Overlaps(Local, other.Local)) ||
            ((!Download || !other.Download) && Overlaps(Remote, other.Remote));

        private static bool Overlaps(string left, string right) =>
            left.Equals(right, StringComparison.OrdinalIgnoreCase) ||
            left.StartsWith(right.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase) ||
            right.StartsWith(left.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);

        public void Dispose()
        {
            lock (Owner._active)
            {
                var index = Owner._active.FindIndex(lease => ReferenceEquals(lease, this));
                if (index < 0) return;
                Owner._active.RemoveAt(index);
                if (Owner._active.Count == 0)
                {
                    Owner._owner?.Dispose();
                    Owner._owner = null;
                }
                Owner._changed.TrySetResult();
                Owner._changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }
}
