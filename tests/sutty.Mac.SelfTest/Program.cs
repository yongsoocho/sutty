using sutty.Core.Terminal;
using sutty.Mac.SelfTest;
using sutty.Platform.Mac.Terminal;
using sutty.Platform.Mac.WebKit;
using System.Diagnostics;
using System.Text;

var failures = 0;
var output = new object();

// Rules that need no Mac.
string[] shells = ["# comment", "/bin/bash", "/bin/zsh", "/opt/homebrew/bin/fish"];
Assert(MacShell.Resolve("/opt/homebrew/bin/fish", shells, _ => true).Name == "fish", "a listed login shell is used");
Assert(MacShell.Resolve("/tmp/evil", shells, _ => true) == MacShell.Zsh, "a shell outside /etc/shells is refused");
Assert(MacShell.Resolve("bash", shells, _ => true) == MacShell.Zsh, "a relative shell is refused");
Assert(MacShell.Resolve("/bin/bash", shells, _ => false) == MacShell.Zsh, "a missing shell falls back to zsh");
Assert(MacShell.Resolve(null, [], _ => true) == MacShell.Zsh, "no preference means zsh");
Assert(ShellEnvironment.LocaleFor("ko-KR", _ => true) == "ko_KR.UTF-8", "the system locale is used");
Assert(ShellEnvironment.LocaleFor("en-KR", _ => false) == "en_US.UTF-8", "a locale without data falls back to UTF-8 English");
Assert(ShellEnvironment.LocaleFor("", _ => true) == "en_US.UTF-8", "the invariant culture falls back");
Assert(ShellEnvironment.LocaleFor("../x", _ => true) == "en_US.UTF-8", "a locale name cannot leave its folder");
Assert(MacWebView.FileNameFor("sutty-terminal://local/xterm-6.0.0.js") == "xterm-6.0.0.js", "a packaged file is served");
foreach (var address in new[] { "https://example.com/index.html", "sutty-terminal://other/index.html",
    "sutty-terminal://local/", "sutty-terminal://local/../secret", "sutty-terminal://local/a%2Fb", "file:///etc/passwd", null })
    Assert(MacWebView.FileNameFor(address) is null, $"{address ?? "no address"} is refused");

await Case("restart", RestartsAreJoined);

if (!OperatingSystem.IsMacOS())
{
    Console.WriteLine("NOT TESTED: the pseudoterminal needs macOS.");
    return failures == 0 ? 0 : 1;
}

// Each case owns its shell, so they run side by side.
await Task.WhenAll(
    Case("zsh", () => ShellBasics(MacShell.Zsh)),
    Case("bash", () => ShellBasics(MacShell.Bash)),
    Case("resize", Resize),
    Case("signals", Signals),
    Case("large input and output", LargeTransfer),
    Case("input nobody reads", BlockedInput),
    Case("close", CloseEndsProcesses),
    Case("stubborn shell", StubbornShellIsForced),
    Case("daemon", DaemonSurvives),
    Case("exit", ExitWithBackgroundJob),
    Case("reopen", Reopen),
    Case("isolation", Isolation),
    Case("full screen", FullScreenPrograms));
await Case("descriptors", DescriptorsAreReturned);

Console.WriteLine(failures == 0 ? "All macOS self-tests passed." : $"{failures} macOS self-test(s) failed.");
return failures == 0 ? 0 : 1;

async Task RestartsAreJoined()
{
    var opened = 0;
    var closed = 0;
    var ending = new TaskCompletionSource();
    var lifetime = new ShellLifetime(() => opened++, async () => { closed++; await ending.Task; });
    var first = lifetime.RestartAsync();
    var second = lifetime.RestartAsync();
    Assert(opened == 0 && closed == 1, "nothing opens while the old shell is ending");
    ending.SetResult();
    await Task.WhenAll(first, second);
    Assert(opened == 1 && closed == 1, "restarts at the same time open one shell");
    await lifetime.RestartAsync();
    Assert(opened == 2 && closed == 2, "a later restart works again");

    ending = new TaskCompletionSource();
    var restart = lifetime.RestartAsync();
    var close = lifetime.CloseAsync();
    Assert(!close.IsCompleted, "closing waits for the shell a restart is ending");
    ending.SetResult();
    await Task.WhenAll(restart, close);
    await lifetime.RestartAsync();
    Assert(opened == 2, "nothing opens once the window is closing");

    var failing = new ShellLifetime(() => throw new IOException("synthetic"), () => { closed++; return Task.CompletedTask; });
    var reported = false;
    try { await failing.RestartAsync(); }
    catch (IOException) { reported = true; }
    closed = 0;
    await failing.CloseAsync();
    Assert(reported && closed == 1, "a failed restart is reported and does not stop closing");
}

