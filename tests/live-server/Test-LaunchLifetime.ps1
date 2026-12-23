param([string]$App, [string]$Root, [int]$Port, [string]$Pin, [int]$TelnetPort, [switch]$FolderTree)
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

# Connection launches open as tabs in one shared window. A separate process of the
# program under test owns it. Only a process that one of this test's own launches
# started is accepted, and it is closed with the rest at the end. The parent is
# compared by process id: the temporary folder can be spelled as a short path, so
# executable paths do not compare reliably.
function Get-SharedWindowProcess {
    $parents = @($script:started | ForEach-Object { $_.Id })
    $entry = Get-CimInstance Win32_Process -Filter "CommandLine LIKE '%--window-host%'" -ErrorAction SilentlyContinue |
        Where-Object { $parents -contains [int]$_.ParentProcessId } | Select-Object -First 1
    if (!$entry) { return $null }
    $process = Get-Process -Id $entry.ProcessId -ErrorAction SilentlyContinue
    if ($process -and !($script:started | Where-Object { $_.Id -eq $process.Id })) { $script:started += $process }
    return $process
}

# The process whose window shows this launch: its own for a request it handles
# itself (rejected arguments, command files), otherwise the shared window.
function Get-WindowOwner($Child) {
    $Child.Refresh()
    if ($Child.HasExited) { return $null }
    if ($Child.MainWindowHandle -ne [IntPtr]::Zero) { return $Child }
    return Get-SharedWindowProcess
}

