using Microsoft.Win32.SafeHandles;
using sutty.Command;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Services;

/// <summary>
/// Shows every connection launch as a tab in one window.
/// The window belongs to a separate process of the same executable, started on
/// demand. Every launch, the first one included, hands its arguments to that
/// process, waits for its own tab to end and exits with that tab's result. So a
/// caller waiting on the process it started waits for exactly its own session.
/// The scope is one Windows user, one logon session and one elevation level. The
/// pipe admits only that user. Only the argument list crosses it: the window's
/// process reads the caller's executable path from the pipe itself and validates
/// the arguments again with the normal parser. Nothing is written to disk or logged.
/// </summary>
public sealed class SingleWindowLaunch : IDisposable
{
    /// <summary>The host did not take the request. The caller opens its own window.</summary>
    public const int Declined = -1;

    /// <summary>The host is closing. The caller starts a new one.</summary>
    public const int Busy = -2;

    /// <summary>The only argument of the process that owns the shared window.</summary>
    public const string HostArgument = "--window-host";

    /// <summary>The host took the request and then went away before reporting a result: not reached.</summary>
    private const int HostLost = 3;

    private const byte Refused = 0, Accepted = 1, Closing = 2;
    private const int MaxArguments = 64, MaxArgumentBytes = 16384;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    // Receipt is confirmed before any prompt is shown, so this never waits on the user.
    private static readonly TimeSpan AcceptTimeout = TimeSpan.FromSeconds(30);

    private readonly Mutex _owner;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _serving = [];

    private SingleWindowLaunch(Mutex owner, string pipeName)
    {
        _owner = owner;
        _pipeName = pipeName;
    }

    /// <summary>
    /// Opens a host tab: a direct SSH, SFTP or Telnet target, or a saved session.
    /// Help, version, rejected arguments and command files stay in their own process.
    /// </summary>
    public static bool CanForward(SuttyLaunchRequest request) =>
        request.Action != SuttyLaunchAction.Invalid &&
        (request.Telnet is not null ||
         request.Target is { CommandFile.Length: 0 } ||
         (request.Target is null && request.Action is SuttyLaunchAction.LoadSshProfile or
             SuttyLaunchAction.OpenSavedHost));

    /// <summary>Takes the host role when no other window in this scope holds it.</summary>
    public static SingleWindowLaunch? TryBecomeHost()
    {
        try
        {
            var name = ScopeName();
            var owner = new Mutex(false, "Local\\" + name, out var created);
            if (created) return new SingleWindowLaunch(owner, name);
            owner.Dispose();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      WaitHandleCannotBeOpenedException or InvalidOperationException)
        {
            Debug.WriteLine($"Single-window host unavailable: {error.GetType().Name}");
        }
        return null;
    }

    /// <summary>
    /// Starts serving. The handler receives the caller's executable path, its arguments
    /// and an acknowledge callback. It returns <see cref="Declined"/> without calling the
    /// callback to refuse. Once the callback returns true the request belongs to the host
    /// and the returned value is the caller's exit code.
    /// </summary>
    public void Listen(Func<string, string[], Func<Task<bool>>, Task<int>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _ = Task.Run(() => AcceptLoopAsync(handler));
    }