async Task ShellBasics(MacShell shell)
{
    await using var session = await TestShell.OpenAsync(shell, new TerminalSize(100, 30));
    Assert(await session.RunAsync("printf 'v=%s\\n' $((6*7))", "v=42"), $"{shell.Name} runs a command");
    Assert(await session.RunAsync("printf 'tty=%s\\n' \"$(ps -o tty= -p $$ | tr -d ' ' | cut -c1-4)\"", "tty=ttys"),
        $"{shell.Name} has a controlling terminal");
    Assert(await session.RunAsync("printf 'dev=%s\\n' \"$(sh -c 'echo ok > /dev/tty' 2>&1 | wc -c | tr -d ' ')\"", "dev=0"),
        $"{shell.Name} children can open /dev/tty");
    Assert(await session.RunAsync("printf 'login=%s\\n' \"$0\"", $"login=-{shell.Name}"), $"{shell.Name} is a login shell");
    Assert(await session.RunAsync("printf 'home=%s\\n' \"$([ \"$PWD\" = \"$HOME\" ] && echo yes)\"", "home=yes"),
        $"{shell.Name} starts in the home folder");
    Assert(await session.RunAsync("printf 'term=%s,%s\\n' $TERM $COLORTERM", "term=xterm-256color,truecolor"),
        $"{shell.Name} is told the terminal's abilities");
    Assert(await session.RunAsync("printf '\\xed\\x95\\x9c\\xea\\xb8\\x80=%s\\n' $((1+1))", "한글=2"), $"{shell.Name} output keeps Korean");
    Assert(await session.RunAsync("printf '%s:%s\\n' 가나다 $((2+2))", "가나다:4"), $"{shell.Name} input keeps Korean");
    // The runtime ignores SIGPIPE. A shell that inherited that could not be ended by it.
    Assert(await session.RunAsync("sh -c 'kill -PIPE $$'; printf 'pipe=%s\\n' $?", "pipe=141"),
        $"{shell.Name} has default signal handling");
}

async Task Resize()
{
    await using var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(90, 25));
    Assert(await session.RunAsync("printf 'size=%s\\n' \"$(stty size)\"", "size=25 90"), "the first size reaches the shell");
    await session.SendAsync("trap 'printf \"winch=%s\\n\" \"$(stty size)\"' WINCH\r");
    await session.RunAsync("printf 'ready=%s\\n' $((1+0))", "ready=1");
    Assert(await session.Terminal.ResizeTerminalAsync(new TerminalSize(133, 41, 1000, 700)), "resize is accepted");
    await session.SendAsync("\r");
    Assert(await session.WaitAsync("winch=41 133"), "a resize signals the foreground program");
    await session.Terminal.ResizeTerminalAsync(new TerminalSize(1, 1));
    Assert(await session.RunAsync("printf 'min=%s\\n' \"$(stty size)\"", "min=5 20"), "a tiny size is raised to the shared minimum");
}

async Task Signals()
{
    await using var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(100, 30));
    foreach (var (key, name) in new[] { ("\x03", "Control+C"), ("\x1c", "Control+\\") })
    {
        await session.SendAsync("sleep 600\r");
        await Task.Delay(500);
        await session.SendAsync(key);
        Assert(await session.RunAsync($"printf '{name[^1..].Replace("\\", "bs")}=%s\\n' $((3+4))", $"{name[^1..].Replace("\\", "bs")}=7"),
            $"{name} stops the foreground program");
    }
    await session.SendAsync("sleep 601\r");
    await Task.Delay(500);
    await session.SendAsync("\x1a");
    Assert(await session.RunAsync("printf 'jobs=%s\\n' \"$(jobs | grep -c 'sleep 601')\"", "jobs=1"), "Control+Z suspends into job control");
}

