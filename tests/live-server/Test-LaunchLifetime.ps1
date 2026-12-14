param([string]$App, [string]$Root, [int]$Port, [string]$Pin)
# Called by loopback_launch.py with a temporary server and identity.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$started = @()

function Start-FixtureSession([string]$UserName, [string]$Command) {
    $arguments = "-ssh $UserName@127.0.0.1 -P $Port -i `"$Root\identity`""
    if ($Command) {
        $file = Join-Path $Root 'command.txt'
        Set-Content -LiteralPath $file -Value $Command -Encoding ascii
        $arguments += " -m `"$file`""
    }
    $child = Start-Process -FilePath $App -ArgumentList $arguments -PassThru
    $script:started += $child
    return $child
}

function Wait-FixtureSession($Child, [string]$Marker, [int]$Expected, [int]$Seconds = 30) {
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
        if ($Child.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        # The window may disappear between Refresh and the UI Automation query.
        # Only the process handle determines whether shutdown succeeded.
        if ($lastAction -eq 'OK') { continue }
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($Child.MainWindowHandle)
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
                if (!$edit) { continue }
                $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('127.0.0.1')
            }
            if ($action -match '^(Connect once|이번만 연결)$' -and
                !($controls | Where-Object { $_.Current.Name -eq $Pin })) { continue }
            if (!$button.Current.IsEnabled) { continue }
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $lastAction = $action
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { continue }
    }
    throw "Timeout after $lastAction for PID $($Child.Id)"
}

try {
    $manual = Start-FixtureSession manual
    Wait-FixtureSession $manual manual
    $logout = Start-FixtureSession logout
    Wait-FixtureSession $logout logout
    Wait-FixtureSession $logout '' 0
    if ($manual.HasExited -or !$manual.CloseMainWindow()) { throw 'Independent window lost' }
    Wait-FixtureSession $manual '' 0
    Wait-FixtureSession (Start-FixtureSession denied) '' 6
    Wait-FixtureSession (Start-FixtureSession denied failure) '' 6
    Wait-FixtureSession (Start-FixtureSession command success) '' 0
    Wait-FixtureSession (Start-FixtureSession command failure) '' 7
    Wait-FixtureSession (Start-FixtureSession command timeout) '' 4 90
}
finally {
    foreach ($child in $started) {
        if (!$child.HasExited) { $child.Kill() }
        $child.Dispose()
    }
}
