using Microsoft.Win32.SafeHandles;
using sutty.Core.Terminal;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace sutty.Platform.Mac.Terminal;

/// <summary>
/// One shell on its own pseudoterminal and session. posix_spawn is used instead of forkpty:
/// a forked .NET process may not run managed code before exec.
/// </summary>
internal sealed class PtyProcess : IAsyncDisposable
{
    // A terminal opened by posix_spawn itself does not become the controlling terminal of the new
    // session, and zsh does not ask for one. Without it Control+C and resizes reach no program.
    // The first terminal the session leader opens on its own does, so the system bash opens it
    // and is then replaced by the shell. Its -p option ignores BASH_ENV. The values are
    // arguments, never part of the script.
    private const string Launcher = "/bin/bash";
    private const string AttachTerminal = "exec -a \"$2\" \"$3\" 0<>\"$1\"";

    private static readonly TimeSpan HangupGrace = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan KillGrace = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan OutputDrain = TimeSpan.FromMilliseconds(200);

    private readonly SafeFileHandle _master;
    // Closing the write end wakes every poll that also watches the read end.
    private readonly AnonymousPipeServerStream _wakeWriter = new(PipeDirection.Out, HandleInheritability.None);
    private readonly SafePipeHandle _wakeReader;
    private readonly int _processId;
    private readonly object _processGate = new();
    private readonly object _disposeGate = new();
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _readerDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _reaped;
    private bool _readerStarted;
    private int _closing;
    private int _ended;
    private Task? _disposeTask;

    private PtyProcess(SafeFileHandle master, int processId)
    {
        _master = master;
        _processId = processId;
        // Reading this property hands the handle over; the stream no longer closes it.
        _wakeReader = _wakeWriter.ClientSafePipeHandle;
    }

    public event Action<byte[]>? DataReceived;
    public event Action<Exception?>? Ended;

    public int ProcessId => _processId;

    public static unsafe PtyProcess Start(MacShell shell, TerminalSize size, string workingDirectory)
    {
        var master = LibSystem.open("/dev/ptmx",
            LibSystem.O_RDWR | LibSystem.O_NOCTTY | LibSystem.O_NONBLOCK | LibSystem.O_CLOEXEC);
        try
        {
            if (master.IsInvalid)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            LibSystem.ThrowIfFailed(LibSystem.grantpt(master));
            LibSystem.ThrowIfFailed(LibSystem.unlockpt(master));
            Span<byte> name = stackalloc byte[128];
            fixed (byte* pointer = name)
                LibSystem.ThrowIfError(LibSystem.ptsname_r(master, pointer, (nuint)name.Length));
            var slavePath = Encoding.UTF8.GetString(name[..name.IndexOf((byte)0)]);

            // Held until the child has its own copy, so the size is set on an open terminal and
            // the master never sees an end of file before the shell starts.
            using var slave = LibSystem.open(slavePath,
                LibSystem.O_RDWR | LibSystem.O_NOCTTY | LibSystem.O_CLOEXEC);
            if (slave.IsInvalid)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            LibSystem.SetWindowSize(slave, ToWindowSize(size));

            return new PtyProcess(master, Spawn(shell, slavePath, workingDirectory));
        }
        catch
        {
            master.Dispose();
            throw;
        }
    }

