using sutty.Core.Sftp;
using System.Diagnostics;

/// <summary>Checkpoints of unrelated transfers survive other processes and a briefly locked file.</summary>
internal static class CheckpointStoreSelfTests
{
    private const int Count = 25;

    public static async Task RunAsync(string scratch)
    {
        await KeepsRecordsOfConcurrentProcessesAsync(Path.Combine(scratch, "shared-checkpoints.json"));
        await KeepsRecordsOfLockedFileAsync(Path.Combine(scratch, "locked-checkpoints.json"));
        RemovesFinishedRecordsLater(Path.Combine(scratch, "busy-checkpoints.json"));
        await KeepsRecordOfTransferStartedAgainAsync(Path.Combine(scratch, "restarted-checkpoints.json"));

        var damaged = Path.Combine(scratch, "damaged-checkpoints.json");
        File.WriteAllText(damaged, "{broken");
        var store = new SftpTransferCheckpointStore(damaged);
        Assert(store.Load("any") is null, "a damaged document is treated as empty");
        Save(store, "fresh");
        Assert(store.Load("fresh") is not null, "a damaged document does not block a new transfer");
        Console.WriteLine("Checkpoint concurrency, locked file and damaged file self-tests passed.");
    }

    public static void RunWriter(string path, string prefix)
    {
        // Both writers wait until the parent has started them.
        while (!File.Exists(path + ".go")) Thread.Sleep(1);
        var store = new SftpTransferCheckpointStore(path);
        for (var index = 0; index < Count; index++) Save(store, prefix + index);
    }

