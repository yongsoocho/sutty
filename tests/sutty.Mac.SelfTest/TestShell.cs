using sutty.Core.Terminal;
using sutty.Platform.Mac.Terminal;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace sutty.Mac.SelfTest;

/// <summary>One shell and everything it has written.</summary>
internal sealed class TestShell : IAsyncDisposable
{
    private readonly MemoryStream _received = new();

    private TestShell(MacShell shell)
    {
        Terminal = new UnixPtyTerminal(shell);
        Terminal.TerminalDataReceived += (_, args) =>
        {
            lock (_received)
                _received.Write(args.Data.Span);
        };
    }

    public UnixPtyTerminal Terminal { get; }

    public string Text
    {
        get
        {
            lock (_received)
                return Encoding.UTF8.GetString(_received.GetBuffer(), 0, (int)_received.Length);
        }
    }

    public static async Task<TestShell> OpenAsync(MacShell shell, TerminalSize size)
    {
        var result = new TestShell(shell);
        await result.Terminal.OpenTerminalAsync(size);
        if (result.Terminal.TerminalState != TerminalState.Open)
            throw new InvalidOperationException($"{shell.Name} did not open: {result.Terminal.LastTerminalError}");
        // The first command waits until the line editor has set the terminal up.
        if (!await result.RunAsync("printf 'up=%s\\n' $((10+1))", "up=11"))
            throw new InvalidOperationException($"{shell.Name} did not answer: {result.Text}");
        return result;
    }

    public Task SendAsync(string text) => Terminal.SendTerminalInputAsync(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// Runs a command and waits for text only its output contains. Commands compute that text,
    /// because the terminal also echoes the command itself.
    /// </summary>
    public async Task<bool> RunAsync(string command, string expected)
    {
        await SendAsync(command + "\r");
        return await WaitAsync(expected);
    }

    public async Task<bool> WaitAsync(string expected, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            if (Text.Contains(expected, StringComparison.Ordinal))
                return true;
            await Task.Delay(50);
        }
        Console.WriteLine($"Waited for {expected}. The end of the output is:\n{Text[^Math.Min(Text.Length, 1500)..]}");
        return false;
    }

    /// <summary>The number a command printed as name=123=.</summary>
    public async Task<int?> ReadProcessIdAsync(string name)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (Regex.Match(Text, $"{name}=(\\d+)=") is { Success: true } match)
                return int.Parse(match.Groups[1].Value);
            await Task.Delay(50);
        }
        return null;
    }

    public bool Contains(byte[] expected)
    {
        lock (_received)
            return _received.GetBuffer().AsSpan(0, (int)_received.Length).IndexOf(expected) >= 0;
    }

    public void Clear()
    {
        lock (_received)
            _received.SetLength(0);
    }

    public async ValueTask DisposeAsync() => await Terminal.CloseTerminalAsync();
}
