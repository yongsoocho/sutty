using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using sutty.Core.Terminal;

/// <summary>
/// Closing a local tab ends the shell that Sutty started. A program with a window of its own that the
/// user started from it is none of Sutty's business. With the real programs of Windows.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class LocalProgramSelfTests
{
    public static async Task RunAsync()
    {
        await VerifyTabCloseAsync();
        await VerifyHostKilledAsync();
        await VerifyHandlesAsync();
        Console.WriteLine("Programs started from a local tab self-tests passed.");
    }

    private static async Task VerifyTabCloseAsync()
    {
        Console.WriteLine("Verifying a closed local tab...");
        using var started = new Started();
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt);
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        var shell = await started.WaitForAsync("cmd");
        await SendAsync(terminal, "start winver.exe");
        var window = await started.WaitForAsync("winver");
        // Only a program that has joined the console is told that it closes. A new process has not yet.
        var output = new StringBuilder();
        var replied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.TerminalDataReceived += (_, args) =>
        {
            output.Append(Encoding.ASCII.GetString(args.Data.Span));
            if (output.ToString().Contains("TTL=", StringComparison.Ordinal)) replied.TrySetResult();
        };
        await SendAsync(terminal, "ping.exe -n 90 127.0.0.1");
        var command = await started.WaitForAsync("PING");
        await replied.Task.WaitAsync(TimeSpan.FromSeconds(20));

        var closing = Stopwatch.StartNew();
        await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert(closing.Elapsed < TimeSpan.FromSeconds(10), $"closing stays within the limit of the window ({closing.Elapsed})");
        Assert(shell.WaitForExit(5_000), "the shell ends with its tab");
        Assert(command.WaitForExit(5_000), "a command in the console ends with it");
        await Task.Delay(1_000);
        Assert(!window.HasExited, "a program with its own window is left alone");
    }

    // The app itself is killed. Its shell must not stay behind without a terminal. The host reports the
    // first prompt: Windows does not end a shell whose app dies before it has joined the console, a few
    // milliseconds after it was created.
    private static async Task VerifyHostKilledAsync()
    {
        Console.WriteLine("Verifying a local tab whose app is killed...");
        using var started = new Started();
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet") start.ArgumentList.Add(typeof(LocalProgramSelfTests).Assembly.Location);
        start.ArgumentList.Add("--local-program-host");
        using var host = Process.Start(start)!;
        var shell = await started.WaitForAsync("cmd");
        try
        {
            var report = await host.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Assert(report == HostReady, "the shell of the app shows its prompt");
        }
        finally { host.Kill(); }
        Assert(shell.WaitForExit(10_000), "the shell ends when the app is killed");
    }

    private const string HostReady = "local shell ready";

    public static async Task HostAsync()
    {
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt);
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        // The prompt names the folder, so the shell has joined its console and written to it.
        while (terminal.WorkingDirectory.Length == 0) await Task.Delay(20);
        Console.WriteLine(HostReady);
        await Task.Delay(Timeout.Infinite);
    }

    private static async Task VerifyHandlesAsync()
    {
        Console.WriteLine("Verifying native handles over repeated local tabs...");
        async Task<int> CyclesAsync(int count)
        {
            for (var cycle = 0; cycle < count; cycle++)
            {
                var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt);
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
        // A pipe, process or console handle lost in each cycle would add 20 or more.
        Assert(after - before < 20, $"closed tabs give their handles back ({before} to {after})");
    }

    private static Task SendAsync(WindowsConPtyTerminal terminal, string command) =>
        terminal.SendTerminalInputAsync(Encoding.UTF8.GetBytes(command + "\r"));

    /// <summary>Finds the processes that appear during one check, and ends them afterwards.</summary>
    private sealed class Started : IDisposable
    {
        private readonly HashSet<int> _before = Process.GetProcesses().Select(process => { using (process) return process.Id; }).ToHashSet();
        private readonly List<Process> _found = [];

        public async Task<Process> WaitForAsync(string name)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (Process.GetProcessesByName(name).FirstOrDefault(process => !_before.Contains(process.Id)) is { } found)
                {
                    _before.Add(found.Id);
                    _ = found.SafeHandle; // Keeps the number from being used again.
                    _found.Add(found);
                    return found;
                }
                await Task.Delay(100);
            }
            throw new InvalidOperationException($"Local program self-test failed: {name} starts");
        }

        public void Dispose()
        {
            foreach (var process in _found)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                process.Dispose();
            }
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Local program self-test failed: " + message);
    }
}