    private static unsafe int Spawn(MacShell shell, string slavePath, string workingDirectory)
    {
        nint attributes = 0;
        nint actions = 0;
        LibSystem.ThrowIfError(LibSystem.posix_spawnattr_init(&attributes));
        try
        {
            LibSystem.ThrowIfError(LibSystem.posix_spawn_file_actions_init(&actions));
            try
            {
                // The .NET runtime ignores SIGPIPE and may block signals. A shell must not inherit that.
                var allSignals = uint.MaxValue;
                var noSignals = 0u;
                LibSystem.ThrowIfError(LibSystem.posix_spawnattr_setsigdefault(&attributes, &allSignals));
                LibSystem.ThrowIfError(LibSystem.posix_spawnattr_setsigmask(&attributes, &noSignals));
                // CLOEXEC_DEFAULT keeps every descriptor of this app, sockets included, out of the shell.
                LibSystem.ThrowIfError(LibSystem.posix_spawnattr_setflags(&attributes, (short)(
                    LibSystem.POSIX_SPAWN_SETSIGDEF | LibSystem.POSIX_SPAWN_SETSIGMASK |
                    LibSystem.POSIX_SPAWN_SETSID | LibSystem.POSIX_SPAWN_CLOEXEC_DEFAULT)));
                LibSystem.ThrowIfError(LibSystem.posix_spawn_file_actions_addopen(
                    &actions, 0, slavePath, LibSystem.O_RDWR, 0));
                LibSystem.ThrowIfError(LibSystem.posix_spawn_file_actions_adddup2(&actions, 0, 1));
                LibSystem.ThrowIfError(LibSystem.posix_spawn_file_actions_adddup2(&actions, 0, 2));
                LibSystem.ThrowIfError(LibSystem.posix_spawn_file_actions_addchdir_np(&actions, workingDirectory));

                using var arguments = new NativeStrings(
                    ["bash", "-p", "-c", AttachTerminal, "sutty", slavePath, "-" + shell.Name, shell.Path]);
                using var environment = new NativeStrings(
                    ShellEnvironment.Create(shell).Select(entry => $"{entry.Key}={entry.Value}"));
                LibSystem.ThrowIfError(LibSystem.posix_spawn(
                    out var process, Launcher, &actions, &attributes, arguments.Pointer, environment.Pointer));
                return process;
            }
            finally { LibSystem.posix_spawn_file_actions_destroy(&actions); }
        }
        finally { LibSystem.posix_spawnattr_destroy(&attributes); }
    }

    public void Start()
    {
        _readerStarted = true;
        new Thread(ReadLoop) { IsBackground = true, Name = "Sutty PTY reader" }.Start();
        new Thread(WaitLoop) { IsBackground = true, Name = "Sutty PTY wait" }.Start();
    }