async Task LargeTransfer()
{
    await using var session = await TestShell.OpenAsync(MacShell.Bash, new TerminalSize(120, 40));
    await session.SendAsync("stty raw -echo; head -c 3000000 | cksum | tr ' ' '-'; stty sane; printf 'raw=%s\\n' $((8+1))\r");
    await Task.Delay(500);
    var data = new byte[3_000_000];
    new Random(148).NextBytes(data);
    await session.Terminal.SendTerminalInputAsync(data);
    Assert(await session.WaitAsync($"{PosixChecksum(data)}-3000000", 40), "3 MB of input arrives unchanged");
    Assert(await session.WaitAsync("raw=9"), "the shell continues afterwards");

    session.Clear();
    await session.SendAsync("stty -opost; seq 1 200000 | tee >(cksum | tr ' ' '-' > /tmp/sutty-$$) ; sleep 1; printf 'sum=%s=\\n' \"$(cat /tmp/sutty-$$)\"; rm /tmp/sutty-$$\r");
    Assert(await session.WaitAsync("sum=", 40), "a long output finishes");
    var expected = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(1, 200_000).Select(value => $"{value}\n")));
    Assert(session.Contains(expected), "200,000 lines of output arrive complete and in order");
}

async Task BlockedInput()
{
    await using var session = await TestShell.OpenAsync(MacShell.Bash, new TerminalSize(80, 24));
    await session.SendAsync("stty raw -echo; sleep 600\r");
    await Task.Delay(500);
    using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
    var watch = Stopwatch.StartNew();
    var cancelled = false;
    try { await session.Terminal.SendTerminalInputAsync(new byte[1_000_000], cancel.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    Assert(cancelled && watch.Elapsed < TimeSpan.FromSeconds(5), "a paste into a program that does not read can be cancelled");

    var pending = session.Terminal.SendTerminalInputAsync(new byte[1_000_000]);
    await Task.Delay(300);
    watch.Restart();
    await session.Terminal.CloseTerminalAsync();
    var ended = false;
    try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
    catch (TimeoutException) { }
    catch (Exception) { ended = true; }
    Assert(ended && watch.Elapsed < TimeSpan.FromSeconds(6), "closing ends a blocked paste");
}

async Task CloseEndsProcesses()
{
    var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(80, 24));
    var marker = $"9{Random.Shared.Next(10_000, 99_999)}";
    await session.SendAsync($"sleep {marker}1 &\r");
    await session.SendAsync($"sleep {marker}2\r");
    await WaitFor(() => Processes(marker + "2") > 0);
    var shell = session.Terminal.ProcessId!.Value;
    var watch = Stopwatch.StartNew();
    await session.Terminal.CloseTerminalAsync();
    Assert(watch.Elapsed < TimeSpan.FromSeconds(5), "closing is bounded");
    Assert(session.Terminal.TerminalState == TerminalState.Closed, "the state is closed");
    Assert(await WaitFor(() => !Exists(shell)), "the shell is gone and not a zombie");
    Assert(await WaitFor(() => Processes(marker) == 0), "its jobs are gone");
    await session.Terminal.CloseTerminalAsync();
    var refused = false;
    try { await session.Terminal.SendTerminalInputAsync("x"u8.ToArray()); }
    catch (InvalidOperationException) { refused = true; }
    Assert(refused, "input after closing is refused");
    Assert(!await session.Terminal.ResizeTerminalAsync(new TerminalSize(80, 24)), "resize after closing is refused");
}

async Task StubbornShellIsForced()
{
    var session = await TestShell.OpenAsync(MacShell.Bash, new TerminalSize(80, 24));
    var marker = $"6{Random.Shared.Next(10_000, 99_999)}";
    await session.SendAsync($"trap '' HUP TERM; while :; do sleep {marker}; done\r");
    await WaitFor(() => Processes(marker) > 0);
    var shell = session.Terminal.ProcessId!.Value;
    var watch = Stopwatch.StartNew();
    await session.Terminal.CloseTerminalAsync();
    Assert(watch.Elapsed < TimeSpan.FromSeconds(5) && await WaitFor(() => !Exists(shell) && Processes(marker) == 0),
        "a shell that ignores the hangup is forced to end with its job");
}

async Task DaemonSurvives()
{
    var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(80, 24));
    var marker = $"8{Random.Shared.Next(10_000, 99_999)}";
    int? daemon = null;
    try
    {
        // A process in its own session that still holds the terminal, as a tmux server starts out.
        // The names keep the echoed command itself from looking like an answer.
        await session.SendAsync($"perl -e 'use POSIX; $|=1; fork and exit; POSIX::setsid(); print \"daemon=\", $$, \"=\"; exec \"sleep\", \"{marker}\"' &\r");
        daemon = await session.ReadProcessIdAsync("daemon");
        var started = await WaitFor(() => IsSleep(daemon, marker));
        var watch = Stopwatch.StartNew();
        await session.Terminal.CloseTerminalAsync();
        Assert(started && watch.Elapsed < TimeSpan.FromSeconds(5), "a daemon holding the terminal does not block closing");
        Assert(IsSleep(daemon, marker), "a process in its own session keeps running");
    }
    finally { EndSleep(daemon, marker); }
}

