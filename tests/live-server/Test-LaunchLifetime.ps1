param([string]$App, [string]$Root, [int]$Port, [string]$Pin)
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

function Wait-FixtureSession($Child, [string]$Marker, [int]$Expected, [int]$Seconds = 30, [switch]$ResultDialog, [switch]$ExitOnly) {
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
        if ($Child.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($Child.MainWindowHandle)
            if (!(Test-FixtureControl $Child $window $window)) { continue }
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
                if (!$edit -or !(Test-FixtureControl $Child $window $edit)) { continue }
                $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('127.0.0.1')
            }
            if ($action -match '^(Connect once|이번만 연결)$' -and
                !($controls | Where-Object { $_.Current.Name -eq $Pin })) { continue }
            if ($Marker -eq 'listed' -and $action -match '^(연결|Connect)$' -and !$button.Current.IsEnabled) {
                $field = $controls | Where-Object { $_.Current.IsPassword -and !$_.Current.IsOffscreen } |
                    Select-Object -First 1
                if (!$field -or !(Test-FixtureControl $Child $window $field)) { continue }
                $value = [IO.File]::ReadAllText((Join-Path $Root 'challenge'))
                $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
                continue
            }
            if (!$button.Current.IsEnabled -or !(Test-FixtureControl $Child $window $button)) { continue }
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

try {
    $terminal = Start-FixtureSession terminal '' ssh
    Wait-FixtureSession $terminal terminal-open
    $files = Start-FixtureSession files '' sftp
    Wait-FixtureSession $files listed
    New-Item -ItemType File -Path (Join-Path $Root 'logout-now') | Out-Null
    Wait-FixtureSession $terminal '' 0 -ExitOnly
    $files.Refresh()
    if ($files.HasExited -or $files.MainWindowHandle -eq [IntPtr]::Zero -or !$files.CloseMainWindow()) {
        throw 'Independent file window lost'
    }
    Wait-FixtureSession $files '' 0 -ExitOnly
    $manual = Start-FixtureSession manual
    Wait-FixtureSession $manual manual
    $logout = Start-FixtureSession logout
    Wait-FixtureSession $logout '' 0
    if (!(Test-Path -LiteralPath (Join-Path $Root logout))) { throw 'Logout was not observed' }
    $manual.Refresh()
    if ($manual.HasExited -or $manual.MainWindowHandle -eq [IntPtr]::Zero -or !$manual.CloseMainWindow()) { throw 'Independent window lost' }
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
}
finally {
    foreach ($child in $started) {
        try {
            if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        } finally { $child.Dispose() }
    }
}
