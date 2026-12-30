param([string]$App, [string]$Root, [int]$Port, [string]$Pin, [int]$TelnetPort, [switch]$FolderTree)
# Called by loopback_launch.py with a temporary server and identity.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$started = @()

function Start-FixtureSession([string]$UserName, [string]$Command, [string]$Role,
                              [string]$Executable = $App, [string]$Identity = 'identity') {
    $arguments = "-ssh $UserName@127.0.0.1 -P $Port -i `"$Root\$Identity`""
    if ($Command) {
        $file = Join-Path $Root 'command.txt'
        Set-Content -LiteralPath $file -Value $Command -Encoding ascii
        $arguments += " -m `"$file`""
    }
    Write-Host "Checking $UserName $Command"
    $path = $Executable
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

function Start-PlainSftp([string]$UserName = 'files') {
    Write-Host 'Checking SFTP address without a role file'
    $child = Start-Process -FilePath $App -ArgumentList ('"sftp://' + $UserName + '@127.0.0.1:' + $Port + '/한 글/"') -PassThru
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
# With $TreeId, only the controls inside that folder tree.
function Get-FixtureControls($Child, [string]$TreeId) {
    $Owner = Get-WindowOwner $Child
    if (!$Owner) { throw 'The window under test is gone' }
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($Owner.MainWindowHandle)
    if (!(Test-FixtureControl $Owner $window $window)) { throw 'The window does not belong to this test' }
    $scope = $window
    if ($TreeId) {
        $scope = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $TreeId)))
        if (!$scope) { return @() }
    }
    return @($scope.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
}

