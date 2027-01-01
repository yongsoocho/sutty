using sutty.Core.Sftp;

/// <summary>
/// Folder jobs that are interrupted, repeated and disturbed, against a real SSH server. Runs with
/// Linux OpenSSH and, for the case rules of Windows, with a loopback server on Windows.
/// </summary>
internal static class FolderJobTests
{
    /// <param name="server">The folder of the server, as this process sees it. It tells Dir from dir.</param>
    /// <param name="remote">The same folder, as SFTP sees it.</param>
    /// <param name="records">Where the store of this session keeps the records of its jobs.</param>
    public static async Task RunAsync(ISftpService sftp, string server, string remote, string local, string records, CancellationToken ct)
    {
        foreach (var (problem, check) in new (string, Func<Place, CancellationToken, Task>)[]
                 {
                     ("folders and files that differ in case", CheckCaseAsync),
                     ("keep both, the same job and another one", CheckKeepBothAsync),
                     ("keep both never takes another file for its own", CheckOthersAsync),
                     ("a name taken before the file was complete", CheckTakenNameAsync),
                     ("only real conflicts are asked", CheckQuestionsAsync),
                     ("nothing starts over unseen", CheckRestartAsync),
                     ("each server of several is asked about its own loss", CheckSeveralRestartAsync),
                     ("links are left out and counted", CheckLinksAsync),
                 })
        {
            await check(new Place(sftp, server, remote, local, records), ct);
            Check(!Directory.Exists(records) || Directory.GetFiles(records).Length == 0, "complete jobs leave no record behind");
            Console.WriteLine($"SFTP folder jobs passed: {problem}.");
        }
    }

    private sealed record Place(ISftpService Sftp, string Server, string Remote, string Local, string Records);

    // Windows has one name for Dir and dir. Both folders arrive, each with its own content only.
    private static async Task CheckCaseAsync(Place place, CancellationToken ct)
    {
        var source = Path.Combine(place.Server, "case");
        foreach (var (name, text) in new[]
                 {
                     ("Dir/a", "1"), ("Dir/same", "2"), ("Dir/sub/x", "3"), ("dir/b", "4"), ("dir/same", "5"), ("dir/sub/y", "6"),
                     ("both/in", "7"), ("Both", "8"), ("Makefile", "upper"), ("makefile", "lower"), ("makefile (1)", "real"),
                 }) Write(source, name, text);
        Check(Tree(source).Length == 11, "the server tells names apart that differ only in case");

        var target = Path.Combine(place.Local, "case");
        Write(target, "dir (1)/mine", "mine");
        Write(target, "makefile (2)", "mine");
        string[] expected =
        [
            "Both (1)=8", "Dir/a=1", "Dir/same=2", "Dir/sub/x=3", "Makefile=upper", "both/in=7", "dir (1)/mine=mine",
            "dir (2)/b=4", "dir (2)/same=5", "dir (2)/sub/y=6", "makefile (1)=real", "makefile (2)=mine", "makefile (3)=lower",
        ];
        var options = SftpTransferOptions.Default with { ConflictPolicy = SftpConflictPolicy.Overwrite, JobId = "case-1" };
        // Interrupted after each number of files, the same job always ends with the same names.
        foreach (var files in new[] { 1, 3, 5, 9, 10 })
            await InterruptAsync(files, (progress, token) => place.Sftp.DownloadPathAsync(place.Remote + "/case", target, options, progress, token), ct);
        var result = await place.Sftp.DownloadPathAsync(place.Remote + "/case", target, options, ct: ct);
        Same(Tree(target), expected, "both folders and both files are kept apart");
        Check(result.FilesTransferred == 11, "every file of the server is counted");

        // Another job may replace what the user agreed to, but none of the numbered names.
        Write(target, "dir (2)/b", "edited");
        await place.Sftp.DownloadPathAsync(place.Remote + "/case", target, options with { JobId = "case-2" }, ct: ct);
        Same(Tree(target),
            [.. expected.Select(item => item == "dir (2)/b=4" ? "dir (2)/b=edited" : item),
                "Both (2)=8", "dir (3)/b=4", "dir (3)/same=5", "dir (3)/sub/y=6", "makefile (4)=lower"],
            "a new job makes numbered names of its own");
    }