function Close-SharedWindow {
    $window = Get-SharedWindowProcess
    if (!$window -or $window.HasExited -or $window.MainWindowHandle -eq [IntPtr]::Zero -or !$window.CloseMainWindow()) {
        throw 'Shared window lost'
    }
    if (!$window.WaitForExit(20000)) { throw 'Shared window did not close' }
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
        # Prompts are answered in the window that shows this launch.
        $Owner = Get-WindowOwner $Child
        if (!$Owner) { continue }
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

function Start-PlainSftp {
    Write-Host 'Checking SFTP address without a role file'
    $child = Start-Process -FilePath $App -ArgumentList ('"sftp://files@127.0.0.1:' + $Port + '/한 글/"') -PassThru
    [void]$child.get_Handle()
    $script:started += $child
    return $child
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
        if ($answered) { continue }
        $Owner = Get-WindowOwner $Child
        if (!$Owner) { continue }
        $Owner.Refresh()
        if ($Owner.HasExited -or $Owner.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        try {
            $window = [System.Windows.Automation.AutomationElement]::FromHandle($Owner.MainWindowHandle)
            if (!(Test-FixtureControl $Owner $window $window)) { continue }
            $controls = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)
            if (!($controls | Where-Object { $_.Current.Name -match '^(Telnet is not encrypted|Telnet은 암호화되지 않습니다)$' })) { continue }
            if (!$Button) { throw 'The plaintext warning was shown again after it was accepted' }
            $target = $controls | Where-Object {
                $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                $_.Current.Name -match $Button -and !$_.Current.IsOffscreen
            } | Select-Object -First 1
            if (!$target -or !$target.Current.IsEnabled -or !(Test-FixtureControl $Owner $window $target)) { continue }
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

# Reads controls from the window that shows $Child, checking that it belongs to the test.
function Get-FixtureControls($Child) {
    $Owner = Get-WindowOwner $Child
    if (!$Owner) { throw 'The window under test is gone' }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($Owner.MainWindowHandle)
    if (!(Test-FixtureControl $Owner $window $window)) { throw 'The window does not belong to this test' }
    return @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
}

function Wait-FixtureControl($Child, $Type, [string]$Pattern, [int]$Seconds = 20) {
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    $seen = @()
    while ([datetime]::UtcNow -lt $deadline) {
        try {
            $matching = @(Get-FixtureControls $Child | Where-Object { $_.Current.ControlType -eq $Type })
            $seen = @($matching | ForEach-Object { $_.Current.Name })
            $found = $matching | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1
            if ($found) { return $found }
        }
        catch {
            $cause = $_.Exception.GetBaseException()
            if ($cause -isnot [System.Windows.Automation.ElementNotAvailableException] -and
                $cause -isnot [System.Runtime.InteropServices.COMException]) { throw }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "No $($Type.ProgrammaticName) matches '$Pattern'. Present: $($seen -join ', ')"
}

function Wait-TreeItem($Child, [string]$Pattern) {
    return Wait-FixtureControl $Child ([System.Windows.Automation.ControlType]::TreeItem) $Pattern
}

function Set-Expanded($Control, [bool]$Expanded) {
    $expansion = $Control.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($Expanded) { $expansion.Expand() } else { $expansion.Collapse() }
}

# The tree only exposes rows near the viewport, so scroll before looking for a late row.
function Move-TreeToEnd($Child) {
    $item = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent((Wait-TreeItem $Child '.'))
    $scroll = $null
    while ($item -and !$item.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$scroll)) {
        $item = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item)
    }
    if (!$scroll) { throw 'The folder tree cannot be scrolled' }
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
}

function Send-FixtureEnter($Child, $Control) {
    Add-Type -AssemblyName System.Windows.Forms
    $name = $Control.Current.Name
    $Control.SetFocus()
    Start-Sleep -Milliseconds 300
    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
    if ($focused.Current.ProcessId -ne (Get-WindowOwner $Child).Id -or $focused.Current.Name -ne $name) {
        throw "Could not confirm focus on '$name'"
    }
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
}

# Issue #97: an opened folder must show its child folders in both trees.
function Test-FolderTrees($Child) {
    $button = [System.Windows.Automation.ControlType]::Button
    $remote = '^(원격 폴더 트리|Remote folder tree)$'
    Set-Expanded (Wait-FixtureControl $Child $button $remote) $true
    [void](Wait-TreeItem $Child '^/$')
    # Local work leaves the remote tree alone but makes the runtime collect, as ordinary
    # use does between opening the panel and opening a folder.
    for ($count = 0; $count -lt 20; $count++) {
        (Wait-FixtureControl $Child $button '^(로컬 새로 고침|Refresh local folder)$').GetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 100
    }
    Set-Expanded (Wait-TreeItem $Child '^/$') $true
    foreach ($name in 'logs', 'many', '백업') { [void](Wait-TreeItem $Child "^$name$") }
    Write-Host 'Pass remote root shows its folders'

    Set-Expanded (Wait-TreeItem $Child '^/$') $false
    Start-Sleep -Seconds 1
    Set-Expanded (Wait-TreeItem $Child '^/$') $true
    [void](Wait-TreeItem $Child '^logs$')
    Set-Expanded (Wait-TreeItem $Child '^logs$') $true
    [void](Wait-TreeItem $Child '^archive$')
    Write-Host 'Pass collapse, expand again and open a subfolder'

    (Wait-FixtureControl $Child $button '^(원격 새로 고침|Refresh remote folder)$').GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 2
    [void](Wait-TreeItem $Child '^archive$')
    Set-Expanded (Wait-TreeItem $Child '^logs$') $false
    Write-Host 'Pass refresh keeps open folders'

    # 300 folders: 256 on the first page, 44 after the last row is invoked.
    Set-Expanded (Wait-TreeItem $Child '^many$') $true
    [void](Wait-TreeItem $Child '^folder-000$')
    Move-TreeToEnd $Child
    $more = '^(다음 폴더 44개 표시|Show next 44 folders)$'
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        try { $next = Wait-FixtureControl $Child ([System.Windows.Automation.ControlType]::TreeItem) $more 3; break }
        catch { if ($attempt -eq 4) { throw }; Move-TreeToEnd $Child }
    }
    Send-FixtureEnter $Child $next
    Start-Sleep -Seconds 1
    Move-TreeToEnd $Child
    [void](Wait-TreeItem $Child '^folder-299$')
    Write-Host 'Pass the second page of folders'
    Set-Expanded (Wait-FixtureControl $Child $button $remote) $false

    Set-Expanded (Wait-FixtureControl $Child $button '^(로컬 폴더 트리|Local folder tree)$') $true
    Set-Expanded (Wait-TreeItem $Child '^[A-Z]:\\$') $true
    [void](Wait-TreeItem $Child '^[^/:]+$')
    Write-Host 'Pass local root shows its folders'
}

try {
    if ($FolderTree) {
        $files = Start-PlainSftp
        Wait-FixtureSession $files listed
        Test-FolderTrees $files
        Close-SharedWindow
        Wait-FixtureSession $files '' 0 -ExitOnly
        return
    }
    $terminal = Start-FixtureSession terminal '' ssh
    Wait-FixtureSession $terminal terminal-open
    # Every launch is a tab in the shared window and has no window of its own. Each
    # process ends with its own tab, in either order, and leaves the others alone.
    $files = Start-FixtureSession files '' sftp
    Wait-FixtureSession $files listed
    foreach ($launch in $terminal, $files) {
        $launch.Refresh()
        if ($launch.HasExited -or $launch.MainWindowHandle -ne [IntPtr]::Zero) { throw 'A launch did not join the shared window' }
    }
    # The first launch ends first. The second keeps its tab and its process.
    New-Item -ItemType File -Path (Join-Path $Root 'logout-now') | Out-Null
    Wait-FixtureSession $terminal '' 0 -ExitOnly
    Start-Sleep -Seconds 2
    $files.Refresh()
    if ($files.HasExited) { throw 'One tab ending in the shared window ended another launch' }
    Close-SharedWindow
    Wait-FixtureSession $files '' 0 -ExitOnly

    # The later launch ends first. The earlier one keeps its tab and its process.
    $manual = Start-FixtureSession manual
    Wait-FixtureSession $manual manual
    $logout = Start-FixtureSession logout
    Wait-FixtureSession $logout '' 0
    if (!(Test-Path -LiteralPath (Join-Path $Root logout))) { throw 'Logout was not observed' }
    # A tab added to an existing window reports a refused terminal as its own result.
    foreach ($case in 'pty-denied', 'shell-denied') {
        Wait-FixtureSession (Start-FixtureSession $case) '' 8 60
        if (!(Test-Path -LiteralPath (Join-Path $Root $case))) { throw "Missing server evidence for joined $case" }
        Remove-Item -LiteralPath (Join-Path $Root $case)
    }
    # An SFTP address given to the plain executable, with no .role file, joins the
    # window as a file-only tab: host key, sign-in, then the remote listing.
    Remove-Item -LiteralPath (Join-Path $Root 'listed')
    $plainFiles = Start-PlainSftp
    Wait-FixtureSession $plainFiles listed
    $manual.Refresh()
    $plainFiles.Refresh()
    if ($manual.HasExited -or $plainFiles.HasExited) { throw 'Shared window lost a tab that was still open' }
    Close-SharedWindow
    Wait-FixtureSession $manual '' 0 -ExitOnly
    Wait-FixtureSession $plainFiles '' 0 -ExitOnly
    # The same address as the very first launch starts the window itself.
    Remove-Item -LiteralPath (Join-Path $Root 'listed')
    $plainFiles = Start-PlainSftp
    Wait-FixtureSession $plainFiles listed
    Close-SharedWindow
    Wait-FixtureSession $plainFiles '' 0 -ExitOnly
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
