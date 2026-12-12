using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.UI.Services;

internal static class LoopbackPageTests
{
    private sealed record Slot(SshNetSession Session) { public bool Selected { get; set; } }

    internal static async Task RunAsync(string scratch)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = deadline.Token;
        var sessions = Enumerable.Range(0, 16).Select(i => LoopbackTransferTests.CreateSession(i % 2 != 0)).ToArray();
        var pages = new MultiSessionSelectionState<SshNetSession, Slot>(s => new Slot(s),
            slot => slot.Session, slot => slot.Selected, (slot, selected) => slot.Selected = selected,
            slot => slot.Session.State == SessionState.Connected);
        try
        {
            await Task.WhenAll(sessions.Select(s => s.ConnectAsync(ct)));
            pages.SetSessions(sessions);
            var visited = new HashSet<Guid>();
            for (var page = 0; page < 2; page++)
            {
                if (page > 0) pages.MovePage(1);
                if (pages.GetSelectedSlots().Count != 0) throw new InvalidOperationException("Page opened with targets selected.");
                pages.SelectEligibleOnPage();
                var targets = pages.GetSelectedSlots().Select(slot => slot.Session).ToArray();
                if (!targets.SequenceEqual(sessions.Skip(page * 9).Take(9))) throw new InvalidOperationException("Wrong page targets.");
                foreach (var target in targets)
                    if (!visited.Add(target.Id)) throw new InvalidOperationException("A target ran twice.");
                await Task.WhenAll(targets.Select(async target =>
                {
                    var result = await target.ExecuteCommandAsync("sutty-test-endpoint", ct);
                    if (!result.Succeeded || result.StandardOutput.Trim() != "destination") throw new IOException("Wrong command result.");
                    var name = "page-" + target.Id.ToString("N");
                    var source = Path.Combine(scratch, name);
                    await File.WriteAllTextAsync(source, name, ct);
                    await target.Sftp.UploadPathAsync(source, "/" + name, SftpTransferOptions.Default, ct: ct);
                    var copy = source + ".returned";
                    await target.Sftp.DownloadPathAsync("/" + name, copy, SftpTransferOptions.Default, ct: ct);
                    if (await File.ReadAllTextAsync(copy, ct) != name) throw new IOException("Wrong transfer result.");
                }));
            }
            Console.WriteLine("Verified page-scoped command and file round trips on 16 simultaneous SSH sessions (9 + 7).");
        }
        finally { await Task.WhenAll(sessions.Select(s => s.DisconnectAsync())); }
    }
}
