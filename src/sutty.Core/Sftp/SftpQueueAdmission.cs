namespace sutty.Core.Sftp;

/// <summary>
/// FIFO admission for persistent Files jobs, shared by all panels and hosts of this app instance.
/// Another instance runs its own queue. One job still runs only once: its target lease and the claim
/// on its partial file hold across instances.
/// </summary>
public sealed class SftpQueueAdmission
{
    public static SftpQueueAdmission Default { get; } = new();

    private readonly SemaphoreSlim _entry = new(1, 1);
    private readonly List<Lease> _active = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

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
                Task wait;
                lock (_active)
                {
                    if (_active.Count < Math.Clamp(limit, 1, 4) && !_active.Any(lease.Conflicts))
                    {
                        _active.Add(lease);
                        return lease;
                    }
                    wait = _changed.Task;
                }
                await wait.WaitAsync(ct).ConfigureAwait(false);
            }
        }
        finally { _entry.Release(); }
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
                Owner._changed.TrySetResult();
                Owner._changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }
}