    /// <summary>
    /// Hands the arguments to the shared window, starting its process when there is
    /// none, and waits for this launch's tab to end. Returns null when the request
    /// must be handled by this process in its own window.
    /// </summary>
    public static async Task<int?> ForwardAsync(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length > MaxArguments ||
            arguments.Any(argument => Encoding.UTF8.GetByteCount(argument) > MaxArgumentBytes))
            return null;
        try
        {
            var name = ScopeName();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (!HostExists(name) && !StartHost()) return null;
                var outcome = await TryForwardOnceAsync(name, arguments);
                if (outcome != Busy) return outcome == Declined ? null : outcome;
                // The window found was closing or never answered. Wait for it to
                // leave, then start a fresh one. The request was not received, so
                // nothing can be opened twice.
                var deadline = DateTime.UtcNow.AddSeconds(15);
                while (HostExists(name) && DateTime.UtcNow < deadline)
                    await Task.Delay(100);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      InvalidOperationException or Win32Exception)
        {
            Debug.WriteLine($"Single-window forward failed: {error.GetType().Name}");
        }
        return null;
    }

    private static bool HostExists(string name)
    {
        if (!Mutex.TryOpenExisting("Local\\" + name, out var existing)) return false;
        existing.Dispose();
        return true;
    }

    private static bool StartHost()
    {
        if (Environment.ProcessPath is not { Length: > 0 } path) return false;
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        start.ArgumentList.Add(HostArgument);
        using var host = Process.Start(start);
        return host is not null;
    }

    // Returns the tab's exit code, Declined (handle it here) or Busy (no usable host).
    private static async Task<int> TryForwardOnceAsync(string name, string[] arguments)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var deadline = DateTime.UtcNow + ConnectTimeout;
            while (true)
            {
                try
                {
                    await pipe.ConnectAsync(500);
                    break;
                }
                catch (TimeoutException)
                {
                    // A host that is still starting has the mutex but no pipe yet.
                    if (!HostExists(name) || DateTime.UtcNow >= deadline) return Busy;
                }
            }
            // Lets the host bring its window forward for this request.
            AllowSetForegroundWindow(-1);

            using (var request = new MemoryStream())
            {
                request.Write(BitConverter.GetBytes(arguments.Length));
                foreach (var argument in arguments)
                {
                    var bytes = Encoding.UTF8.GetBytes(argument);
                    request.Write(BitConverter.GetBytes(bytes.Length));
                    request.Write(bytes);
                }
                await pipe.WriteAsync(request.ToArray());
                await pipe.FlushAsync();
            }

            var status = new byte[1];
            using (var accept = new CancellationTokenSource(AcceptTimeout))
            {
                if (await pipe.ReadAsync(status, accept.Token) != 1 || status[0] == Closing) return Busy;
                if (status[0] != Accepted) return Declined;
            }

            // Received: the host owns the tab. Never open a second one from here,
            // however long the user takes to answer a prompt.
            var code = new byte[4];
            try
            {
                await pipe.ReadExactlyAsync(code);
                return BitConverter.ToInt32(code);
            }
            catch (Exception error) when (error is IOException or EndOfStreamException)
            {
                return HostLost;
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            return Busy;
        }
    }

    /// <summary>
    /// Stops accepting and waits briefly for results already decided to reach their
    /// callers. Call when the window has closed, before the process ends. Must not be
    /// called while a result still depends on the calling thread.
    /// </summary>
    public void Drain(TimeSpan timeout)
    {
        _stop.Cancel();
        Task[] pending;
        lock (_serving) pending = [.. _serving];
        try { Task.WaitAll(pending, timeout); }
        catch (AggregateException) { /* Each request already handled its own failure. */ }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _owner.Dispose();
    }

    private static string ScopeName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        return $"sutty-launch-v1-{process.SessionId}-{identity.User?.Value}-{(elevated ? "e" : "n")}";
    }

    private async Task AcceptLoopAsync(Func<string, string[], Func<Task<bool>>, Task<int>> handler)
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                Debug.WriteLine($"Single-window accept failed: {error.GetType().Name}");
                try { await Task.Delay(TimeSpan.FromSeconds(1), _stop.Token); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            var serving = ServeAsync(pipe, handler);
            lock (_serving) _serving.Add(serving);
            _ = serving.ContinueWith(done => { lock (_serving) _serving.Remove(done); },
                TaskScheduler.Default);
        }
    }

    private async Task ServeAsync(
        NamedPipeServerStream pipe,
        Func<string, string[], Func<Task<bool>>, Task<int>> handler)
    {
        await using (pipe)
        {
            try
            {
                string[]? arguments;
                using (var read = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    read.CancelAfter(TimeSpan.FromSeconds(5));
                    arguments = await ReadArgumentsAsync(pipe, read.Token);
                }
                var executable = ClientExecutablePath(pipe);
                var acknowledged = false;
                async Task<bool> AcknowledgeAsync()
                {
                    try
                    {
                        await pipe.WriteAsync(new[] { Accepted });
                        await pipe.FlushAsync();
                        return acknowledged = true;
                    }
                    catch (Exception error) when (error is IOException or ObjectDisposedException)
                    {
                        return false; // The caller gave up. Do not open a tab for it.
                    }
                }

                var code = arguments is null || executable is null
                    ? Declined
                    : await handler(executable, arguments, AcknowledgeAsync);
                await pipe.WriteAsync(acknowledged ? BitConverter.GetBytes(code)
                    : new[] { code == Busy ? Closing : Refused });
                await pipe.FlushAsync();
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or
                                          ObjectDisposedException or InvalidDataException or
                                          EndOfStreamException)
            {
                Debug.WriteLine($"Single-window request ended: {error.GetType().Name}");
            }
        }
    }

    private static async Task<string[]?> ReadArgumentsAsync(Stream pipe, CancellationToken token)
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, token);
        var count = BitConverter.ToInt32(header);
        if (count is < 0 or > MaxArguments) return null;
        var arguments = new string[count];
        var strict = new UTF8Encoding(false, true);
        for (var index = 0; index < count; index++)
        {
            await pipe.ReadExactlyAsync(header, token);
            var length = BitConverter.ToInt32(header);
            if (length is < 0 or > MaxArgumentBytes) return null;
            var bytes = new byte[length];
            await pipe.ReadExactlyAsync(bytes, token);
            try { arguments[index] = strict.GetString(bytes); }
            catch (ArgumentException) { return null; }
        }
        return arguments;
    }

    // The role of a renamed executable comes from its own path. Take that path from
    // the pipe's peer, never from the message.
    private static string? ClientExecutablePath(NamedPipeServerStream pipe)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id)) return null;
            using var process = Process.GetProcessById((int)id);
            return process.MainModule?.FileName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or
                                      Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
