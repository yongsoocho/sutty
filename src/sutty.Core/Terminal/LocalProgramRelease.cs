using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace sutty.Core.Terminal;

/// <summary>
/// Lets programs with a window of their own, such as an editor, outlive the local shell they were
/// started from. Everything else in the shell's job ends: the shell, its commands, other consoles
/// and background programs. Without such a program the job is left alone and ends all of it.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class LocalProgramRelease
{
    private static readonly TimeSpan StartingWindow = TimeSpan.FromSeconds(2);

    /// <summary>
    /// True when window programs were released and the rest was ended. False when there is none or
    /// it did not work: the job still has its limit then, and closing it ends every process.
    /// </summary>
    public static bool TryRelease(SafeFileHandle job, int shellId)
    {
        try
        {
            if (KeptPrograms(job, shellId, wait: true).Count == 0) return false;
            SetEndsWithJob(job, false);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"Local programs end with their tab: {error.GetType().Name}");
            return false;
        }

        try
        {
            // A process can start another one before it ends itself.
            for (var pass = 0; pass < 10; pass++)
            {
                var kept = KeptPrograms(job, shellId, wait: false);
                var others = Members(job).Where(id => !kept.Contains(id)).OrderByDescending(id => id == shellId).ToArray();
                if (others.Length == 0) return true;
                foreach (var id in others) End(job, id);
            }
            Debug.WriteLine("Some background processes of a local tab did not end.");
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // Not knowing what runs, fall back to ending everything, as without this option.
            Debug.WriteLine($"Local program release failed: {error.GetType().Name}");
            SetEndsWithJob(job, true);
            return false;
        }
    }

    // Programs that show a window, with the helper processes they started themselves.
    private static HashSet<int> KeptPrograms(SafeFileHandle job, int shellId, bool wait)
    {
        var members = Members(job);
        members.Remove(shellId);
        var shown = WindowOwners(members);
        if (wait && WaitForStartingWindows(members.Where(id => !shown.Contains(id)))) shown = WindowOwners(members);
        if (shown.Count == 0) return shown;

        var children = Parents().Where(entry => members.Contains(entry.Key)).ToLookup(entry => entry.Value, entry => entry.Key);
        var open = new Queue<int>(shown);
        while (open.TryDequeue(out var id))
            foreach (var child in children[id])
                if (shown.Add(child)) open.Enqueue(child);
        return shown;
    }

    // "editor file.txt" and then "exit" can come before the editor has drawn its window. Windows
    // knows which processes have an interface at all, so consoles are not waited for.
    private static bool WaitForStartingWindows(IEnumerable<int> ids)
    {
        var waited = Stopwatch.StartNew();
        var any = false;
        foreach (var id in ids)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                var left = StartingWindow - waited.Elapsed;
                process.WaitForInputIdle(Math.Max(0, (int)left.TotalMilliseconds));
                any = true;
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // It ended, has no interface, or belongs to someone else.
            }
        }
        return any;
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

    private static void End(SafeFileHandle job, int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            // The number can belong to an unrelated process by now.
            if (!IsProcessInJob(process.SafeHandle, job, out var member) || !member) return;
            process.Kill();
            process.WaitForExit(1_000);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // It ended meanwhile.
        }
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
    private const int ErrorMoreData = 234;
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
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32FirstW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32NextW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(SafeFileHandle snapshot, ref PROCESSENTRY32 entry);
}