    private static async Task CheckKeepBothAsync(Place place, CancellationToken ct)
    {
        foreach (var upload in new[] { true, false })
        foreach (var verify in new[] { true, false })
        {
            var id = $"both-{upload}-{verify}";
            var (run, target) = Prepare(place, id, upload, verify);
            string[] once = ["a (1).txt=new a", "a.txt=old", "b.txt=new b", "c.txt=new c"];
            foreach (var files in new[] { 1, 2, 1 })
                await InterruptAsync(files, (progress, token) => run("job-1", progress, token), ct);
            await run("job-1", null, ct);
            Same(Tree(target), once, $"one job makes one copy, however often it is interrupted ({id})");

            // The job is complete. The same request again is a new one and makes its own copies.
            await run("job-2", null, ct);
            string[] twice = [.. once, "a (2).txt=new a", "b (1).txt=new b", "c (1).txt=new c"];
            Same(Tree(target), twice, $"another job makes copies of its own ({id})");
            await run(null, null, ct);
            Same(Tree(target), [.. twice, "a (3).txt=new a", "b (2).txt=new b", "c (2).txt=new c"],
                $"so does a request without a job ({id})");
        }
    }

    private static async Task CheckOthersAsync(Place place, CancellationToken ct)
    {
        foreach (var upload in new[] { true, false })
        foreach (var verify in new[] { true, false })
        {
            // The user already has a file with the very same name, content, size and time.
            var id = $"others-{upload}-{verify}";
            var (run, target) = Prepare(place, id, upload, verify);
            Write(target, "a.txt", "new a");
            await InterruptAsync(1, (progress, token) => run("job", progress, token), ct);
            // The file that was on its way when the job was paused waits as a partial one.
            Same(Tree(target).Where(item => !item.Contains(".part=")).ToArray(), ["a (1).txt=new a", "a.txt=new a"], $"an equal file of the user is not the copy of this job ({id})");

            // The user edits the finished copy while the job is paused.
            Write(target, "a (1).txt", "edited");
            await run("job", null, ct);
            Same(Tree(target), ["a (1).txt=edited", "a (2).txt=new a", "a.txt=new a", "b.txt=new b", "c.txt=new c"],
                $"an edited copy is kept and sent again beside it ({id})");

            // The finished copy, or its source, changes while the job is paused and keeps its size and
            // time. Only the content tells, so only a job that compares content sends it again.
            foreach (var copy in new[] { true, false })
            {
                var changed = $"{id}-changed-{copy}";
                (run, target) = Prepare(place, changed, upload, verify);
                await InterruptAsync(1, (progress, token) => run("job", progress, token), ct);
                Write(copy ? target : Path.Combine(upload ? place.Local : place.Server, changed), copy ? "a (1).txt" : "a.txt", "new x");
                await run("job", null, ct);
                string[] kept = [copy ? "a (1).txt=new x" : "a (1).txt=new a", "a.txt=old", "b.txt=new b", "c.txt=new c"];
                Same(Tree(target), verify ? [.. kept, copy ? "a (2).txt=new a" : "a (2).txt=new x"] : kept,
                    $"a change that keeps size and time is found when content is compared ({changed})");
            }

            // The app ended after the last step of a file and before the note about it.
            (run, target) = Prepare(place, id + "-note", upload, verify);
            await InterruptAsync(1, (progress, token) => run("job", progress, token), ct);
            var record = Directory.GetFiles(place.Records).Single();
            var notes = File.ReadAllLines(record);
            var finished = Array.FindIndex(notes, note => note.Contains("\"Finished\":true"));
            Check(finished > 0, "the first file is noted as finished");
            File.WriteAllText(record, string.Join('\n', notes[..finished]) + "\n" + notes[finished][..10]);
            await run("job", null, ct);
            Same(Tree(target), verify
                    ? ["a (1).txt=new a", "a.txt=old", "b.txt=new b", "c.txt=new c"]
                    : ["a (1).txt=new a", "a (2).txt=new a", "a.txt=old", "b.txt=new b", "c.txt=new c"],
                $"without the note only the compared content proves the copy ({id})");
        }
    }

