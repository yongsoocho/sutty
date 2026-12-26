using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using sutty.Core.Terminal;
using sutty.Platform.Mac.WebKit;
using sutty.UI.Mac.Terminal;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Modifiers = sutty.Platform.Mac.WebKit.SyntheticKeyboard.Modifiers;

namespace sutty.UI.Mac;

/// <summary>
/// `Sutty --smoke-test folder` checks the packaged app itself: real window, WKWebView, key
/// events, clipboard and shell. It writes smoke.json and two pictures, then exits 0 or 1.
/// Anyone with a Mac can run it on a build. It replaces the clipboard's text.
/// </summary>
internal sealed class SmokeTest
{
    private static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(15);

    private readonly MainWindow _window;
    private readonly string _folder;
    private readonly JsonArray _steps = [];
    private bool _passed = true;

    private SmokeTest(MainWindow window, string folder)
    {
        _window = window;
        _folder = folder;
    }

    public static string? OutputFolder(string[]? args) =>
        args is ["--smoke-test", { Length: > 0 } folder] ? Path.GetFullPath(folder) : null;

    public static void Run(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, string folder)
    {
        window.Opened += async (_, _) =>
        {
            var test = new SmokeTest(window, folder);
            try { await test.RunAsync(); }
            catch (Exception error) { test.Record("the run finished", false, error.ToString()); }
            test.Save();
            desktop.Shutdown(test._passed ? 0 : 1);
        };
    }

    private TerminalView View => _window.View ?? throw new InvalidOperationException("No terminal is open.");

    private async Task RunAsync()
    {
        Directory.CreateDirectory(_folder);
        // Nothing below can work without this, and each step would wait for its own limit.
        if (!await Step("the shared page starts and the shell opens", () =>
            Task.FromResult(View.ViewportSize is not null && _window.Shell?.TerminalState == TerminalState.Open)))
            return;
        var startup = DateTime.Now - Process.GetCurrentProcess().StartTime;

        // Typed text appears in the echo too, so every check looks for something only output has.
        TypeLine("printf 'sum=%s\\n' $((40+2))");
        await StepScreen("typed keys reach the shell and its output is painted", "sum=42");

        TypeLine("sleep 600");
        await Task.Delay(500);
        Press('\x03', 'c', 8, Modifiers.Control);
        TypeLine("printf 'after=%s\\n' $((50+5))");
        await StepScreen("Control+C interrupts the running program", "after=55");

        // A cooked terminal answers Control+T with the load average. The page would otherwise
        // take the key as the Windows app's new-tab shortcut.
        TypeLine("cat");
        await Task.Delay(500);
        Press('\x14', 't', 17, Modifiers.Control);
        await StepScreen("Control+T belongs to the shell", "load:");
        Press('\x03', 'c', 8, Modifiers.Control);

        var clipboard = _window.Clipboard ?? throw new InvalidOperationException("No clipboard.");
        await CheckSearchAsync(clipboard);

        await clipboard.SetTextAsync("printf '%s=%s\\n' 한글 $((60+6))");
        await View.PasteAsync().WaitAsync(StepLimit);
        await StepScreen("Korean text is pasted into the terminal", "한글 $((60+6))");
        Press('\r', '\r', 36, Modifiers.None);
        await StepScreen("Korean output is decoded", "한글=66");

        await clipboard.SetTextAsync("printf 'key=%s\\n' $((80+8))");
        Press('v', 'v', 9, Modifiers.Command);
        await Step("Command+V reaches the Paste menu item", async () =>
            (await View.ReadScreenAsync()).Contains("key=%s"), () => SyntheticKeyboard.DescribeMenu(View.Page.Handle));
        Press('\r', '\r', 36, Modifiers.None);
        await StepScreen("the pasted command runs", "key=88");

        await clipboard.SetTextAsync("before");
        Press('a', 'a', 0, Modifiers.Command);
        Press('c', 'c', 8, Modifiers.Command);
        await Step("Command+C copies the selection", async () =>
            await clipboard.TryGetTextAsync() is { } copied && copied.Contains("한글=66"),
            () => SyntheticKeyboard.DescribeMenu(View.Page.Handle));

        var before = View.ViewportSize;
        _window.Width -= 180;
        _window.Height -= 120;
        await Step("resizing the window resizes the terminal", () => Task.FromResult(
            View.ViewportSize is { } now && before is { } old && now.Columns < old.Columns && now.Rows < old.Rows));
        await Task.Delay(500);
        TypeLine("printf 'size=%s\\n' \"$(stty size)\"");
        await StepScreen("the shell sees the new size", $"size={View.ViewportSize?.Rows} {View.ViewportSize?.Columns}");

        TypeLine("vim -u NONE -N");
        await StepScreen("Vim opens on the alternate screen", "VIM - Vi IMproved");
        TypeLine(":q!");
        await StepScreen("leaving Vim restores the main screen", "size=");

        TypeLine("clear; for i in 1 2 3 4 5 6 7; do printf \"\\e[3${i}m16-color \\e[38;5;$((i*30))m256-color \\e[38;2;$((i*35));120;200mTrueColor\\e[0m\\n\"; done; echo '한글 English 日本語 ✓'; printf 'done=%s\\n' $((70+7))");
        await StepScreen("colors and wide text are painted", "done=77");
        await Task.Delay(300);
        var picture = await View.Page.CapturePngAsync().WaitAsync(StepLimit);
        await File.WriteAllBytesAsync(Path.Combine(_folder, "terminal.png"), picture);
        Record("the terminal area can be captured", picture.Length > 1000, $"{picture.Length} bytes");
        await CaptureWindowAsync();

        var shell = _window.Shell!;
        TypeLine("exit");
        await Step("ending the shell is reported", () => Task.FromResult(shell.TerminalState == TerminalState.Closed));

        using var self = Process.GetCurrentProcess();
        _steps.Add(new JsonObject
        {
            ["name"] = "measurements",
            ["startupMilliseconds"] = (int)startup.TotalMilliseconds,
            ["workingSetMiB"] = (int)(self.WorkingSet64 / 1024 / 1024),
        });
    }

