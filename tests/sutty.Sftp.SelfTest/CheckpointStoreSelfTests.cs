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
        foreach (var id in new[] { "finished", "started-again", "other" }) Save(store, id);
        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert(!store.TryDelete("finished") && !store.TryDelete("started-again"),
                "a busy document is reported without an error");
        }
        Assert(store.Load("finished") is not null && store.Load("other") is not null,
            "a busy document keeps every checkpoint");

        // Another process starts the second transfer again before this one changes the document.
        Save(new SftpTransferCheckpointStore(path), "started-again");
        Save(store, "next");
        Assert(store.Load("finished") is null, "the finished checkpoint leaves with the next change");
        Assert(store.Load("started-again") is not null && store.Load("other") is not null && store.Load("next") is not null,
            "a transfer started again and other transfers keep their checkpoints");
        Assert(store.TryDelete("other") && store.Load("other") is null, "a free document is changed at once");
    }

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

    private static void Save(SftpTransferCheckpointStore store, string id) => store.Save(new SftpTransferCheckpoint
    {
        Id = id, SourcePath = "from-" + id, DestinationPath = "to-" + id, TotalBytes = 100, TransferredBytes = 50,
    });

    private static void Assert(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"Checkpoint self-test failed: {description}.");
    }
}
