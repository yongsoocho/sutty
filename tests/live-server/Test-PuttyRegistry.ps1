# Only for a fresh GitHub-hosted Windows runner. Never edit existing PuTTY settings.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Requires a disposable GitHub-hosted runner.'
}
$sessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
if (!(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $sessionId })) {
    throw 'Blocked: no interactive disposable Windows desktop.'
}
$sessions = 'HKCU:\Software\SimonTatham\PuTTY\Sessions'
if (Test-Path -LiteralPath $sessions) { throw 'Requires a clean PuTTY registry.' }
$exe = Join-Path $env:RUNNER_TEMP 'putty-0.83.exe'
# https://the.earth.li/~sgtatham/putty/0.83/sha256sums
Invoke-WebRequest -UseBasicParsing -Uri 'https://the.earth.li/~sgtatham/putty/0.83/w64/putty.exe' -OutFile $exe
if ((Get-FileHash -LiteralPath $exe).Hash -ne '16cbe40fb24ce2d422afddb5a90a5801ced32ef52c22c2fc77b25a90837f28ad') {
    throw 'Unexpected PuTTY executable.'
}
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
# PuTTY builds its classic Win32 controls dynamically. Query only child HWNDs
# of this process's configuration dialog, even if UI Automation has no children.
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class PuttyConfig {
    delegate bool Visitor(IntPtr child, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visitor visit, IntPtr state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder value, int size);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
        IntPtr hwnd, uint msg, IntPtr wParam, StringBuilder value, uint flags, uint timeout, out IntPtr result);

    static string Message(Process process, IntPtr dialog, IntPtr child, uint msg, string value) {
        int pid;
        if (process.HasExited || !IsChild(dialog, child) ||
            GetWindowThreadProcessId(child, out pid) == 0 || pid != process.Id)
            throw new InvalidOperationException("Unexpected control owner");
        var buffer = new StringBuilder(value, 256);
        IntPtr result;
        if (SendMessageTimeout(child, msg, msg == 13 ? (IntPtr)256 : IntPtr.Zero,
                buffer, 2, 2000, out result) == IntPtr.Zero)
            throw new TimeoutException("Unresponsive session control");
        return buffer.ToString();
    }

    public static bool TrySave(Process process, IntPtr dialog, string name) {
        var children = new List<IntPtr>();
        EnumChildWindows(dialog, delegate(IntPtr child, IntPtr unused) {
            if (IsWindowVisible(child)) children.Add(child);
            return true;
        }, IntPtr.Zero);
        var edits = new List<IntPtr>();
        var save = IntPtr.Zero;
        foreach (var child in children) {
            var cls = new StringBuilder(64);
            GetClassName(child, cls, cls.Capacity);
            switch (cls.ToString().ToLowerInvariant()) {
                case "edit":
                    // Tab order is host, port (22), saved session name.
                    if (Message(process, dialog, child, 13, "") != "22") edits.Add(child);
                    break;
                case "button":
                    if (Message(process, dialog, child, 13, "").Replace("&", "") == "Save")
                        save = child;
                    break;
            }
        }
        if (edits.Count != 2 || save == IntPtr.Zero) {
            Console.WriteLine("Visible controls {0}, non-port edits {1}, Save found {2}",
                children.Count, edits.Count, save != IntPtr.Zero);
            return false;
        }
        // WM_SETTEXT and BM_CLICK target controls directly. Never synthesize input.
        Message(process, dialog, edits[0], 12, "127.0.0.1");
        Message(process, dialog, edits[1], 12, name);
        Message(process, dialog, save, 0xf5, "");
        return true;
    }
}
'@
$defaults = Join-Path $sessions 'Default%20Settings'
[void](New-Item -Path $defaults -Force)

function Save-PuttyFixture([string]$name, [hashtable]$settings) {
    # Seed only the options under test. PuTTY itself supplies all other defaults
    # and writes the complete session, including DWORD and string encodings.
    foreach ($field in $settings.Keys) {
        $kind = if ($settings[$field] -is [int]) { 'DWord' } else { 'String' }
        [void](New-ItemProperty -LiteralPath $defaults -Name $field -Value $settings[$field] -PropertyType $kind -Force)
    }
    $process = Start-Process -FilePath $exe -PassThru
    try {
        [void]$process.get_Handle()
        $until = [datetime]::UtcNow.AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 200
            $process.Refresh()
            if ($process.HasExited) { throw 'PuTTY exited before saving.' }
            if ([datetime]::UtcNow -ge $until) { throw 'Missing PuTTY configuration dialog.' }
        } until ($process.MainWindowHandle -ne [IntPtr]::Zero)
        [void]$process.WaitForInputIdle(5000)
        $dialog = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if ($dialog.Current.ProcessId -ne $process.Id -or $dialog.Current.Name -ne 'PuTTY Configuration') {
            throw 'Unexpected PuTTY dialog.'
        }
        while (![PuttyConfig]::TrySave($process, $process.MainWindowHandle, $name)) {
            if ([datetime]::UtcNow -ge $until) { throw 'Missing PuTTY session controls.' }
            Start-Sleep -Milliseconds 200
        }
        $path = Join-Path $sessions $name
        do {
            Start-Sleep -Milliseconds 150
            if ([datetime]::UtcNow -ge $until) { throw "Session $name was not saved." }
        } until (Test-Path -LiteralPath $path)
        $saved = Get-ItemProperty -LiteralPath $path
        if ($saved.HostName -ne '127.0.0.1' -or $saved.TryAgent -ne 1) { throw "Invalid fixture $name" }
        Write-Host "PuTTY 0.83 saved $name TryAgent=$($saved.TryAgent) ProxyMethod=$($saved.ProxyMethod) ProxyDNS=$($saved.ProxyDNS) ProxyLocalhost=$($saved.ProxyLocalhost)"
    } finally {
        if (!$process.HasExited) { $process.Kill(); [void]$process.WaitForExit(5000) }
        $process.Dispose()
    }
}

Save-PuttyFixture 'SuttyPassword' @{}
Save-PuttyFixture 'SuttyAgent' @{ TryAgent = 1; UserName = 'agent-user' }
Save-PuttyFixture 'SuttyKey' @{ PublicKeyFile = 'C:\test.ppk' }
Save-PuttyFixture 'SuttyBypass' @{ PublicKeyFile = ''; ProxyMethod = 1; ProxyHost = 'proxy.example'; ProxyPort = 1080 }
Save-PuttyFixture 'SuttyAuto' @{ ProxyLocalhost = 1 }
Save-PuttyFixture 'SuttyRemote' @{ ProxyDNS = 2 }