    private static async Task KeepsRecordsOfConcurrentProcessesAsync(string path)
    {
        var store = new SftpTransferCheckpointStore(path);
        Save(store, "existing");
        var writers = new[] { "a", "b" }.Select(prefix =>
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            // "dotnet test.dll" needs the assembly as its first argument.
            if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet")
                start.ArgumentList.Add(typeof(CheckpointStoreSelfTests).Assembly.Location);
            foreach (var argument in new[] { "--checkpoint-writer", path, prefix }) start.ArgumentList.Add(argument);
            return Process.Start(start)!;
        }).ToArray();
        try
        {
            File.WriteAllText(path + ".go", "");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            foreach (var writer in writers) await writer.WaitForExitAsync(timeout.Token);
            Assert(writers.All(writer => writer.ExitCode == 0), "both checkpoint writers succeed");
        }
        finally
        {
            foreach (var writer in writers)
            {
                if (!writer.HasExited) writer.Kill();
                writer.Dispose();
            }
        }
        var kept = new[] { "a", "b" }.Sum(prefix =>
            Enumerable.Range(0, Count).Count(index => store.Load(prefix + index) is not null));
        Assert(kept == 2 * Count, $"all checkpoints of both processes are kept, found {kept}");
        Assert(store.Load("existing") is not null, "an older checkpoint is kept");
    }

    // A transfer that is over removes its checkpoint without failing when another process has
    // the document, and the record leaves with the next change.
    private static void RemovesFinishedRecordsLater(string path)
    {
        var store = new SftpTransferCheckpointStore(path);
        // Read with another store, as another process would: a read marks a record as the reader's.
        var reader = new SftpTransferCheckpointStore(path);
        foreach (var id in new[] { "finished", "started-again", "other" }) Save(store, id);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using (HoldLock(path))
        {
            var wait = Stopwatch.StartNew();
            Assert(!store.TryDelete("started-again", cancelled.Token) && wait.Elapsed < TimeSpan.FromSeconds(2),
                "a cancelled transfer does not wait for a busy document");
            Assert(!store.TryDelete("finished"), "a busy document is reported without an error");
        }
        Assert(reader.Load("finished") is not null && reader.Load("started-again") is not null && reader.Load("other") is not null,
            "a busy document keeps every checkpoint");

        // Another process starts the second transfer again before this one changes the document.
        Save(new SftpTransferCheckpointStore(path), "started-again");
        Save(store, "next");
        Assert(reader.Load("finished") is null, "the finished checkpoint leaves with the next change");
        Assert(reader.Load("started-again") is not null && reader.Load("other") is not null && reader.Load("next") is not null,
            "a transfer started again and other transfers keep their checkpoints");
        Assert(store.TryDelete("other", cancelled.Token) && reader.Load("other") is null,
            "a free document is changed at once, also after a cancellation");
        Assert(store.TryDelete("never-saved") && reader.Load("next") is not null, "a transfer without a checkpoint removes nothing");
    }

    // The same transfer starts again in another process, which saves its own checkpoint under
    // the same id. The transfer that is over here must leave that record alone, whenever it is saved.
    private static async Task KeepsRecordOfTransferStartedAgainAsync(string path)
    {
        var store = new SftpTransferCheckpointStore(path);
        var other = new SftpTransferCheckpointStore(path);
        var reader = new SftpTransferCheckpointStore(path);

        Save(store, "before");
        Save(other, "before", transferred: 75);
        Assert(store.TryDelete("before") && reader.Load("before") is { TransferredBytes: 75 },
            "a record saved by another process before the removal is kept");

        // The other process saves while this one waits for the document. It holds the lock
        // while it replaces the document, as a save does.
        Save(store, "waiting");
        var prepared = Path.Combine(Path.GetDirectoryName(path)!, "prepared-" + Path.GetFileName(path));
        var writer = new SftpTransferCheckpointStore(prepared);
        Save(writer, "before", transferred: 75);
        Save(writer, "waiting", transferred: 75);
        using var cancel = new CancellationTokenSource();
        Task<bool> removal;
        using (HoldLock(path))
        {
            removal = Task.Run(() => store.TryDelete("waiting", cancel.Token));
            await Task.Delay(200);
            Assert(!removal.IsCompleted, "the removal waits for the busy document");
            File.Copy(prepared, path, overwrite: true);
            await Task.Delay(50);
            cancel.Cancel();
            Assert(!await removal, "the removal gives up without an error");
        }
        Save(store, "next");
        Assert(reader.Load("waiting") is { TransferredBytes: 75 } && reader.Load("before") is not null && reader.Load("next") is not null,
            "a record saved by another process during the wait is kept after the next change");

        // A wait for the document ends with the cancellation of a transfer that is still running.
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        using (HoldLock(path))
        {
            var wait = Stopwatch.StartNew();
            Assert(Cancelled(() => Save(store, "cancelled", cancellationToken: stop.Token)) &&
                   Cancelled(() => store.Load("next", stop.Token)) && Cancelled(() => store.Delete("next", stop.Token)) &&
                   wait.Elapsed < TimeSpan.FromSeconds(2), "a cancelled transfer stops waiting for the document");
        }
        Assert(reader.Load("cancelled") is null && reader.Load("next") is not null, "a cancelled change leaves the document as it was");

        static bool Cancelled(Action change)
        {
            try { change(); }
            catch (OperationCanceledException) { return true; }
            return false;
        }
    }

    // What another process does for the time of one change.
    private static FileStream HoldLock(string path) =>
        new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private static async Task KeepsRecordsOfLockedFileAsync(string path)
    {
        // Other systems do not stop a reader that ignores the sharing mode.
        if (!OperatingSystem.IsWindows()) return;
        var store = new SftpTransferCheckpointStore(path);
        Save(store, "existing");

        var held = Hold(path);
        var release = Task.Run(async () => { await Task.Delay(60); held.Dispose(); });
        Save(store, "after-wait");
        await release;
        Assert(store.Load("existing") is not null && store.Load("after-wait") is not null,
            "a file locked for a moment keeps its checkpoints");

        using (Hold(path))
        {
            Assert(Refused(() => Save(store, "refused")) && Refused(() => store.Delete("existing")) &&
                   Refused(() => store.Load("existing")), "a file that stays locked is reported");
        }
        Assert(store.Load("existing") is not null && store.Load("refused") is null,
            "a file that stays locked is not replaced");

        static FileStream Hold(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.None);
        static bool Refused(Action change)
        {
            try { change(); }
            catch (IOException) { return true; }
            return false;
        }
    }

    private static void Save(SftpTransferCheckpointStore store, string id, long transferred = 50,
        CancellationToken cancellationToken = default) => store.Save(new SftpTransferCheckpoint
    {
        Id = id, SourcePath = "from-" + id, DestinationPath = "to-" + id, TotalBytes = 100, TransferredBytes = transferred,
    }, cancellationToken);

    private static void Assert(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"Checkpoint self-test failed: {description}.");
    }
}