    // Another program takes the chosen name while the file is on its way.
    private static async Task CheckTakenNameAsync(Place place, CancellationToken ct)
    {
        foreach (var upload in new[] { true, false })
        foreach (var retry in new[] { true, false })
        {
            var id = $"taken-{upload}-{retry}";
            var (run, target) = Prepare(place, id, upload, verify: true, retry);
            var taken = false;
            var progress = new Inline(item =>
            {
                if (taken || item.Phase != SftpTransferPhase.Promoting) return;
                taken = true;
                Write(target, "a (1).txt", "theirs");
            });
            try { await run("job", progress, ct); Check(retry, "without a retry the job reports the conflict"); }
            catch (IOException) when (!retry) { await run("job", null, ct); }
            Same(Tree(target), ["a (1).txt=theirs", "a (2).txt=new a", "a.txt=old", "b.txt=new b", "c.txt=new c"],
                $"the other file stays, and no partial file is left ({id})");
        }
    }

    private static async Task CheckQuestionsAsync(Place place, CancellationToken ct)
    {
        foreach (var upload in new[] { true, false })
        foreach (var verify in new[] { true, false })
        {
            var id = $"ask-{upload}-{verify}";
            string there = Path.Combine(place.Server, id), here = Path.Combine(place.Local, id);
            var (source, target) = upload ? (here, there) : (there, here);
            foreach (var name in new[] { "a", "b", "c" }) Write(source, name + ".txt", "new " + name);

            var asked = new List<string>();
            Task Run(string job, SftpConflictAnswers answers, IProgress<SftpTransferProgress>? progress = null, CancellationToken token = default)
            {
                var options = SftpTransferOptions.Default with
                {
                    ConflictPolicy = SftpConflictPolicy.Ask, VerifyChecksum = verify, JobId = job, AskConflict = answers.DecideAsync,
                };
                return upload
                    ? place.Sftp.UploadPathAsync(here, $"{place.Remote}/{id}", options, progress, token)
                    : place.Sftp.DownloadPathAsync($"{place.Remote}/{id}", here, options, progress, token);
            }
            SftpConflictAnswers Answer(params SftpConflictAnswer?[] answers)
            {
                asked.Clear();
                var next = new Queue<SftpConflictAnswer?>(answers);
                return new SftpConflictAnswers((conflict, _) =>
                {
                    Check(conflict.Direction == (upload ? SftpTransferDirection.Upload : SftpTransferDirection.Download),
                        $"the conflict identifies the receiving side ({id})");
                    if (!conflict.IsDirectory)
                    {
                        var modified = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                        Check(conflict.Source == new SftpConflictFile(5, modified) &&
                              conflict.Destination == new SftpConflictFile(3, modified),
                            $"the dialog receives the source and existing file sizes and timestamps ({id})");
                    }
                    asked.Add(conflict.IsDirectory ? "folder" : conflict.Name);
                    return Task.FromResult(next.Dequeue());
                });
            }
            static SftpConflictAnswer One(SftpConflictPolicy policy) => new(policy, ApplyToRest: false);
            static SftpConflictAnswer Rest(SftpConflictPolicy policy) => new(policy, ApplyToRest: true);

            await Run("fresh", Answer(), token: ct);
            Check(asked.Count == 0 && Tree(target).Length == 3, $"nothing is asked without a conflict ({id})");

            void Old() { foreach (var name in new[] { "a", "b" }) Write(target, name + ".txt", "old"); File.Delete(Path.Combine(target, "c.txt")); }
            Old();
            await Run("each", Answer(One(SftpConflictPolicy.Overwrite), One(SftpConflictPolicy.Skip), One(SftpConflictPolicy.Overwrite)), token: ct);
            Same([.. asked], ["folder", "a.txt", "b.txt"], $"each conflict is a question of its own ({id})");
            Same(Tree(target), ["a.txt=old", "b.txt=new b", "c.txt=new c"], $"each answer counts for its own file ({id})");

            Old();
            await Run("rest", Answer(Rest(SftpConflictPolicy.Overwrite)), token: ct);
            Check(asked is ["folder"], $"an answer for the rest is not asked again ({id})");
            Same(Tree(target), ["a.txt=new a", "b.txt=new b", "c.txt=new c"], $"it replaces the files that were there ({id})");

            Old();
            await Run("skip", Answer(One(SftpConflictPolicy.Skip)), token: ct);
            Same(Tree(target), ["a.txt=old", "b.txt=old"], $"a skipped folder stays as it was ({id})");

            try { await Run("cancel", Answer([null]), token: ct); throw new InvalidOperationException("A dismissed question must end the transfer."); }
            catch (SftpTransferConflictException) { }
            Same(Tree(target), ["a.txt=old", "b.txt=old"], $"a dismissed question changes nothing ({id})");

            // One new name for the folder, the same after an interruption, and the names inside stay.
            var renamed = Answer(One(SftpConflictPolicy.Rename));
            await InterruptAsync(1, (progress, token) => Run("renamed", renamed, progress, token), ct);
            await Run("renamed", Answer(), token: ct);
            Check(asked.Count == 0, $"a folder that was named before is not asked about again ({id})");
            Same(Tree(target + " (1)"), ["a.txt=new a", "b.txt=new b", "c.txt=new c"], $"the new folder keeps the names inside ({id})");
            Same(Tree(target), ["a.txt=old", "b.txt=old"], $"the folder that was there is untouched ({id})");
            Check(!Directory.Exists(target + " (2)"), $"one job makes one folder ({id})");
            await Run("cancel", Answer(One(SftpConflictPolicy.Skip)), token: ct); // Its record leaves with it.
        }
    }