async Task ExitWithBackgroundJob()
{
    var session = await TestShell.OpenAsync(MacShell.Bash, new TerminalSize(80, 24));
    var marker = $"7{Random.Shared.Next(10_000, 99_999)}";
    int? job = null;
    try
    {
        await session.SendAsync($"nohup sleep {marker} & printf 'job=%s=\\n' $(jobs -p); sleep 0.3; printf 'last=%s\\n' $((9+9)); exit\r");
        job = await session.ReadProcessIdAsync("job");
        Assert(await WaitFor(() => session.Terminal.TerminalState == TerminalState.Closed), "the terminal closes when its shell exits");
        Assert(session.Text.Contains("last=18"), "the last output is delivered");
        Assert(session.Terminal.LastTerminalError is null, "a normal exit is not an error");
    }
    finally { EndSleep(job, marker); }
}

async Task Reopen()
{
    await using var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(80, 24));
    var first = session.Terminal.ProcessId;
    await session.Terminal.CloseTerminalAsync();
    await session.Terminal.OpenTerminalAsync(new TerminalSize(80, 24));
    Assert(session.Terminal.ProcessId is { } second && second != first, "a closed terminal opens a new shell");
    Assert(await session.RunAsync("printf 'again=%s\\n' $((5*5))", "again=25"), "the new shell works");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    var other = new UnixPtyTerminal(MacShell.Zsh);
    var thrown = false;
    try { await other.OpenTerminalAsync(new TerminalSize(80, 24), cancelled.Token); }
    catch (OperationCanceledException) { thrown = true; }
    Assert(thrown && other is { ProcessId: null, TerminalState: TerminalState.Closed }, "a cancelled open leaves no shell");
}

async Task Isolation()
{
    var sessions = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(80, 24))));
    await Task.WhenAll(sessions.Select((session, index) =>
        session.RunAsync($"printf 'only=%s\\n' $((1000+{index}))", $"only={1000 + index}")));
    Assert(sessions.Select((session, index) => Enumerable.Range(0, 8).All(other =>
        session.Text.Contains($"only={1000 + other}") == (other == index))).All(isolated => isolated),
        "eight shells receive only their own input");
    await Task.WhenAll(sessions.Select(session => session.DisposeAsync().AsTask()));
}

