using System.ComponentModel;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace sutty.Core.Terminal;

/// <summary>
/// Lets programs with a window of their own, such as an editor, outlive the local shell they were
/// started from. Everything else in the shell's job ends: the shell, its commands, every console
/// program and background programs. Without such a program the job is left alone and ends all of it.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class LocalProgramRelease
{
    private static readonly TimeSpan StartingWindow = TimeSpan.FromSeconds(2);

    /// <summary>
    /// True when only window programs are left and closing the job no longer ends them. False when
    /// there is none, or when it is not certain that everything else has ended: closing the job
    /// then ends every process, as without this option. Never throws.
    /// </summary>
    public static bool TryRelease(SafeFileHandle job, int shellId)
    {
        var lifted = false;
        try
        {
            if (Split(job, shellId, wait: true).Kept.Count == 0) return false;
            // A process can start another one before it ends itself.
            for (var pass = 0; pass < 10; pass++)
            {
                var (kept, others) = Split(job, shellId, wait: false);
                if (kept.Count == 0) return false;
                if (others.Count > 0)
                {
                    foreach (var id in others.OrderByDescending(id => id == shellId)) End(job, id);
                    continue;
                }

                // The limit goes last. Until here a failure, or a crash of this app, ends everything.
                lifted = true;
                SetEndsWithJob(job, false);
                // Something can have started between the look and the lifted limit.
                if (Split(job, shellId, wait: false).Others.Count == 0) return true;
                SetEndsWithJob(job, true);
                lifted = false;
            }
            Debug.WriteLine("Local programs end with their tab: background processes kept starting.");
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Local programs end with their tab: {error.GetType().Name} {(error as Win32Exception)?.NativeErrorCode}");
        }
        if (lifted) EndAll(job);
        return false;
    }

    // Closing the job would end nothing while its limit is lifted.
    private static void EndAll(SafeFileHandle job)
    {
        try { SetEndsWithJob(job, true); }
        catch (Win32Exception error)
        {
            Debug.WriteLine($"The limit of a local tab was not restored: {error.NativeErrorCode}");
            if (!TerminateJobObject(job, 1))
                Debug.WriteLine($"The processes of a local tab were not ended: {Marshal.GetLastWin32Error()}");
        }
    }

    // Kept are window programs that show a window, with the helper processes they started, such as
    // the renderers of an editor. A console program always ends, also when it shows a window or
    // when a kept program has started it, and so does what it started without a window.
    private static (HashSet<int> Kept, HashSet<int> Others) Split(SafeFileHandle job, int shellId, bool wait)
    {
        var members = Members(job);
        var programs = members.Where(id => id != shellId && IsWindowProgram(id)).ToHashSet();
        if (wait)
        {
            // "editor file.txt" and then "exit" can come before the editor has drawn its window.
            var waited = Stopwatch.StartNew();
            foreach (var id in programs) WaitUntilReady(id, StartingWindow - waited.Elapsed);
        }

        var kept = WindowOwners(programs);
        if (kept.Count > 0)
        {
            var children = Parents().Where(entry => programs.Contains(entry.Key)).ToLookup(entry => entry.Value, entry => entry.Key);
            var open = new Queue<int>(kept);
            while (open.TryDequeue(out var id))
                foreach (var child in children[id])
                    if (kept.Add(child)) open.Enqueue(child);
        }
        members.ExceptWith(kept);
        return (kept, members);
    }

    // What the program was built as. Asking Windows whether it handles window messages would miss
    // helpers that never do, and an editor without its helpers can lose unsaved work.
    private static bool IsWindowProgram(int id)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation, false, id);
        if (process.IsInvalid) return false; // It ended, or belongs to someone else.
        var path = new StringBuilder(32_768);
        var length = path.Capacity;
        if (!QueryFullProcessImageName(process, 0, path, ref length)) return false;
        try
        {
            using var file = new FileStream(path.ToString(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new PEHeaders(file).PEHeader?.Subsystem == Subsystem.WindowsGui;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return WaitUntilReady(id, TimeSpan.Zero); // The file is gone or protected.
        }
    }

    // Windows refuses to wait for the input of a console program. For a window program it waits
    // until the program is ready, which it is at once when it has been open for a while.
    private static bool WaitUntilReady(int id, TimeSpan wait)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.WaitForInputIdle(Math.Max(0, (int)wait.TotalMilliseconds));
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false; // Also when it ended or belongs to someone else.
        }
    }

    private static HashSet<int> WindowOwners(HashSet<int> members)
    {
        var owners = new HashSet<int>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out var id) != 0 && members.Contains((int)id))
            {
                // A console window is reported as the window of the program that runs in it.
                var name = new StringBuilder(64);
                GetClassName(window, name, name.Capacity);
                if (name.ToString() is not ("ConsoleWindowClass" or "PseudoConsoleWindow")) owners.Add((int)id);
            }
            return true;
        }, IntPtr.Zero);
        return owners;
    }

    // Returns only when the process is gone or was never part of the job.
    private static void End(SafeFileHandle job, int id)
    {
        using var process = OpenProcess(ProcessTerminate | ProcessQueryLimitedInformation | ProcessSynchronize, false, id);
        if (process.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorInvalidParameter) return; // It ended meanwhile.
            throw new Win32Exception(error);
        }
        if (!IsProcessInJob(process, job, out var member)) throw new Win32Exception(Marshal.GetLastWin32Error());
        // The number can belong to an unrelated process by now.
        if (!member) return;
        // Ending a process that is ending already is refused, so the wait decides.
        var refused = TerminateProcess(process, 1) ? 0 : Marshal.GetLastWin32Error();
        if (WaitForSingleObject(process, 1_000) != 0) throw new Win32Exception(refused != 0 ? refused : WaitTimeout);
    }

    private static HashSet<int> Members(SafeFileHandle job)
    {
        for (var capacity = 64; ; capacity *= 2)
        {
            var size = 8 + capacity * IntPtr.Size;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!QueryInformationJobObject(job, JobObjectBasicProcessIdList, buffer, (uint)size, IntPtr.Zero))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorMoreData && capacity < 65_536) continue;
                    throw new Win32Exception(error);
                }
                var ids = new HashSet<int>();
                for (var index = 0; index < Marshal.ReadInt32(buffer, 4); index++)
                    ids.Add((int)Marshal.ReadIntPtr(buffer, 8 + index * IntPtr.Size));
                return ids;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    private static Dictionary<int, int> Parents()
    {
        var parents = new Dictionary<int, int>();
        using var snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0);
        if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var entry = new PROCESSENTRY32 { Size = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
        for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
            parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        return parents;
    }

    /// <summary>Whether closing the job, also by a crash of this app, ends its processes.</summary>
    public static void SetEndsWithJob(SafeFileHandle job, bool ends)
    {
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION with nothing but LimitFlags, which follows two longs.
        var size = IntPtr.Size == 8 ? 144 : 112;
        var information = Marshal.AllocHGlobal(size);
        try
        {
            for (var offset = 0; offset < size; offset += 4) Marshal.WriteInt32(information, offset, 0);
            Marshal.WriteInt32(information, 16, ends ? JobObjectLimitKillOnJobClose : 0);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, information, (uint)size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { Marshal.FreeHGlobal(information); }
    }

    private const int JobObjectBasicProcessIdList = 3;
    private const int JobObjectExtendedLimitInformation = 9;
    private const int JobObjectLimitKillOnJobClose = 0x00002000;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorMoreData = 234;
    private const int WaitTimeout = 258;
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessSynchronize = 0x00100000;
    private const uint SnapshotProcesses = 0x00000002;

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

    private delegate bool EnumWindowsProcedure(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProcedure procedure, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(
        SafeFileHandle job, int informationClass, IntPtr information, uint length, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        SafeFileHandle job, int informationClass, IntPtr information, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(
        SafeProcessHandle process, SafeFileHandle job, [MarshalAs(UnmanagedType.Bool)] out bool result);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);
}