    // The user goes on with a file whose source or partial file is not what it was.
    private static async Task CheckRestartAsync(Place place, CancellationToken ct)
    {
        foreach (var upload in new[] { true, false })
        foreach (var change in new[] { "source", "partial" })
        {
            var id = $"restart-{upload}-{change}";
            string there = Path.Combine(place.Server, id), here = Path.Combine(place.Local, id);
            var (source, target) = upload ? (here, there) : (there, here);
            var text = new string('x', 6_000_000);
            Write(source, "big", text);
            Directory.CreateDirectory(target);
            var reasons = new List<string>();
            Task<SftpTransferResult> Run(bool? restart, IProgress<SftpTransferProgress>? progress, CancellationToken token)
            {
                var options = SftpTransferOptions.Default with
                {
                    JobId = id,
                    AskRestart = restart is { } answer ? (reason, _) => { reasons.Add(reason); return Task.FromResult(answer); } : null,
                };
                return upload
                    ? place.Sftp.UploadPathAsync(Path.Combine(here, "big"), $"{place.Remote}/{id}/big", options, progress, token)
                    : place.Sftp.DownloadPathAsync($"{place.Remote}/{id}/big", Path.Combine(here, "big"), options, progress, token);
            }
            using (var pause = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                try
                {
                    await Run(null, new Inline(item => { if (item.BytesTransferred >= 1_000_000) pause.Cancel(); }), pause.Token);
                    throw new InvalidOperationException("The file was not interrupted.");
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
            var partial = Directory.GetFiles(target).Single();
            if (change == "partial") File.Delete(partial);
            else
            {
                text = "new content";
                Write(source, "big", text);
            }

            try { await Run(false, null, ct); throw new InvalidOperationException("The transfer must not start over."); }
            catch (SftpTransferUnresumableException) { }
            Check(reasons.Count == 1 && reasons[0].Contains(change == "partial" ? "temporary file is gone" : "source has changed") &&
                  !File.Exists(Path.Combine(target, "big")) && File.Exists(partial) == (change == "source"), $"the user is asked and nothing is lost ({id})");
            var result = await Run(true, null, ct);
            Check(result.ResumedBytes == 0 && reasons.Count == 2 && Directory.GetFiles(target).Length == 1 &&
                  File.ReadAllText(Path.Combine(target, "big")) == text, $"with a yes the file is copied from its beginning ({id})");
            File.Delete(Path.Combine(target, "big"));
            await Run(true, null, ct);
            Check(reasons.Count == 2, $"a file that nobody has begun needs no question ({id})");
        }
    }

    // Record and partial file are both gone. Only what the queue knows of each server tells that something was copied.
    private static async Task CheckSeveralRestartAsync(Place place, CancellationToken ct)
    {
        var coordinator = new MultiSftpTransferCoordinator();
        foreach (var upload in new[] { true, false })
        foreach (var isFolder in new[] { false, true })
        {
            var id = $"several-{upload}-{isFolder}";
            string there = Path.Combine(place.Server, id), here = Path.Combine(place.Local, id);
            var item = isFolder ? "folder" : "file";
            Write(upload ? here : there, isFolder ? "folder/file" : "file", "content");
            Directory.CreateDirectory(there);
            var reasons = new System.Collections.Concurrent.ConcurrentQueue<string>();
            Task<MultiSftpBatchResult> Run(bool answer)
            {
                var options = SftpTransferOptions.Default with
                {
                    JobId = id, AskRestart = (reason, _) => { reasons.Enqueue(reason); return Task.FromResult(answer); },
                };
                MultiSftpTarget[] targets =
                [
                    new("begun", "begun-server", place.Sftp, $"{place.Remote}/{id}/one") { ExpectsPartial = true },
                    new("new", "new-server", place.Sftp, $"{place.Remote}/{id}/two"),
                ];
                return upload
                    ? coordinator.UploadAsync(Path.Combine(here, item), targets, options, ct: ct)
                    : coordinator.DownloadAsync($"{place.Remote}/{id}/{item}", here, targets, options, ct: ct);
            }

            var batch = await Run(false);
            if (isFolder)
            {
                Check(batch.IsSuccessful && reasons.IsEmpty, $"a file of a folder that nobody has begun needs no question ({id})");
                continue;
            }
            Check(batch.Failed.Count == 1 && batch.Failed[0].Target.Id == "begun" && reasons.Count == 1 &&
                  reasons.TryPeek(out var reason) && reason.StartsWith("begun-server\n"), $"only the server that had begun is asked about ({id})");
            Check((await Run(true)).IsSuccessful && reasons.Count == 2, $"with a yes the file is copied from its beginning ({id})");
        }
    }

    private static async Task CheckLinksAsync(Place place, CancellationToken ct)
    {
        // Windows lets only some accounts make links. The rule is the same there.
        if (OperatingSystem.IsWindows()) return;
        string there = Path.Combine(place.Server, "links"), here = Path.Combine(place.Local, "links");
        Write(there, "in/a", "1");
        File.CreateSymbolicLink(Path.Combine(there, "file"), Path.Combine(there, "in/a"));
        Directory.CreateSymbolicLink(Path.Combine(there, "in/folder"), there);
        var down = await place.Sftp.DownloadPathAsync(place.Remote + "/links", here, ct: ct);
        Check(down is { FilesTransferred: 1, LinksExcluded: 2 }, "a download counts the links it leaves out");
        File.CreateSymbolicLink(Path.Combine(here, "own"), Path.Combine(here, "in/a"));
        var up = await place.Sftp.UploadPathAsync(here, place.Remote + "/links-up", ct: ct);
        Check(up is { FilesTransferred: 1, LinksExcluded: 1 }, "so does an upload");
        Same(Tree(Path.Combine(place.Server, "links-up")), ["in/a=1"], "links are not copied");
    }

    private static (Func<string?, IProgress<SftpTransferProgress>?, CancellationToken, Task> Run, string Target) Prepare(
        Place place, string id, bool upload, bool verify, bool retry = true)
    {
        var here = Path.Combine(place.Local, id);
        var there = Path.Combine(place.Server, id);
        var (source, target) = upload ? (here, there) : (there, here);
        foreach (var name in new[] { "a", "b", "c" }) Write(source, name + ".txt", "new " + name);
        Write(target, "a.txt", "old");
        return ((job, progress, token) =>
        {
            var options = SftpTransferOptions.Default with
            {
                ConflictPolicy = SftpConflictPolicy.Rename, VerifyChecksum = verify, JobId = job, RetryEnabled = retry,
                InitialRetryDelay = TimeSpan.FromMilliseconds(100),
            };
            return upload
                ? place.Sftp.UploadPathAsync(here, $"{place.Remote}/{id}", options, progress, token)
                : place.Sftp.DownloadPathAsync($"{place.Remote}/{id}", here, options, progress, token);
        }, target);
    }

    // Ends a job right when the next file begins, as a pause does.
    private static async Task InterruptAsync(
        int files, Func<IProgress<SftpTransferProgress>, CancellationToken, Task> run, CancellationToken ct)
    {
        using var pause = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await run(new Inline(item => { if (item.FilesCompleted >= files) pause.Cancel(); }), pause.Token);
            throw new InvalidOperationException("The job was not interrupted.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    private sealed class Inline(Action<SftpTransferProgress> report) : IProgress<SftpTransferProgress>
    {
        public void Report(SftpTransferProgress value) => report(value);
    }

    // One time for all, so that only the rules under test tell files apart.
    private static void Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc));
    }

    private static string[] Tree(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/') + "=" + File.ReadAllText(path)).ToArray();

    private static void Same(string[] found, string[] expected, string message) =>
        Check(found.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)),
            $"{message}, found {string.Join(", ", found.Order(StringComparer.Ordinal))}");

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SFTP folder job test failed: " + message);
    }
}