    // Text pasted while searching must stay in the search box. In the shell it could run.
    private async Task CheckSearchAsync(IClipboard clipboard)
    {
        Task<string?> Ask(string script) => View.Page.EvaluateTextAsync(script).WaitAsync(StepLimit);

        await clipboard.SetTextAsync("lookup text\r\nsecond\r");
        View.ShowSearch();
        await Step("the search box takes the keyboard", async () => await Ask("suttyEdit.target()") == "search");
        var inputs = View.InputCount;
        await View.PasteAsync().WaitAsync(StepLimit);
        await Step("a paste while searching goes to the search box", async () =>
            await Ask("document.getElementById('search-input').value") == "lookup text second");
        await Ask("document.getElementById('search-input').select() || ''");
        await View.CopySelectionAsync().WaitAsync(StepLimit);
        Record("a copy while searching takes the search text",
            await clipboard.TryGetTextAsync() == "lookup text second", "the clipboard holds other text");
        // The focus moved between the request and the clipboard's answer.
        Record("a paste for the terminal is refused while searching",
            await Ask("suttyEdit.paste('late\\r', 'terminal')") == "moved", "it was accepted");
        await Task.Delay(500);
        Record("the shell received nothing while searching", View.InputCount == inputs,
            $"{View.InputCount - inputs} inputs");
        Press('\x1b', '\x1b', 53, Modifiers.None);
        await Step("Escape returns to the terminal", async () => await Ask("suttyEdit.target()") == "terminal");
        Record("a paste for the search box is refused in the terminal",
            await Ask("suttyEdit.paste('late', 'search')") == "moved" && View.InputCount == inputs, "it was accepted");
    }

    private void Press(char character, char plain, ushort code, Modifiers modifiers) =>
        SyntheticKeyboard.Press(View.Page.Handle, character, plain, code, modifiers);

    private void TypeLine(string text)
    {
        foreach (var character in text)
            Press(character, character, 0, Modifiers.None);
        Press('\r', '\r', 36, Modifiers.None);
    }

    private async Task StepScreen(string name, string expected)
    {
        var screen = "";
        await Step(name, async () => (screen = await View.ReadScreenAsync()).Contains(expected), () => screen);
    }

    private async Task<bool> Step(string name, Func<Task<bool>> check, Func<string>? detail = null)
    {
        var watch = Stopwatch.StartNew();
        string? problem = null;
        while (StepLimit - watch.Elapsed is { Ticks: > 0 } left)
        {
            try
            {
                // A page that stops answering must not hold the step beyond its limit.
                if (await check().WaitAsync(left))
                {
                    Record(name, true, $"{watch.ElapsedMilliseconds} ms");
                    return true;
                }
            }
            catch (TimeoutException) { problem = "no answer within the limit"; }
            catch (Exception error)
            {
                problem = error.Message;
                break;
            }
            await Task.Delay(100);
        }
        Record(name, false, string.Join("\n", new[] { problem, detail?.Invoke() ?? "timed out" }.OfType<string>()));
        return false;
    }

    private void Record(string name, bool passed, string detail)
    {
        _passed &= passed;
        _steps.Add(new JsonObject { ["name"] = name, ["passed"] = passed, ["detail"] = detail });
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}: {name}{(passed ? "" : "\n" + detail)}");
    }

    // Needs the screen recording permission, so a missing picture is not a failure.
    private async Task CaptureWindowAsync()
    {
        var file = Path.Combine(_folder, "window.png");
        using var process = Process.Start("/usr/sbin/screencapture",
            ["-x", "-o", $"-l{SyntheticKeyboard.WindowNumber(View.Page.Handle)}", file]);
        try { await process.WaitForExitAsync().WaitAsync(StepLimit); }
        catch (TimeoutException) { process.Kill(); }
        Console.WriteLine(File.Exists(file) ? "Window picture saved." : "Window picture not available.");
    }

    private void Save() => File.WriteAllText(Path.Combine(_folder, "smoke.json"), new JsonObject
    {
        ["passed"] = _passed,
        ["architecture"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
        ["system"] = Environment.OSVersion.VersionString,
        ["steps"] = _steps,
    }.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
