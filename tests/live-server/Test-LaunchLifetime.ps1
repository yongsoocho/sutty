param([string]$App, [string]$Root, [int]$Port, [string]$Pin, [int]$TelnetPort)
# Called by loopback_launch.py with a temporary server and identity.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$started = @()

function Start-FixtureSession([string]$UserName, [string]$Command, [string]$Role) {
    $arguments = "-ssh $UserName@127.0.0.1 -P $Port -i `"$Root\identity`""
    if ($Command) {
        $file = Join-Path $Root 'command.txt'
        Set-Content -LiteralPath $file -Value $Command -Encoding ascii
        $arguments += " -m `"$file`""
    }
    Write-Host "Checking $UserName $Command"
    $path = $App
    if ($Role) {
        $path = Join-Path $Root "$Role.exe"
        Copy-Item -LiteralPath $App -Destination $path
        Set-Content -LiteralPath "$path.role" -Value $Role -Encoding ascii
        if ($Role -eq 'sftp') { $arguments = '"sftp://files@127.0.0.1:' + $Port + '/한 글/"' }
    }
    $child = Start-Process -FilePath $path -ArgumentList $arguments -PassThru
    [void]$child.get_Handle()
    $script:started += $child
    return $child
}

function Test-FixtureControl($Child, $Window, $Control) {
    $Child.Refresh()
    return !$Child.HasExited -and $Child.MainWindowHandle -ne [IntPtr]::Zero -and
        $Window.Current.NativeWindowHandle -eq $Child.MainWindowHandle.ToInt64() -and
        $Window.Current.ProcessId -eq $Child.Id -and $Control.Current.ProcessId -eq $Child.Id
}

function Wait-FixtureSession($Child, [string]$Marker, [int]$Expected, [int]$Seconds = 30, [switch]$ResultDialog, [switch]$ExitOnly, $Owner) {
    # A later launch opens as a tab in the first window and has no window of its own.
    # Its prompts are answered in the window of $Owner, the process that owns that window.
    if (!$Owner) { $Owner = $Child }
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    $lastAction = 'startup'
    while ([datetime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $Child.Refresh()
        if ($Child.HasExited) {
            if ($Marker -or $Child.ExitCode -ne $Expected) {
                throw "Unexpected exit $($Child.ExitCode), expected $Expected after $lastAction"
            }
            Write-Output "Pass exit $Expected"
            return
        }
        if ($Marker -and (Test-Path -LiteralPath (Join-Path $Root $Marker))) { return }
        # Once the last prompt has been answered, only observe the process.
        # A fast logout can destroy the automation tree before HasExited changes.
        if ($ExitOnly -or $lastAction -eq 'OK' -or
            (!$ResultDialog -and $lastAction -match '^(Connect once|이번만 연결)$')) { continue }
        $Owner.Refresh()
        if ($Owner.HasExited -or $Owner.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($Owner.MainWindowHandle)
            if (!(Test-FixtureControl $Owner $window $window)) { continue }
            $controls = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            $buttons = $controls | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button }
            $pattern = if ($controls | Where-Object { $_.Current.Name -match '^(이번 연결의 인증|Connection credentials)$' }) {
                '^(연결|Connect)$'
            } else { '^(Run once|한 번 실행|Connect once|이번만 연결|OK)$' }
            $button = $buttons | Where-Object { $_.Current.Name -match $pattern -and ! $_.Current.IsOffscreen } |
                Select-Object -First 1
            if (!$button) { continue }
            $action = $button.Current.Name
            if ($action -eq $lastAction) { continue }
            if ($action -match '^(Run once|한 번 실행)$') {
                if (!($controls | Where-Object { $_.Current.Name -match "^(command|denied)@127[.]0[.]0[.]1:$Port$" })) { continue }
                $edit = $controls | Where-Object {
                    $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and
                    $_.Current.Name -match 'host name|호스트 이름'
                } | Select-Object -First 1
                if (!$edit -or !(Test-FixtureControl $Owner $window $edit)) { continue }
                $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('127.0.0.1')
            }
            if ($action -match '^(Connect once|이번만 연결)$' -and
                !($controls | Where-Object { $_.Current.Name -eq $Pin })) { continue }
            if ($Marker -eq 'listed' -and $action -match '^(연결|Connect)$' -and !$button.Current.IsEnabled) {
                $field = $controls | Where-Object { $_.Current.IsPassword -and !$_.Current.IsOffscreen } |
                    Select-Object -First 1
                if (!$field -or !(Test-FixtureControl $Owner $window $field)) { continue }
                $value = [IO.File]::ReadAllText((Join-Path $Root 'challenge'))
                $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
                continue
            }
            if (!$button.Current.IsEnabled -or !(Test-FixtureControl $Owner $window $button)) { continue }
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $lastAction = $action
        }
        catch {
            $cause = $_.Exception.GetBaseException()
            if ($cause -is [System.Windows.Automation.ElementNotAvailableException] -or
                $cause -is [System.Runtime.InteropServices.COMException]) {
                # A stale UIA proxy cannot determine the outcome. Poll the same
                # process again under the existing deadline and check its exit code.
                continue
            }
            throw
        }
    }
    throw "Timeout after $lastAction for PID $($Child.Id)"
}