async Task FullScreenPrograms()
{
    foreach (var (command, screen, quit, left) in new[]
    {
        ("vim -u NONE -N", "\x1b[?1049h", ":q!\r", "\x1b[?1049l"),
        ("nano", "\x1b[?1049h", "\x18", "\x1b[?1049l"),
        ("top", "Processes:", "q", ""),
        ("man sh", "\x1b[?1049h", "q", "\x1b[?1049l"),
        ("tmux -L sutty-selftest -f /dev/null new-session 'printf tmux=%s $((7*7)); read'", "tmux=49", "\r", "[exited]"),
    })
    {
        var name = command.Split(' ')[0];
        if (Run("/usr/bin/which", name) != 0)
        {
            Print($"NOT TESTED: {name} is not installed.");
            continue;
        }
        await using var session = await TestShell.OpenAsync(MacShell.Zsh, new TerminalSize(100, 30));
        await session.SendAsync(command + "\r");
        var shown = await session.WaitAsync(screen);
        await Task.Delay(300);
        await session.SendAsync(quit);
        // A program that is leaving throws away what is typed too early.
        shown &= await session.WaitAsync(left);
        await Task.Delay(500);
        Assert(shown && await session.RunAsync("printf 'back=%s\\n' $((4*4))", "back=16"), $"{name} opens and returns to the shell");
    }
}

async Task DescriptorsAreReturned()
{
    async Task Cycle()
    {
        await using var session = await TestShell.OpenAsync(MacShell.Bash, new TerminalSize(80, 24));
        await session.RunAsync("printf 'x=%s\\n' $((1+1))", "x=2");
    }
    await Cycle();
    var before = Directory.GetFileSystemEntries("/dev/fd").Length;
    for (var round = 0; round < 10; round++)
        await Cycle();
    var after = Directory.GetFileSystemEntries("/dev/fd").Length;
    Assert(after <= before, $"ten sessions leave no descriptor open ({before} to {after})");
}

async Task Case(string name, Func<Task> body)
{
    try { await body().WaitAsync(TimeSpan.FromSeconds(120)); }
    catch (Exception error) { Assert(false, $"{name}: {error}"); }
}

void Assert(bool condition, string name)
{
    if (!condition)
        Interlocked.Increment(ref failures);
    Print($"{(condition ? "PASS" : "FAIL")}: {name}");
}

void Print(string text)
{
    lock (output)
        Console.WriteLine(text);
}

static async Task<bool> WaitFor(Func<bool> condition)
{
    var watch = Stopwatch.StartNew();
    while (watch.Elapsed < TimeSpan.FromSeconds(10))
    {
        if (condition())
            return true;
        await Task.Delay(50);
    }
    return condition();
}

static int Run(string program, params string[] arguments)
{
    using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
    process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode;
}

static int Processes(string marker)
{
    using var process = Process.Start(new ProcessStartInfo("/bin/ps", ["-axo", "args="]) { RedirectStandardOutput = true })!;
    var lines = process.StandardOutput.ReadToEnd().Split('\n');
    process.WaitForExit();
    return lines.Count(line => line.StartsWith($"sleep {marker}", StringComparison.Ordinal));
}

// Only the process a test started: its reported id and its own random argument must both match.
static bool IsSleep(int? process, string marker)
{
    if (process is not { } id)
        return false;
    using var list = Process.Start(new ProcessStartInfo("/bin/ps", ["-p", id.ToString(), "-o", "args="]) { RedirectStandardOutput = true })!;
    var arguments = list.StandardOutput.ReadToEnd().Trim();
    list.WaitForExit();
    return arguments == $"sleep {marker}";
}

static void EndSleep(int? process, string marker)
{
    if (IsSleep(process, marker))
        Run("/bin/kill", process!.Value.ToString());
}

static bool Exists(int process) => Run("/bin/ps", "-p", process.ToString()) == 0;

// cksum: CRC-32 with the POSIX polynomial, followed by the length.
static uint PosixChecksum(byte[] data)
{
    var checksum = 0u;
    void Add(byte value)
    {
        checksum ^= (uint)value << 24;
        for (var bit = 0; bit < 8; bit++)
            checksum = (checksum & 0x8000_0000) != 0 ? (checksum << 1) ^ 0x04C1_1DB7 : checksum << 1;
    }
    foreach (var value in data)
        Add(value);
    for (var length = (uint)data.Length; length != 0; length >>= 8)
        Add((byte)length);
    return ~checksum;
}