function Wait-FixtureControl($Child, $Type, [string]$Pattern, [int]$Seconds = 20, [string]$TreeId) {
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    $seen = @()
    while ([datetime]::UtcNow -lt $deadline) {
        try {
            $matching = @(Get-FixtureControls $Child $TreeId | Where-Object { $_.Current.ControlType -eq $Type })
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

function Wait-TreeItem($Child, [string]$Pattern, [string]$TreeId = 'RemoteDirectoryTree', [int]$Seconds = 20) {
    return Wait-FixtureControl $Child ([System.Windows.Automation.ControlType]::TreeItem) $Pattern $Seconds $TreeId
}

function Get-TreeNames($Child, [string]$TreeId = 'RemoteDirectoryTree') {
    for ($attempt = 0; ; $attempt++) {
        try {
            return @(Get-FixtureControls $Child $TreeId | Where-Object {
                $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::TreeItem
            } | ForEach-Object { $_.Current.Name })
        }
        catch {
            $cause = $_.Exception.GetBaseException()
            if ($attempt -ge 9 -or ($cause -isnot [System.Windows.Automation.ElementNotAvailableException] -and
                $cause -isnot [System.Runtime.InteropServices.COMException])) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

# Watches for a while, because an unwanted row would arrive late. The tree must keep
# showing its root, so an unreadable tree does not count as a pass.
function Assert-NoTreeItem($Child, [string]$Pattern, [int]$Seconds = 3) {
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    do {
        $names = @(Get-TreeNames $Child)
        if ($names -notcontains '/') { throw "The remote tree lost its root. Present: $($names -join ', ')" }
        $unwanted = @($names | Where-Object { $_ -match $Pattern })
        if ($unwanted) { throw "Unexpected folder rows: $($unwanted -join ', ')" }
        Start-Sleep -Milliseconds 200
    } while ([datetime]::UtcNow -lt $deadline)
}

function Wait-FixtureFile([string]$Name, [int]$Seconds = 15) {
    $deadline = [datetime]::UtcNow.AddSeconds($Seconds)
    while (!(Test-Path -LiteralPath (Join-Path $Root $Name))) {
        if ([datetime]::UtcNow -ge $deadline) { throw "The server never reported '$Name'" }
        Start-Sleep -Milliseconds 100
    }
}

function Set-FixtureFlag([string]$Name, [bool]$Present) {
    $path = Join-Path $Root $Name
    if ($Present) { New-Item -ItemType File -Path $path | Out-Null } else { Remove-Item -LiteralPath $path }
}

function Invoke-RemoteRefresh($Child) {
    $deadline = [datetime]::UtcNow.AddSeconds(15)
    while ($true) {
        $refresh = Wait-FixtureControl $Child ([System.Windows.Automation.ControlType]::Button) '^(원격 새로 고침|Refresh remote folder)$'
        if ($refresh.Current.IsEnabled) { break }
        if ([datetime]::UtcNow -ge $deadline) { throw 'Remote refresh stayed disabled' }
        Start-Sleep -Milliseconds 200
    }
    $refresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Select-FixtureTab($Child, [int]$Index) {
    $tabs = @(Get-FixtureControls $Child | Where-Object {
        $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::TabItem })
    if ($tabs.Count -le $Index) { throw "Expected a tab at index $Index, found $($tabs.Count)" }
    $tabs[$Index].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Set-Expanded($Control, [bool]$Expanded) {
    $expansion = $Control.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($Expanded) { $expansion.Expand() } else { $expansion.Collapse() }
}

# The folder tree is shown from the menu behind the three dots. A menu can be a window of its own,
# so its row is looked up among all windows of the process under test.
function Show-FolderTree($Child, [string]$Side, [string]$TreeId) {
    $names = if ($Side -eq 'remote') { @('원격', 'Remote') } else { @('로컬', 'Local') }
    $more = Wait-FixtureControl $Child ([System.Windows.Automation.ControlType]::Button) "^($($names[0]) 더 보기|$($names[1]) more actions)$"
    # A button that opens a menu offers only Invoke to UI Automation.
    $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $condition = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, (Get-WindowOwner $Child).Id)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $TreeId)))
    $deadline = [datetime]::UtcNow.AddSeconds(15)
    while (!($item = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
                [System.Windows.Automation.TreeScope]::Descendants, $condition))) {
        if ([datetime]::UtcNow -ge $deadline) { throw "The menu never showed $TreeId" }
        Start-Sleep -Milliseconds 200
    }
    $toggle = $item.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) { $toggle.Toggle() }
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
    Show-FolderTree $Child remote RemoteTreeItem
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

    Invoke-RemoteRefresh $Child
    Start-Sleep -Seconds 2
    [void](Wait-TreeItem $Child '^archive$')
    Set-Expanded (Wait-TreeItem $Child '^logs$') $false
    Write-Host 'Pass refresh keeps open folders'
}

# Opens /slow in a fresh tree and returns once the server is holding that reading.
function Start-HeldLoad($Child, [int]$Number) {
    Set-FixtureFlag hold $true
    Set-Expanded (Wait-TreeItem $Child '^slow$') $true
    Wait-FixtureFile "slow-$Number"
}

# Closes the loaded /slow and rebuilds the tree, so that opening it reads it again.
function Reset-SlowFolder($Child) {
    Set-Expanded (Wait-TreeItem $Child '^slow$') $false
    Invoke-RemoteRefresh $Child
    Start-Sleep -Seconds 2
    Assert-NoTreeItem $Child '^listing-' 1
}

# A refresh replaces the tree while a folder is still being read. The old reading must
# not reach the new tree, and the folder must be read again.
function Test-DiscardedLoads($Child) {
    Start-HeldLoad $Child 1
    Invoke-RemoteRefresh $Child
    Start-Sleep -Milliseconds 500
    Set-FixtureFlag hold $false
    [void](Wait-TreeItem $Child '^listing-2$')
    Assert-NoTreeItem $Child '^listing-1$'
    Write-Host 'Pass refresh discards a pending load and reads the open folder again'

    Reset-SlowFolder $Child
    Start-HeldLoad $Child 3
    Set-Expanded (Wait-TreeItem $Child '^slow$') $false
    Invoke-RemoteRefresh $Child
    Start-Sleep -Milliseconds 500
    Set-FixtureFlag hold $false
    [void](Wait-TreeItem $Child '^slow$')
    Assert-NoTreeItem $Child '^listing-'
    if (Test-Path -LiteralPath (Join-Path $Root 'slow-4')) { throw 'A closed folder was read again' }
    Set-Expanded (Wait-TreeItem $Child '^slow$') $true
    [void](Wait-TreeItem $Child '^listing-4$')
    Assert-NoTreeItem $Child '^listing-3$' 1
    Write-Host 'Pass a folder closed during its load is read again when reopened'
}

function Test-ReadError($Child) {
    $message = '^(폴더를 읽을 수 없음|Cannot read folder) · .'
    Set-FixtureFlag deny $true
    Set-Expanded (Wait-TreeItem $Child '^denied$') $true
    [void](Wait-TreeItem $Child $message)
    Assert-NoTreeItem $Child '^recovered$' 1
    # A second failure replaces the first error row. Wait for the new reading to finish,
    # because the old row is still there when the folder opens.
    Set-Expanded (Wait-TreeItem $Child '^denied$') $false
    Start-Sleep -Milliseconds 500
    Set-Expanded (Wait-TreeItem $Child '^denied$') $true
    Start-Sleep -Seconds 2
    [void](Wait-TreeItem $Child $message)
    Set-FixtureFlag deny $false
    Set-Expanded (Wait-TreeItem $Child '^denied$') $false
    Start-Sleep -Milliseconds 500
    Set-Expanded (Wait-TreeItem $Child '^denied$') $true
    [void](Wait-TreeItem $Child '^recovered$')
    Assert-NoTreeItem $Child $message 1
    Set-Expanded (Wait-TreeItem $Child '^denied$') $false
    Write-Host 'Pass read errors are shown, also twice in a row, and reopening retries'
}

# Every tab has its own file panel. A load that ends while another session is shown must
# stay in the tab that started it.
function Test-SessionSwitch($Child) {
    Reset-SlowFolder $Child
    Start-HeldLoad $Child 5
    Remove-Item -LiteralPath (Join-Path $Root 'listed')
    $second = Start-PlainSftp second
    Wait-FixtureSession $second listed
    Show-FolderTree $second remote RemoteTreeItem
    Set-Expanded (Wait-TreeItem $second '^/$') $true
    [void](Wait-TreeItem $second '^second-only$')
    Set-FixtureFlag hold $false
    Assert-NoTreeItem $second '^(slow|logs|listing-.*)$'
    Select-FixtureTab $Child 0
    [void](Wait-TreeItem $Child '^listing-5$')
    Assert-NoTreeItem $Child '^second-only$' 1
    Set-Expanded (Wait-TreeItem $Child '^slow$') $false
    Write-Host 'Pass a pending load stays in its own session tab'
    return $second
}

function Test-FolderPages($Child) {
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
}

# Compares with the disk, so an error row or a row of another tree cannot pass.
function Test-LocalTree($Child) {
    $tree = 'LocalDirectoryTree'
    Show-FolderTree $Child local LocalTreeItem
    $drive = Wait-TreeItem $Child '^[A-Z]:\\$' $tree
    $path = $drive.Current.Name
    $folders = @(Get-ChildItem -LiteralPath $path -Directory -Force |
        Where-Object { !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | ForEach-Object { $_.Name })
    if (!$folders) { throw "No folders in $path to compare with" }
    Set-Expanded $drive $true
    [void](Wait-TreeItem $Child ('^(' + (($folders | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')$') $tree)
    $shown = @(Get-TreeNames $Child $tree | Where-Object { $_ -ne $path })
    $unknown = @($shown | Where-Object { $folders -notcontains $_ })
    if (!$shown -or $unknown) { throw "Local rows that are not folders of ${path}: $($unknown -join ', ')" }
    Write-Host "Pass local root shows its folders: $($shown -join ', ')"
}

# Issue #202: Alt+Tab and the taskbar must always show "sutty", whatever the sessions
# call themselves. Watches every top-level window of the test's process tree, so a failure
# names the window that caused it. Only visible windows are read, and nothing is sent.
function Test-WindowTitle {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public sealed class SuttyTitleWatch {
    private delegate bool EnumProcedure(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProcedure procedure, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    private readonly HashSet<uint> _processes;
    private readonly HashSet<string> _seen = new HashSet<string>();
    private readonly List<string> _switcher = new List<string>();
    private readonly List<string> _other = new List<string>();
    private readonly Thread _thread;
    private volatile bool _stop;
    private Exception _error;
    public int Samples;
    public string[] Switcher { get { return _switcher.ToArray(); } }
    public string[] Other { get { return _other.ToArray(); } }

    public SuttyTitleWatch(uint[] processes) {
        _processes = new HashSet<uint>(processes);
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
    }

    public void Stop() {
        _stop = true;
        _thread.Join();
        if (_error != null) throw new InvalidOperationException("Title watch failed", _error);
    }

    private void Run() {
        try {
            while (!_stop) { EnumWindows(Read, IntPtr.Zero); Samples++; Thread.Sleep(15); }
        }
        catch (Exception error) { _error = error; }
    }

    private bool Read(IntPtr window, IntPtr data) {
        uint process;
        GetWindowThreadProcessId(window, out process);
        if (!_processes.Contains(process) || !IsWindowVisible(window)) return true;
        var title = new StringBuilder(512);
        var name = new StringBuilder(256);
        GetWindowTextW(window, title, title.Capacity);
        GetClassNameW(window, name, name.Capacity);
        int cloaked, style = GetWindowLongW(window, -20); // GWL_EXSTYLE
        if (DwmGetWindowAttribute(window, 14, out cloaked, 4) != 0) cloaked = 0; // DWMWA_CLOAKED
        // The windows Alt+Tab and the taskbar list: WS_EX_APPWINDOW, or neither owned nor a tool window.
        bool listed = cloaked == 0 && ((style & 0x40000) != 0 ||
            (GetWindow(window, 4) == IntPtr.Zero && (style & 0x80) == 0));
        string entry = window.ToInt64() + "|" + title;
        if (_seen.Add(listed + entry))
            (listed ? _switcher : _other).Add(entry + "|" + name + "|PID " + process);
        return true;
    }
}
'@
    $users = 'title-1', 'title-2', 'title-3'
    $launches = @()
    foreach ($user in $users) {
        $launch = Start-FixtureSession $user
        $launches += $launch
        Wait-FixtureSession $launch $user
    }
    # The tabs keep following the first name each shell reported.
    for ($index = 0; $index -lt $users.Count; $index++) {
        [void](Wait-FixtureControl $launches[0] ([System.Windows.Automation.ControlType]::TabItem) "^$($users[$index])-0\b")
    }

    $owner = Get-WindowOwner $launches[0]
    if (!$owner) { throw 'The window under test is gone' }
    # WebView2 and console hosts are descendants with windows of their own.
    $processes = @([uint32]$owner.Id)
    $all = @(Get-CimInstance Win32_Process)
    for ($index = 0; $index -lt $processes.Count; $index++) {
        $processes += @($all | Where-Object { $_.ParentProcessId -eq $processes[$index] -and
            $processes -notcontains $_.ProcessId } | ForEach-Object { [uint32]$_.ProcessId })
    }
    $watch = [SuttyTitleWatch]::new([uint32[]]$processes)
    try {
        $until = [datetime]::UtcNow.AddSeconds(12)
        for ($index = 0; [datetime]::UtcNow -lt $until; $index++) {
            Select-FixtureTab $launches[0] ($index % $users.Count)
            Start-Sleep -Milliseconds 400
        }
    }
    finally { $watch.Stop() }
    Write-Host "Window titles in $($watch.Samples) samples. Listed: $($watch.Switcher -join '; '). Other: $($watch.Other -join '; ')"
    $wanted = "$($owner.MainWindowHandle.ToInt64())|sutty|"
    if ($watch.Samples -lt 50) { throw 'Too few title samples' }
    if ($watch.Switcher.Count -ne 1 -or
        !$watch.Switcher[0].StartsWith($wanted, [StringComparison]::Ordinal)) {
        throw "Alt+Tab would show more than one fixed 'sutty': $($watch.Switcher -join '; ')"
    }
    $name = [System.Windows.Automation.AutomationElement]::FromHandle($owner.MainWindowHandle).Current.Name
    if ($name -cne 'sutty') { throw "Unexpected accessible window name '$name'" }
    New-Item -ItemType File -Path (Join-Path $Root 'titles-done') | Out-Null
    foreach ($launch in $launches) { Wait-FixtureSession $launch '' 0 -ExitOnly }
    Write-Host 'Pass the window title stays sutty while three sessions rename themselves'
}

try {
    if ($FolderTree) {
        $files = Start-PlainSftp
        Wait-FixtureSession $files listed
        Test-FolderTrees $files
        Test-DiscardedLoads $files
        Test-ReadError $files
        $second = Test-SessionSwitch $files
        Test-FolderPages $files
        Test-LocalTree $files
        Close-SharedWindow
        Wait-FixtureSession $files '' 0 -ExitOnly
        Wait-FixtureSession $second '' 0 -ExitOnly
        return
    }

    # No role files. Both names must reach a real PTY with the same PEM and arguments.
    $renamed = Join-Path $Root 'putty.exe'
    Copy-Item -LiteralPath $App -Destination $renamed
    if ((Get-FileHash -LiteralPath $renamed).Hash -ne (Get-FileHash -LiteralPath $App).Hash) {
        throw 'Renamed executable differs from the candidate'
    }
    $index = 0
    foreach ($candidate in $App, $renamed) {
        if (Test-Path -LiteralPath "$candidate.role") { throw 'Unexpected role file for direct SSH' }
        $index++
        $direct = Start-FixtureSession ec2-user -Executable $candidate -Identity '테스트 키.pem'
        Wait-FixtureSession $direct '' 0 60
        if (!(Test-Path -LiteralPath (Join-Path $Root "direct-shell-$index"))) {
            throw 'No authenticated direct SSH PTY observed for this executable'
        }
        # The caller has its result. The tab stays, so the window is still there to be closed.
        Close-SharedWindow
        Write-Host "Direct SSH PEM and PTY passed for $(Split-Path -Leaf $candidate)"
    }
    # The ordinary fixture identity is valid for other users but not this one.
    Wait-FixtureSession (Start-FixtureSession ec2-user -Executable $renamed) '' 6 60
    if (!(Test-Path -LiteralPath (Join-Path $Root 'direct-rejected'))) {
        throw 'Renamed launch did not present the unregistered key'
    }

    $terminal = Start-FixtureSession terminal '' ssh
    Wait-FixtureSession $terminal terminal-open
    # Every launch is a tab in the shared window and has no window of its own. Each
    # process ends with its own session, in either order, and leaves the others alone.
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
    Wait-FixtureSession (Start-FixtureSession command long) '' 0 100 -ResultDialog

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
        # fixture ends the session, which ends the caller with exit code 0 and keeps the tab.
        Wait-TelnetLaunch (Start-TelnetLaunch $telnet) '^(이해했으며 연결|I understand, connect)$' 0
        if ($script:telnetBeforeAnswer -ne 0) { throw 'Telnet connected before the warning was answered' }
        Assert-TelnetConnections 1 'accepted warning'
        # The acceptance is remembered. The address form reaches the same endpoint.
        Wait-TelnetLaunch (Start-TelnetLaunch "telnet://127.0.0.1:$TelnetPort/") '' 0
        Assert-TelnetConnections 2 'remembered acceptance'
    }
    # The tabs of ended sessions are still there. The titles are checked in a window of their own.
    Close-SharedWindow
    Test-WindowTitle
}
finally {
    foreach ($child in $started) {
        try {
            if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        } finally { $child.Dispose() }
    }
}
