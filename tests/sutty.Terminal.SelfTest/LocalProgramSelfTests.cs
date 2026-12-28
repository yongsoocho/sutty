using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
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
        ("", "sort", false), // A hidden command that the page above starts,
        ("", "PING", false), // a command in a console of its own,
        ("", "wscript", true), // and a helper without a window, like the renderers of an editor.
        ($"start /b powershell.exe -NoProfile -Command \"{ConsoleForm}\"", "powershell", false),
        ("start /b ping.exe -n 90 127.0.0.1 >nul", "PING", false), // Inside the terminal.
        ("start /min timeout.exe /t 90", "timeout", false), // In a console window of its own.
        ("start /b wscript.exe //B \"{script}\"", "wscript", false), // In the background, without any window.
    ];

    public static async Task RunAsync()
    {
        foreach (var keep in new[] { true, false }) await VerifyTabCloseAsync(keep);
        await VerifyRefusedEndAsync();
        await VerifyRespawningAsync();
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
            if (keep && kept) Assert(!process.HasExited && (name == "wscript" || process.Responding), $"{name} goes on running");
    }

    // One background process cannot be ended one by one. Nothing may be left behind then, so the
    // job ends everything, as without the option.
    private static async Task VerifyRefusedEndAsync()
    {
        Console.WriteLine("Verifying a background program that refuses to be ended...");
        await using var started = new Started();
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        var shell = await started.WaitForAsync("cmd");
        await SendAsync(terminal, "start winver.exe");
        var window = await started.WaitForAsync("winver");
        // Without a console, so that it does not end by itself when the terminal closes.
        await SendAsync(terminal, $"start /b wscript.exe //B \"{started.Script}\"");
        var stubborn = await started.WaitForAsync("wscript");
        RefuseEnding(stubborn);
        var refused = false;
        try { using var other = Process.GetProcessById(stubborn.Id); other.Kill(); }
        catch (System.ComponentModel.Win32Exception) { refused = true; }
        if (!refused && Environment.IsPrivilegedProcess)
        {
            // An elevated process has the debug privilege and can end any program, so none refuses.
            Console.WriteLine("Skipped: this process is elevated and Windows lets it end every program.");
            await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
            return;
        }
        Assert(refused && !stubborn.HasExited, "Windows refuses to end this program");

        await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
        foreach (var (process, name) in new[] { (shell, "the shell"), (stubborn, "the refusing program"), (window, "the window program") })
            Assert(process.WaitForExit(5_000), $"{name} ends when not everything else could be ended");
    }

    // A background program that starts itself again and ends, faster than anyone can list it.
    private static async Task VerifyRespawningAsync()
    {
        Console.WriteLine("Verifying a background program that keeps starting itself...");
        await using var started = new Started();
        var terminal = new WindowsConPtyTerminal(LocalShellKind.CommandPrompt) { KeepsStartedPrograms = () => true };
        await terminal.OpenTerminalAsync(new TerminalSize(120, 30));
        await SendAsync(terminal, "start winver.exe");
        await started.WaitForAsync("winver");
        await SendAsync(terminal, $"start /b wscript.exe //B \"{started.Respawning}\"");
        long Generations() => new FileInfo(started.Generations) is { Exists: true, Length: var length } ? length : 0;
        await UntilAsync(() => Generations() >= 5, "the program starts itself again");

        await terminal.CloseTerminalAsync().WaitAsync(TimeSpan.FromSeconds(15));
        await Task.Delay(500);
        var before = Generations();
        await Task.Delay(2_000);
        Assert(Generations() == before, "no later generation is left behind");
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
        await started.WaitForAsync("cmd");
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
        private readonly string _folder = Directory.CreateTempSubdirectory("sutty-programs-").FullName;

        public string Script => Path.Combine(_folder, "wait.vbs");
        public string Page => Path.Combine(_folder, "page.hta");
        public string Respawning => Path.Combine(_folder, "again.vbs");
        public string Generations => Path.Combine(_folder, "generations.txt");

        public Started()
        {
            File.WriteAllText(Script, "WScript.Sleep 90000");
            File.WriteAllText(Page, $""""
                <html><body>sutty<script language="VBScript">
                Set shell = CreateObject("WScript.Shell")
                shell.Run "sort.exe", 0, False
                shell.Run "ping.exe -n 90 127.0.0.1", 7, False
                shell.Run "wscript.exe //B ""{Script}""", 0, False
                </script></body></html>
                """");
            // Ends by itself when this check is over, whatever became of the tab.
            File.WriteAllText(Respawning, $""""
                Set files = CreateObject("Scripting.FileSystemObject")
                If Not files.FileExists("{Script}") Then WScript.Quit
                Set trace = files.OpenTextFile("{Generations}", 8, True)
                trace.Write "."
                trace.Close
                CreateObject("WScript.Shell").Run "wscript.exe //B ""{Respawning}""", 0, False
                """");
        }

        public async Task<Process> WaitForAsync(string name)
        {
            Process? found = null;
            // Other programs on this PC can start one of the same name. Only descendants of this test
            // count, or of a program it found before, whose own parent can be gone by now.
            await UntilAsync(() =>
            {
                var parents = Parents();
                found = Process.GetProcessesByName(name)
                    .FirstOrDefault(process => !_before.Contains(process.Id) && IsOwn(process.Id, parents));
                return found is not null;
            }, $"{name} starts");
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
            // Without the script the last generation of the other one ends.
            File.Delete(Script);
            for (var attempt = 0; ; attempt++)
            {
                try { Directory.Delete(_folder, recursive: true); break; }
                catch (IOException) when (attempt < 20) { Thread.Sleep(100); }
            }
            return ValueTask.CompletedTask;
        }

        private bool IsOwn(int id, Dictionary<int, int> parents)
        {
            for (var depth = 0; depth < 16 && parents.TryGetValue(id, out id); depth++)
                if (id == Environment.ProcessId || _found.Any(process => process.Id == id)) return true;
            return false;
        }
    }

    private static Dictionary<int, int> Parents()
    {
        var parents = new Dictionary<int, int>();
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new PROCESSENTRY32 { Size = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
        for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
            parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        return parents;
    }

    // Leaves everyone, this user included, the right to look at the process and to wait for it only.
    private static void RefuseEnding(Process process)
    {
        const uint writeDac = 0x00040000;
        using var handle = OpenProcess(writeDac, false, process.Id);
        Assert(!handle.IsInvalid, "the rights of the program can be changed");
        Assert(ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;0x101000;;;WD)", 1, out var descriptor, IntPtr.Zero), "the rights are valid");
        try { Assert(SetKernelObjectSecurity(handle, 4, descriptor), "the rights are changed"); }
        finally { LocalFree(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExecutableName;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string text, uint revision, out IntPtr descriptor, IntPtr size);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKernelObjectSecurity(SafeProcessHandle handle, uint information, IntPtr descriptor);

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Local program self-test failed: " + message);
    }
}
