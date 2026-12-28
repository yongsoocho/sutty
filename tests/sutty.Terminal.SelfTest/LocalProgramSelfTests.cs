using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using sutty.Core.Terminal;

/// <summary>What happens to programs started from a local tab, with the real programs of Windows.</summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class LocalProgramSelfTests
{
    // A console program that shows a window. It is still tied to its console.
    private const string ConsoleForm =
        "Add-Type -AssemblyName System.Windows.Forms; [void](New-Object System.Windows.Forms.Form).ShowDialog()";

    // Command line, program that appears, and whether it goes on running with the option.
    private static readonly (string Command, string Program, bool Kept)[] Programs =
    [
        ("start winver.exe", "winver", true),
        ("start mshta.exe \"{page}\"", "mshta", true),
        ("", "sort", true), // A hidden helper that the page above starts.
        ($"start /b powershell.exe -NoProfile -Command \"{ConsoleForm}\"", "powershell", false),
        ("start /b ping.exe -n 90 127.0.0.1 >nul", "PING", false), // Inside the terminal.
        ("start /min timeout.exe /t 90", "timeout", false), // In a console window of its own.
        ("start /b wscript.exe //B \"{script}\"", "wscript", false), // In the background, without any window.
    ];

    public static async Task RunAsync()
    {
        foreach (var keep in new[] { true, false }) await VerifyTabCloseAsync(keep);
        await VerifyExitRightAfterStartAsync();
        await VerifyBackgroundOnlyAsync();
        await VerifyHostKilledAsync();
        await VerifyHandlesAsync();
        Console.WriteLine("Programs started from a local tab self-tests passed.");
    }

    private static async Task VerifyTabCloseAsync(bool keep)
    {
        Console.WriteLine($"Verifying programs of a closed local tab (keep: {keep})...");
        await using var started = new Started();
        // The answer changes after the shell has opened, as when the user changes the setting.
        var answer = !keep;
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => answer };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        var shell = await started.WaitForAsync("cmd");
        var running = new List<(Process Process, string Name, bool Kept)>();
        foreach (var (command, program, kept) in Programs)
        {
            if (command.Length > 0)
                await SendAsync(terminal, command.Replace("{script}", started.Script).Replace("{page}", started.Page));
            running.Add((await started.WaitForAsync(program), program, kept));
        }
        await UntilAsync(() => running.Where(item => item.Name is "winver" or "mshta" or "powershell").All(item =>
        {
            item.Process.Refresh();
            return item.Process.MainWindowHandle != 0;
        }), "the windows open");

        answer = keep;
        var closing = Stopwatch.StartNew();
        await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert(closing.Elapsed < TimeSpan.FromSeconds(10), $"closing stays within the limit of the window ({closing.Elapsed})");
        Assert(shell.WaitForExit(5_000), "the shell ends with its tab");
        foreach (var (process, name, kept) in running)
            if (!(keep && kept)) Assert(process.WaitForExit(5_000), $"{name} ends with its tab (keep: {keep})");
        await Task.Delay(1_500);
        foreach (var (process, name, kept) in running)
            if (keep && kept) Assert(!process.HasExited && (name == "sort" || process.Responding), $"{name} goes on running");
    }

    // "editor file.txt", Enter, "exit", Enter. The shell is gone before the window is there.
    private static async Task VerifyExitRightAfterStartAsync()
    {
        Console.WriteLine("Verifying exit right after starting a window program...");
        await using var started = new Started();
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.TerminalStateChanged += (_, state) => { if (state == TerminalState.Closed) closed.TrySetResult(); };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        await terminal.SendTerminalInputAsync(Encoding.UTF8.GetBytes("start winver.exe\rexit\r"));
        var window = await started.WaitForAsync("winver");
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(1_500);
        Assert(!window.HasExited, "a window program that was still starting goes on running");
    }

    // Nothing with a window: the job ends all of it, as without the option.
    private static async Task VerifyBackgroundOnlyAsync()
    {
        Console.WriteLine("Verifying a local tab with background programs only...");
        await using var started = new Started();
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        await SendAsync(terminal, Programs[^1].Command.Replace("{script}", started.Script));
        await SendAsync(terminal, "start /min timeout.exe /t 90");
        var programs = new[] { await started.WaitForAsync("wscript"), await started.WaitForAsync("timeout") };
        await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
        foreach (var program in programs) Assert(program.WaitForExit(5_000), "a background program ends with its tab");
    }

    // The app itself is killed. No shell or command may be left behind then.
    private static async Task VerifyHostKilledAsync()
    {
        Console.WriteLine("Verifying a local tab whose app is killed...");
        await using var started = new Started();
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet") start.ArgumentList.Add(typeof(LocalProgramSelfTests).Assembly.Location);
        start.ArgumentList.Add("--local-program-host");
        using var host = Process.Start(start)!;
        var programs = new[] { await started.WaitForAsync("cmd"), await started.WaitForAsync("PING") };
        host.Kill();
        foreach (var program in programs) Assert(program.WaitForExit(10_000), "nothing is left behind when the app is killed");
    }

    public static async Task HostAsync()
    {
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        await SendAsync(terminal, "start /b ping.exe -n 90 127.0.0.1 >nul");
        await Task.Delay(Timeout.Infinite);
    }

    private static async Task VerifyHandlesAsync()
    {
        Console.WriteLine("Verifying native handles over repeated local tabs...");
        async Task<int> CyclesAsync(int count)
        {
            for (var cycle = 0; cycle < count; cycle++)
            {
                var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
                await terminal.OpenTerminalAsync(new TerminalSize(80, 24));
                await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var self = Process.GetCurrentProcess();
            return self.HandleCount;
        }
        var before = await CyclesAsync(5);
        var after = await CyclesAsync(20);
        // A pipe, process, job or console handle lost in each cycle would add 20 or more.
        Assert(after - before < 20, $"closed tabs give their handles back ({before} to {after})");
    }

    private static Task SendAsync(WindowsConPtyTerminal terminal, string command) =>
        terminal.SendTerminalInputAsync(Encoding.UTF8.GetBytes(command + "\r"));

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (done()) return;
            await Task.Delay(100);
        }
        Assert(false, what);
    }

    /// <summary>Finds the processes that appear during one check, and ends them afterwards.</summary>
    private sealed class Started : IAsyncDisposable
    {
        private readonly HashSet<int> _before = Process.GetProcesses().Select(process => { using (process) return process.Id; }).ToHashSet();
        private readonly List<Process> _found = [];

        public string Script { get; } = Path.Combine(Path.GetTempPath(), $"sutty-wait-{Guid.NewGuid():N}.vbs");

        public string Page { get; } = Path.Combine(Path.GetTempPath(), $"sutty-page-{Guid.NewGuid():N}.hta");

        public Started()
        {
            File.WriteAllText(Script, "WScript.Sleep 90000");
            File.WriteAllText(Page,
                "<html><body>sutty<script language=\"VBScript\">CreateObject(\"WScript.Shell\").Run \"sort.exe\", 0, False</script></body></html>");
        }

        public async Task<Process> WaitForAsync(string name)
        {
            Process? found = null;
            await UntilAsync(() => (found = Process.GetProcessesByName(name).FirstOrDefault(process => !_before.Contains(process.Id))) is not null,
                $"{name} starts");
            _before.Add(found!.Id);
            _ = found.SafeHandle; // Keeps the number from being used again.
            _found.Add(found);
            return found;
        }

        public ValueTask DisposeAsync()
        {
            foreach (var process in _found)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                process.Dispose();
            }
            File.Delete(Script);
            File.Delete(Page);
            return ValueTask.CompletedTask;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Local program self-test failed: " + message);
    }
}
