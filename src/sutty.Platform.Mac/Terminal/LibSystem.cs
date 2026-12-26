using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace sutty.Platform.Mac.Terminal;

/// <summary>The libSystem calls a pseudoterminal needs. Constants are the macOS SDK values.</summary>
internal static unsafe partial class LibSystem
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    internal const int EINTR = 4;
    internal const int EIO = 5;
    internal const int EAGAIN = 35;

    internal const int O_RDWR = 0x0002;
    internal const int O_NONBLOCK = 0x0004;
    internal const int O_NOCTTY = 0x20000;
    internal const int O_CLOEXEC = 0x1000000;

    internal const int SIGHUP = 1;
    internal const int SIGKILL = 9;
    internal const int SIGCONT = 19;

    internal const short POLLIN = 0x0001;
    internal const short POLLOUT = 0x0004;

    internal const short POSIX_SPAWN_SETSIGDEF = 0x0004;
    internal const short POSIX_SPAWN_SETSIGMASK = 0x0008;
    internal const short POSIX_SPAWN_SETSID = 0x0400;
    internal const short POSIX_SPAWN_CLOEXEC_DEFAULT = 0x4000;

    internal const int P_PID = 1;
    internal const int WEXITED = 0x0004;
    internal const int WNOWAIT = 0x0020;

    private const nuint TIOCSWINSZ = 0x80087467;

    [StructLayout(LayoutKind.Sequential)]
    internal struct PollFd
    {
        public int Descriptor;
        public short Events;
        public short ReturnedEvents;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowSize
    {
        public ushort Rows;
        public ushort Columns;
        public ushort PixelWidth;
        public ushort PixelHeight;
    }

    // Only the two-argument form is used: `open` reads its variadic mode for O_CREAT alone.
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    internal static partial SafeFileHandle open(string path, int flags);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int grantpt(SafeFileHandle master);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int unlockpt(SafeFileHandle master);

    // Returns an error number instead of setting errno.
    [LibraryImport(Library)]
    internal static partial int ptsname_r(SafeFileHandle master, byte* buffer, nuint length);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint read(SafeFileHandle descriptor, byte* buffer, nuint count);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial nint write(SafeFileHandle descriptor, byte* buffer, nuint count);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int poll(PollFd* descriptors, uint count, int timeoutMilliseconds);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int tcgetpgrp(SafeFileHandle terminal);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int kill(int process, int signal);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int waitid(int idType, uint id, byte* signalInformation, int options);

    [LibraryImport(Library, SetLastError = true)]
    internal static partial int waitpid(int process, out int status, int options);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int posix_spawn(
        out int process, string path, nint* fileActions, nint* attributes, byte** arguments, byte** environment);

    // posix_spawnattr_t and posix_spawn_file_actions_t are pointer-sized opaque values on macOS.
    [LibraryImport(Library)]
    internal static partial int posix_spawnattr_init(nint* attributes);

    [LibraryImport(Library)]
    internal static partial int posix_spawnattr_destroy(nint* attributes);

    [LibraryImport(Library)]
    internal static partial int posix_spawnattr_setflags(nint* attributes, short flags);

    // sigset_t is a 32-bit mask on macOS.
    [LibraryImport(Library)]
    internal static partial int posix_spawnattr_setsigdefault(nint* attributes, uint* signals);

    [LibraryImport(Library)]
    internal static partial int posix_spawnattr_setsigmask(nint* attributes, uint* signals);

    [LibraryImport(Library)]
    internal static partial int posix_spawn_file_actions_init(nint* actions);

    [LibraryImport(Library)]
    internal static partial int posix_spawn_file_actions_destroy(nint* actions);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int posix_spawn_file_actions_addopen(
        nint* actions, int descriptor, string path, int flags, ushort mode);

    [LibraryImport(Library)]
    internal static partial int posix_spawn_file_actions_adddup2(nint* actions, int source, int target);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int posix_spawn_file_actions_addchdir_np(nint* actions, string path);

    [LibraryImport(Library, EntryPoint = "ioctl", SetLastError = true)]
    private static partial int ioctl_x64(SafeFileHandle descriptor, nuint request, WindowSize* size);

    // ioctl is variadic. Apple's arm64 ABI passes variadic arguments on the stack, while a
    // P/Invoke places the first eight in registers. Six fillers push the pointer onto the stack.
    [LibraryImport(Library, EntryPoint = "ioctl", SetLastError = true)]
    private static partial int ioctl_arm64(
        SafeFileHandle descriptor, nuint request,
        nint filler2, nint filler3, nint filler4, nint filler5, nint filler6, nint filler7,
        WindowSize* size);

    internal static void SetWindowSize(SafeFileHandle terminal, WindowSize size)
    {
        var result = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? ioctl_arm64(terminal, TIOCSWINSZ, 0, 0, 0, 0, 0, 0, &size)
            : ioctl_x64(terminal, TIOCSWINSZ, &size);
        ThrowIfFailed(result);
    }

    internal static void ThrowIfFailed(int result)
    {
        if (result < 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>For the calls that return an error number directly.</summary>
    internal static void ThrowIfError(int error)
    {
        if (error != 0)
            throw new Win32Exception(error);
    }
}