function Start-TelnetLaunch([string]$Arguments) {
    Write-Host "Checking Telnet launch: $Arguments"
    $child = Start-Process -FilePath $App -ArgumentList $Arguments -PassThru
    [void]$child.get_Handle()
    $script:started += $child
    return $child
}

function Get-TelnetConnectionCount {
    return @(Get-ChildItem -LiteralPath $Root -Filter 'telnet-open-*').Count
}

# Answers the plaintext warning with the named button, or requires that no warning
# appears when $Button is empty, then checks the exit code.
function Wait-TelnetLaunch($Child, [string]$Button, [int]$Expected, [int]$Seconds = 60) {
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    $answered = $false
    while ([datetime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $Child.Refresh()
        if ($Child.HasExited) {
            if ($Child.ExitCode -ne $Expected) { throw "Unexpected Telnet exit $($Child.ExitCode), expected $Expected" }
            if ($Button -and !$answered) { throw 'The plaintext warning was never shown' }
            Write-Host "Pass Telnet exit $Expected"
            return
        }
        if ($answered -or $Child.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($Child.MainWindowHandle)
            if (!(Test-FixtureControl $Child $window $window)) { continue }
            $controls = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            if (!($controls | Where-Object { $_.Current.Name -match '^(Telnet is not encrypted|Telnet은 암호화되지 않습니다)$' })) { continue }
            if (!$Button) { throw 'The plaintext warning was shown again after it was accepted' }
            $target = $controls | Where-Object {
                $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                $_.Current.Name -match $Button -and !$_.Current.IsOffscreen
            } | Select-Object -First 1
            if (!$target -or !$target.Current.IsEnabled -or !(Test-FixtureControl $Child $window $target)) { continue }
            # Nothing may have reached the network while the warning is still open.
            $before = Get-TelnetConnectionCount
            $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $answered = $true
            $script:telnetBeforeAnswer = $before
        }
        catch {
            $cause = $_.Exception.GetBaseException()
            if ($cause -is [System.Windows.Automation.ElementNotAvailableException] -or
                $cause -is [System.Runtime.InteropServices.COMException]) { continue }
            throw
        }
    }
    throw "Timeout waiting for Telnet launch PID $($Child.Id)"
}

function Assert-TelnetConnections([int]$Expected, [string]$Step) {
    $count = Get-TelnetConnectionCount
    if ($count -ne $Expected) { throw "Telnet connections after ${Step}: $count, expected $Expected" }
    Write-Host "Pass Telnet connections after ${Step}: $count"
}

try {
    $terminal = Start-FixtureSession terminal '' ssh
    Wait-FixtureSession $terminal terminal-open
    # A second launch joins the first window as a new tab. Its process has no window
    # and stays until its own tab ends.
    $files = Start-FixtureSession files '' sftp
    Wait-FixtureSession $files listed -Owner $terminal
    $files.Refresh()
    if ($files.HasExited -or $files.MainWindowHandle -ne [IntPtr]::Zero) {
        throw 'The second launch did not join the first window'
    }
    # The first tab ends. The window stays for the tab that is still open.
    New-Item -ItemType File -Path (Join-Path $Root 'logout-now') | Out-Null
    Start-Sleep -Seconds 3
    $terminal.Refresh()
    $files.Refresh()
    if ($files.HasExited) { throw 'A tab ending in the shared window ended another launch' }
    if ($terminal.HasExited -or $terminal.MainWindowHandle -eq [IntPtr]::Zero -or !$terminal.CloseMainWindow()) {
        throw 'Shared window lost'
    }
    Wait-FixtureSession $files '' 0 -ExitOnly
    Wait-FixtureSession $terminal '' 0 -ExitOnly
    $manual = Start-FixtureSession manual
    Wait-FixtureSession $manual manual
    # A session that logs out at once ends only its own launch, with exit code 0.
    $logout = Start-FixtureSession logout
    Wait-FixtureSession $logout '' 0 -Owner $manual
    if (!(Test-Path -LiteralPath (Join-Path $Root logout))) { throw 'Logout was not observed' }
    $manual.Refresh()
    if ($manual.HasExited -or $manual.MainWindowHandle -eq [IntPtr]::Zero -or !$manual.CloseMainWindow()) { throw 'Shared window lost' }
    Wait-FixtureSession $manual '' 0 -ExitOnly
    foreach ($case in 'pty-denied', 'shell-denied', 'rapid', 'slow-sftp') {
        $code = if ($case.EndsWith('-denied')) { 8 } else { 0 }
        Wait-FixtureSession (Start-FixtureSession $case) '' $code 60
        if (!(Test-Path -LiteralPath (Join-Path $Root $case))) { throw "Missing server evidence for $case" }
    }
    Wait-FixtureSession (Start-FixtureSession denied) '' 6
    Wait-FixtureSession (Start-FixtureSession denied failure) '' 6 -ResultDialog
    Wait-FixtureSession (Start-FixtureSession command success) '' 0 -ResultDialog
    Wait-FixtureSession (Start-FixtureSession command failure) '' 7 -ResultDialog
    Wait-FixtureSession (Start-FixtureSession command timeout) '' 4 90 -ResultDialog

    if ($TelnetPort) {
        $telnet = "-telnet 127.0.0.1 $TelnetPort"
        # Rejected arguments end with exit code 2 before any socket exists.
        Wait-FixtureSession (Start-TelnetLaunch '-telnet 127.0.0.1 0') '' 2
        Wait-FixtureSession (Start-TelnetLaunch "-telnet 127.0.0.1 $TelnetPort $TelnetPort") '' 2
        Wait-FixtureSession (Start-TelnetLaunch "-load fixture $telnet") '' 2
        Assert-TelnetConnections 0 'rejected arguments'
        # Declining the first-use warning connects nothing and exits with code 3.
        Wait-TelnetLaunch (Start-TelnetLaunch $telnet) '^(취소|Cancel)$' 3
        Assert-TelnetConnections 0 'declined warning'
        # Accepting it opens exactly one connection, and only after the answer. The
        # fixture ends the session, which closes the caller's window with exit code 0.
        Wait-TelnetLaunch (Start-TelnetLaunch $telnet) '^(이해했으며 연결|I understand, connect)$' 0
        if ($script:telnetBeforeAnswer -ne 0) { throw 'Telnet connected before the warning was answered' }
        Assert-TelnetConnections 1 'accepted warning'
        # The acceptance is remembered. The address form reaches the same endpoint.
        Wait-TelnetLaunch (Start-TelnetLaunch "telnet://127.0.0.1:$TelnetPort/") '' 0
        Assert-TelnetConnections 2 'remembered acceptance'
    }
}
finally {
    foreach ($child in $started) {
        try {
            if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        } finally { $child.Dispose() }
    }
}
