using sutty.Core.Sftp;

/// <summary>The names a job chooses, and what it remembers about them, without a server.</summary>
internal static class TransferJobRecordSelfTests
{
    public static void Run(string scratch)
    {
        var folder = Path.Combine(scratch, "job-records");
        SftpTransferJobRecord Open(string? job = "job", string scope = "server", string source = "/src") =>
            SftpTransferJobRecord.Open(folder, job, scope, SftpTransferDirection.Download, source, @"C:\target");

        // A restart of the same job knows its choices. Nobody else does.
        using (var record = Open())
        {
            record.Choose("a", "a (1)");
            record.Choose("a", "a (1)");
            record.Finish("a", "a (1)", 5, 100);
            record.Choose("b", "b (1)");
        }
        Check(File.ReadAllLines(Directory.GetFiles(folder).Single()).Length == 3, "an unchanged choice is written once");
        using (var record = Open())
        {
            Check(record.Chosen("a") == "a (1)" && record.IsFinished("a", "a (1)", 5, 100), "a finished file is remembered");
            Check(!record.IsFinished("a", "a (1)", 6, 100) && !record.IsFinished("a", "a (1)", 5, 101) &&
                  !record.IsFinished("a", "a", 5, 100), "another version of the source or another copy is not finished");
            Check(record.Chosen("b") == "b (1)" && !record.IsFinished("b", "b (1)", 0, 0), "a chosen name is not a finished file");
            Check(record.Chosen("A") is null, "names of the server that differ in case are different");
        }
        foreach (var other in new[] { Open("job-2"), Open(scope: "server-2"), Open(source: "/other"), Open(job: null), Open(job: " ") })
            using (other) Check(other.Chosen("a") is null, "another job, server or folder starts with nothing");

        // The app ended in the middle of a line. The rest still counts, and new lines stay readable.
        var file = Directory.GetFiles(folder).Single();
        File.AppendAllText(file, "{\"Source\":\"c\",\"Dest");
        using (var record = Open())
        {
            Check(record.Chosen("a") == "a (1)" && record.Chosen("c") is null, "a torn line is ignored");
            record.Finish("d", "d (1)", 1, 1);
        }
        using (var record = Open())
        {
            Check(record.IsFinished("d", "d (1)", 1, 1), "a line after a torn one is readable");
            record.Complete();
        }
        Check(Directory.GetFiles(folder).Length == 0, "a complete job leaves nothing behind");

        // Abandoned records leave some day, recent ones of other jobs do not.
        using (var old = Open("old")) old.Choose("a", "b");
        File.SetLastWriteTimeUtc(Directory.GetFiles(folder).Single(), DateTime.UtcNow.AddDays(-31));
        using (var recent = Open("recent")) recent.Choose("a", "b");
        using (var next = Open("next")) next.Choose("a", "b");
        using (var old = Open("old")) Check(old.Chosen("a") is null, "an abandoned record is removed");
        using (var recent = Open("recent")) Check(recent.Chosen("a") == "b", "a recent record of another job stays");

        // Without a job, or without a file that can be written, a job still remembers while it runs.
        File.WriteAllText(Path.Combine(scratch, "not-a-folder"), "");
        foreach (var record in new[]
                 {
                     Open(job: null),
                     SftpTransferJobRecord.Open(Path.Combine(scratch, "not-a-folder"), "job", "s", SftpTransferDirection.Upload, "a", "b"),
                 })
            using (record)
            {
                record.Choose("a", "a (1)");
                record.Finish("a", "a (1)", 1, 1);
                Check(record.IsFinished("a", "a (1)", 1, 1), "a run remembers its own choices");
                record.Complete();
            }

        VerifyNames(Path.Combine(scratch, "names"), folder);
        Console.WriteLine("Transfer job record and local folder name self-tests passed.");
    }

    private static void VerifyNames(string root, string records)
    {
        Directory.CreateDirectory(Path.Combine(root, "dir (1)"));
        Directory.CreateDirectory(Path.Combine(root, "DIR (3)"));
        string[] entries = ["Dir", "Dir/x", "dir", "dir/X", "dir/x", "dir/x (1)", "dir (2)", "dir/sub", "dir/SUB", "Dir/sub"];
        SftpTransferJobRecord Record() =>
            SftpTransferJobRecord.Open(records, "names", "s", SftpTransferDirection.Download, "/", root);
        string Local(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        string[] Names(SftpTransferJobRecord record)
        {
            var names = new LocalDownloadNames(root, entries, record);
            var result = new List<string>();
            foreach (var name in new[] { "Dir", "Dir/sub", "dir", "dir/sub", "dir/SUB", "dir (2)" }) result.Add(Local(names.AddFolder(name)));
            foreach (var name in new[] { "Dir/x", "dir/X", "dir/x", "dir/x (1)" })
            {
                var (own, taken) = names.AddFile(name);
                result.Add(Local(taken ? names.Next(name, own) : own));
            }
            return [.. result];
        }

        string[] expected =
            ["Dir", "Dir/sub", "dir (4)", "dir (4)/sub", "dir (4)/SUB (1)", "dir (2)", "Dir/x", "dir (4)/X", "dir (4)/x (2)", "dir (4)/x (1)"];
        using (var record = Record())
        {
            var found = Names(record);
            Check(found.SequenceEqual(expected), $"each entry has a name of its own, found {string.Join(", ", found)}");
            Check(found.Distinct(StringComparer.OrdinalIgnoreCase).Count() == found.Length, "no two entries share a name on Windows");
        }
        // Resumed: the folder of this job is there now and is used again. For another job it is taken.
        Directory.CreateDirectory(Path.Combine(root, "dir (4)"));
        using (var record = Record())
        {
            Check(Names(record).Take(6).SequenceEqual(expected.Take(6)), "the same job finds its folder again");
            record.Complete();
        }
        using (var record = Record()) Check(Names(record)[2] == "dir (5)", "another job never fills that folder");

        // A record is only a file. It cannot lead a download out of its folder.
        using (var record = Record())
        {
            record.Choose("dir", Path.Combine(root, "..", "elsewhere"));
            Check(Names(record)[2] == "dir (5)", "a name that this job cannot have chosen is ignored");
            record.Complete();
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Transfer job record self-test failed: " + message);
    }
}