    public void Resize(TerminalSize size)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _closing) != 0, this);
        LibSystem.SetWindowSize(_master, ToWindowSize(size));
    }

    /// <summary>
    /// Writes every byte. A program that does not read its input makes the kernel queue full;
    /// the wait then ends when it reads, when the caller cancels, or when the terminal closes.
    /// </summary>
    public unsafe void Write(ReadOnlySpan<byte> data, CancellationToken ct)
    {
        fixed (byte* start = data)
        {
            var offset = 0;
            while (offset < data.Length)
            {
                ct.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _closing) != 0, this);
                var count = LibSystem.write(_master, start + offset, (nuint)(data.Length - offset));
                if (count > 0)
                {
                    offset += (int)count;
                    continue;
                }

                var error = Marshal.GetLastPInvokeError();
                if (count == 0 || error == LibSystem.EAGAIN)
                    Wait(LibSystem.POLLOUT, timeoutMilliseconds: 100);
                else if (error != LibSystem.EINTR)
                    throw new IOException("The local shell no longer accepts input.", new Win32Exception(error));
            }
        }
    }

    /// <summary>False once the terminal is closing.</summary>
    private unsafe bool Wait(short events, int timeoutMilliseconds)
    {
        var descriptors = stackalloc LibSystem.PollFd[2];
        descriptors[0] = new() { Descriptor = (int)_master.DangerousGetHandle(), Events = events };
        descriptors[1] = new()
        {
            Descriptor = (int)_wakeReader.DangerousGetHandle(),
            Events = LibSystem.POLLIN,
        };
        if (LibSystem.poll(descriptors, 2, timeoutMilliseconds) < 0 &&
            Marshal.GetLastPInvokeError() != LibSystem.EINTR)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return descriptors[1].ReturnedEvents == 0 && Volatile.Read(ref _closing) == 0;
    }

    private unsafe void ReadLoop()
    {
        var buffer = new byte[64 * 1024];
        Exception? failure = null;
        try
        {
            while (true)
            {
                nint count;
                fixed (byte* pointer = buffer)
                    count = LibSystem.read(_master, pointer, (nuint)buffer.Length);
                if (count > 0)
                {
                    DataReceived?.Invoke(buffer.AsSpan(0, (int)count).ToArray());
                    continue;
                }
                if (count == 0)
                    break; // Every process has closed the terminal.

                var error = Marshal.GetLastPInvokeError();
                if (error == LibSystem.EINTR)
                    continue;
                if (error == LibSystem.EIO)
                    break;
                if (error != LibSystem.EAGAIN)
                    throw new IOException("Reading the local shell failed.", new Win32Exception(error));
                // Output that is ready is read before the wake is honored, so nothing is lost at the end.
                if (!Wait(LibSystem.POLLIN, timeoutMilliseconds: -1))
                    break;
            }
        }
        catch (Exception error)
        {
            failure = error;
        }
        finally
        {
            _readerDone.TrySetResult();
        }
        if (failure is not null)
            SignalEnded(failure);
    }

    private unsafe void WaitLoop()
    {
        // Wait without reaping first. The process id stays reserved until _reaped is set under
        // the lock, so a late signal can never reach an unrelated process that reused the id.
        var information = stackalloc byte[256];
        while (LibSystem.waitid(LibSystem.P_PID, (uint)_processId, information,
                   LibSystem.WEXITED | LibSystem.WNOWAIT) < 0 &&
               Marshal.GetLastPInvokeError() == LibSystem.EINTR)
        {
        }
        lock (_processGate)
        {
            while (LibSystem.waitpid(_processId, out _, 0) < 0 &&
                   Marshal.GetLastPInvokeError() == LibSystem.EINTR)
            {
            }
            _reaped = true;
        }
        _exited.TrySetResult();
        // A background job can keep the terminal open after the shell has gone, so the end of
        // the shell, not the end of the output, ends the tab. Let the last output arrive first.
        _readerDone.Task.Wait(OutputDrain);
        SignalEnded(null);
    }

    private void SignalEnded(Exception? error)
    {
        if (Volatile.Read(ref _closing) == 0 && Interlocked.Exchange(ref _ended, 1) == 0)
            Ended?.Invoke(error);
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
            return new ValueTask(_disposeTask ??= Task.Run(DisposeCoreAsync));
    }

    private async Task DisposeCoreAsync()
    {
        Interlocked.Exchange(ref _closing, 1);
        if (_readerStarted)
        {
            Signal(LibSystem.SIGHUP);
            if (!await CompletesWithin(_exited.Task, HangupGrace))
            {
                Signal(LibSystem.SIGKILL);
                await CompletesWithin(_exited.Task, KillGrace);
            }
        }
        _wakeWriter.Dispose();
        if (_readerStarted)
            await CompletesWithin(_readerDone.Task, KillGrace);
        // The kernel hangs up whatever is still attached to the terminal.
        _master.Dispose();
        _wakeReader.Dispose();
    }

    /// <summary>
    /// Signals the shell's process group and the job in the foreground. A process that moved to
    /// its own session, such as a tmux server, or that ignores the hangup, such as nohup, is left
    /// running, as in every macOS terminal. Only a shell that does not end is forced to.
    /// </summary>
    private void Signal(int signal)
    {
        lock (_processGate)
        {
            if (_reaped)
                return;
            var foreground = LibSystem.tcgetpgrp(_master);
            if (foreground > 1 && foreground != _processId)
            {
                LibSystem.kill(-foreground, signal);
                LibSystem.kill(-foreground, LibSystem.SIGCONT);
            }
            LibSystem.kill(-_processId, signal);
            LibSystem.kill(-_processId, LibSystem.SIGCONT);
        }
    }

    private static async Task<bool> CompletesWithin(Task task, TimeSpan limit)
    {
        try
        {
            await task.WaitAsync(limit);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static LibSystem.WindowSize ToWindowSize(TerminalSize size) => new()
    {
        Columns = (ushort)size.Columns,
        Rows = (ushort)size.Rows,
        PixelWidth = (ushort)Math.Min(size.PixelWidth, ushort.MaxValue),
        PixelHeight = (ushort)Math.Min(size.PixelHeight, ushort.MaxValue),
    };

    /// <summary>A null-terminated char** whose strings live until disposal.</summary>
    private sealed unsafe class NativeStrings : IDisposable
    {
        private readonly nint[] _values;

        public NativeStrings(IEnumerable<string> values)
        {
            _values = values.Select(Marshal.StringToCoTaskMemUTF8).ToArray();
            Pointer = (byte**)NativeMemory.AllocZeroed((nuint)_values.Length + 1, (nuint)sizeof(nint));
            for (var index = 0; index < _values.Length; index++)
                Pointer[index] = (byte*)_values[index];
        }

        public byte** Pointer { get; }

        public void Dispose()
        {
            NativeMemory.Free(Pointer);
            foreach (var value in _values)
                Marshal.FreeCoTaskMem(value);
        }
    }
}
