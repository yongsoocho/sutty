# Run in a disposable Windows user profile. Trust the actual publisher through the normal OS policy.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PreviousPackage,
    [Parameter(Mandatory)][string]$CandidatePackage,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$PreviousSha256,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$CandidateSha256,
    [Parameter(Mandatory)][string]$ExpectedPublisher,
    [switch]$LaunchWindow,
    [switch]$RequireStartupReady,
    [string]$ProfileProbeDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packageName = '7f1b349a-3ed4-42cc-a98d-f68091d3cacf'

function Read-VerifiedPackage([string]$Path, [string]$Digest) {
    $file = Get-Item -LiteralPath $Path
    if ($file.Extension -ne '.msix' -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $Digest) {
        throw 'The selected MSIX does not match the expected SHA-256.'
    }
    # Add-AppxPackage enforces the OS trust chain. Never install a certificate here.
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if (-not $zip.GetEntry('AppxSignature.p7x')) { throw 'Package signature is missing.' }
        $stream = $zip.GetEntry('AppxManifest.xml').Open()
        try {
            $manifest = New-Object Xml.XmlDocument
            $manifest.XmlResolver = $null
            $reader = [Xml.XmlReader]::Create($stream)
            try { $manifest.Load($reader) } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    $identity = $manifest.Package.Identity
    if ($identity.Name -cne $packageName -or $identity.Publisher -cne $ExpectedPublisher -or
        $identity.ProcessorArchitecture -ne 'x64') { throw 'Unexpected package name, publisher or architecture.' }
    [pscustomobject]@{ Path = $file.FullName; Version = [version]$identity.Version; Hash = $Digest.ToLowerInvariant() }
}

function Assert-Installed([version]$Version) {
    $installed = @(Get-AppxPackage -Name $packageName)
    if ($installed.Count -ne 1 -or $installed[0].Publisher -cne $ExpectedPublisher -or
        $installed[0].Version -ne $Version -or $installed[0].Architecture -ne 'X64') {
        throw 'Windows did not register the expected package identity and version.'
    }
    return $installed[0]
}

if ($LaunchWindow) { Add-Type -Path (Join-Path $PSScriptRoot 'SuttyTestActivation.cs') }

function Test-VisibleSavedHost($App) {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    if ($RequireStartupReady) { Add-Type -AssemblyName System.Windows.Forms }
    $automation = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    $names = [System.Windows.Automation.OrCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Hosts'),
        [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, '호스트'))
    $all = [System.Windows.Automation.Condition]::TrueCondition
    $freshSession = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button),
        [System.Windows.Automation.OrCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Start fresh'),
            [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, '새로 시작')))
    $opened = $false
    $lastInvoke = [DateTime]::MinValue
    $seen = @{}
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $App.Refresh()
        if ($App.HasExited) { throw 'Sutty exited during the saved Hosts UI check.' }
        if ($App.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Test window disappeared.' }
        $window = $automation::FromHandle($App.MainWindowHandle)
        if ($window.Current.ProcessId -ne $App.Id) { throw 'Test window ownership changed.' }
        # Closing the initial window persists its local tab. On the next launch,
        # the workspace restore dialog owns input even though the rail is in UIA.
        $fresh = $window.FindFirst($scope, $freshSession)
        if ($fresh -and $fresh.Current.ProcessId -eq $App.Id -and $fresh.Current.IsEnabled -and -not $fresh.Current.IsOffscreen) {
            $fresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $seen['workspace restore dismissed'] = $true
            $opened = $false
            Start-Sleep -Milliseconds 250
            continue
        }
        # Invoke the actual navigation command, including when workspace restore has
        # selected the item but closed its supporting pane.
        if (([DateTime]::UtcNow - $lastInvoke).TotalSeconds -ge 2) {
            foreach ($item in $window.FindAll($scope, $names)) {
                if ($RequireStartupReady -and $item.Current.AutomationId -ne 'Sutty.StartupReady.Hosts') { continue }
                if ($item.Current.ProcessId -ne $App.Id -or $item.Current.IsOffscreen -or -not $item.Current.IsEnabled) { continue }
                $seen['navigation ready'] = $true
                if ($RequireStartupReady -and $opened -and $item.Current.IsKeyboardFocusable -and
                    $env:RUNNER_ENVIRONMENT -eq 'github-hosted' -and
                    [SuttyTestActivation]::SetForegroundWindow($App.MainWindowHandle)) {
                    # Exercise the real accelerator on the disposable CI desktop only.
                    # Never send keys to a terminal or another application.
                    $item.SetFocus()
                    Start-Sleep -Milliseconds 150
                    $focused = $automation::FocusedElement
                    if ($focused -and $focused.Current.ProcessId -eq $App.Id -and
                        $focused.Current.AutomationId -eq 'Sutty.StartupReady.Hosts' -and
                        $item.Current.HasKeyboardFocus -and !$App.HasExited -and
                        [SuttyTestActivation]::GetForegroundWindow() -eq $App.MainWindowHandle) {
                        [System.Windows.Forms.SendKeys]::SendWait('%2')
                        $seen['Hosts accelerator'] = $true
                        $lastInvoke = [DateTime]::UtcNow
                        break
                    }
                }
                $pattern = $null
                if ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
                    $pattern.Invoke()
                } elseif ($item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
                    # Select() on a selected item is a no-op even if the pane has closed.
                    if ($opened -and $pattern.Current.IsSelected) {
                        $homeCondition = [System.Windows.Automation.OrCondition]::new(
                            [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, 'Home'),
                            [System.Windows.Automation.PropertyCondition]::new($automation::NameProperty, '홈'))
                        foreach ($homeItem in $window.FindAll($scope, $homeCondition)) {
                            $select = $null
                            if ($homeItem.Current.ProcessId -eq $App.Id -and $homeItem.Current.IsEnabled -and -not $homeItem.Current.IsOffscreen -and
                                $homeItem.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$select)) {
                                $select.Select()
                                $seen['home reselected'] = $true
                                $opened = $false
                                break
                            }
                        }
                        if (-not $opened) { break }
                    }
                    $pattern.Select()
                } else { continue }
                $opened = $true
                $lastInvoke = [DateTime]::UtcNow
                break
            }
        }
        if ($opened) {
            $aliasVisible = $false
            $endpointVisible = $false
            # WebView2 can host a separate UIA fragment. Prefer the native list
            # containing keyboard focus when the root walk cannot reach siblings.
            $searchRoot = $window
            $node = $automation::FocusedElement
            for ($depth = 0; $node -and $depth -lt 18; $depth++) {
                if ($node.Current.ProcessId -ne $App.Id) { break }
                if ($node.Current.AutomationId -eq 'Sutty.Hosts.List') {
                    $searchRoot = $node
                    $seen['focused Hosts list'] = $true
                    break
                }
                $node = [System.Windows.Automation.TreeWalker]::RawViewWalker.GetParent($node)
            }
            foreach ($element in $searchRoot.FindAll($scope, $all)) {
                $info = $element.Current
                if ($info.AutomationId -in @('RightPanelHost','RightPanel','RightPanelBorder','SessionHost','LeftNav','FullPageHost')) {
                    $seen[$info.AutomationId] = $true
                }
                $name = [string]$info.Name
                $hasAlias = $name.Contains('MSIX retention fixture')
                $hasEndpoint = $name.Contains('retention.invalid')
                if ($info.AutomationId -in @('SearchBox','SavedHeader','PrimaryActionButton','EmptyState','StoreErrorState')) {
                    $seen[$info.AutomationId] = $true
                }
                if ($name -in @('보조 패널 닫기','Close side panel')) { $seen['supporting pane'] = $true }
                if ($name -in @('저장 호스트','SAVED HOSTS')) { $seen['saved header'] = $true }
                if ($name -in @('호스트 검색...','Search hosts...')) { $seen['host search'] = $true }
                if ($name -in @('접속 기록이 없습니다','No hosts found')) { $seen['empty list'] = $true }
                if ($name -in @('호스트 저장소를 열 수 없습니다','Host storage is unavailable')) { $seen['store error'] = $true }
                if ($hasAlias -or $hasEndpoint) {
                    $seen['fixture in tree'] = $true
                    if ($info.IsOffscreen) {
                        $scroll = $null
                        if ($element.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scroll)) {
                            $scroll.ScrollIntoView()
                        }
                    } else {
                        $aliasVisible = $aliasVisible -or $hasAlias
                        $endpointVisible = $endpointVisible -or $hasEndpoint
                    }
                }
            }
            if ($aliasVisible -and $endpointVisible) {
                Write-Host 'The installed Hosts pane exposed the saved profile name and its expected endpoint.'
                return
            }
        }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "The installed Hosts pane did not expose the saved profile (navigation=$opened, controls=$($seen.Keys -join ', '))."
}

function Test-Window($Package, [switch]$CheckSavedHost, [switch]$Previous) {
    $exe = Join-Path $Package.InstallLocation 'sutty.exe'
    if ($Previous -and !(Test-Path -LiteralPath $exe)) {
        $exe = Join-Path $Package.InstallLocation 'sutty.UI.exe'
    }
    $app = $null
    $ready = $false
    $start = Get-Date
    $appId = [SuttyTestActivation]::Launch($Package.PackageFamilyName + '!App')
    $candidate = [Diagnostics.Process]::GetProcessById($appId)
    try {
        [void]$candidate.get_Handle()
        if ($candidate.StartTime -lt $start -or $candidate.Path -ne $exe) {
            throw 'Activation did not create a new process for the expected package.'
        }
        $app = $candidate
        $deadline = [DateTime]::UtcNow.AddSeconds(45)
        do {
            Start-Sleep -Milliseconds 250
            if ($app) {
                $app.Refresh()
                if ($app.HasExited) { throw "Sutty exited before showing a window (exit $($app.get_ExitCode()))." }
                $ready = $app.MainWindowHandle -ne [IntPtr]::Zero -and $app.MainWindowTitle -eq 'Sutty'
            }
        } while (-not $ready -and [DateTime]::UtcNow -lt $deadline)
        if (-not $ready) { throw 'Sutty did not show its installed native window.' }
        if ($CheckSavedHost) {
            try { Test-VisibleSavedHost $app }
            catch {
                $uiFailures.Add("Sutty $($Package.Version): $($_.Exception.Message)")
                Write-Warning $uiFailures[$uiFailures.Count - 1]
            }
        }
        if (-not $app.CloseMainWindow()) { throw 'Windows rejected the close request for the Sutty window.' }
        if (-not $app.WaitForExit(15000)) { throw 'Sutty was still running 15 seconds after the close request.' }
        $exitCode = $app.get_ExitCode()
        if ($exitCode -ne 0) { throw ('Sutty exited with code 0x{0:X8}.' -f $exitCode) }
        Write-Host "Installed Sutty $($Package.Version) opened its window and exited with code 0."
    } finally {
        if ($app) {
            if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
        }
        $candidate.Dispose()
    }
}

function Get-InstalledProfileDirectory($Package) {
    # The desktop app may be redirected to per-package AppData. Use the database
    # created by the installed window rather than letting the probe create a second one.
    $familyData = Join-Path (Join-Path $env:LOCALAPPDATA 'Packages') $Package.PackageFamilyName
    $virtual = @(Get-ChildItem -LiteralPath $familyData -Recurse -File -Filter 'sutty.db' -ErrorAction SilentlyContinue)
    if ($virtual.Count -gt 1) { throw 'Multiple packaged Sutty databases were found in the disposable profile.' }
    if ($virtual.Count -eq 1) {
        Write-Host 'Using the database created by the installed app in package data.'
        return $virtual[0].DirectoryName
    }
    if (Test-Path -LiteralPath (Join-Path $data 'sutty.db') -PathType Leaf) {
        Write-Host 'Using the database created by the installed app in external local data.'
        return $data
    }
    Write-Host 'No app database has been created yet; using the package default.'
    return '-'
}

function Update-TestPackage($Target, [version]$InstalledVersion, [switch]$Rollback) {
    # Windows can briefly retain the package after the owned window and probe exit.
    # Wait only for ERROR_PACKAGES_IN_USE. Never force other processes to close.
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        try {
            Add-AppxPackage -Path $Target.Path -ForceUpdateFromAnyVersion:$Rollback -ErrorAction Stop
            return
        } catch {
            if (($_.Exception.HResult -ne 0x80073D02 -and $_.ToString() -notmatch '0x80073D02\b') -or
                [DateTime]::UtcNow -ge $deadline) { throw }
            Write-Host 'Waiting for Windows to release the previous test package.'
            Start-Sleep -Seconds 2
            $null = Assert-Installed $InstalledVersion
            if ((Get-FileHash -LiteralPath $Target.Path).Hash -ne $Target.Hash) {
                throw 'The verified MSIX changed while waiting.'
            }
        }
    } while ($true)
}

function Test-SavedProfile($Package, [string]$Phase) {
    if (-not $ProfileProbeDirectory) { return }
    # Run the installed version's store implementations inside its Windows package identity.
    foreach ($name in @('sutty.Command.dll', 'sutty.Core.dll')) {
        Copy-Item -LiteralPath (Join-Path $Package.InstallLocation $name) -Destination (Join-Path $probeRoot $name) -Force
    }
    $receipt = Join-Path $probeRoot 'receipt.json'
    $outcome = Join-Path $probeRoot "$Phase.json"
    $harness = Join-Path $probeRoot 'sutty.Command.SelfTest.dll'
    $arguments = '"{0}" --msix-profile {1} "{2}" "{3}" "{4}" "{5}"' -f $harness, $Phase, $Package.PackageFamilyName, $receipt, $outcome, $profileDataDirectory
    Invoke-CommandInDesktopPackage -PackageFamilyName $Package.PackageFamilyName -AppId App `
        -Command (Get-Command dotnet.exe).Source -Args $arguments -PreventBreakaway
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    while (-not (Test-Path -LiteralPath $outcome -PathType Leaf)) {
        if ([DateTime]::UtcNow -ge $deadline) { throw "Packaged saved-profile check timed out during $Phase." }
        Start-Sleep -Milliseconds 200
    }
    $result = Get-Content -Raw -LiteralPath $outcome | ConvertFrom-Json
    $worker = Get-Process -Id $result.pid -ErrorAction SilentlyContinue
    if ($worker) {
        try { if (-not $worker.WaitForExit(10000)) { throw "Saved-profile check did not exit after $Phase." } }
        finally { $worker.Dispose() }
    }
    if ($result.status -cne 'pass') { throw "Packaged saved-profile check failed during $Phase ($($result.status))." }
    Write-Host "Installed Sutty $($Package.Version) passed the saved host and credential check during $Phase."
}

$previous = Read-VerifiedPackage $PreviousPackage $PreviousSha256
$candidate = Read-VerifiedPackage $CandidatePackage $CandidateSha256
if ($candidate.Version -le $previous.Version) { throw 'The candidate must be newer than the previous package.' }
$data = Join-Path $env:LOCALAPPDATA 'sutty'
if ((Get-AppxPackage -Name $packageName) -or (Test-Path -LiteralPath $data)) {
    throw 'Use a clean test profile. It already contains Sutty or its local data.'
}
$sentinel = Join-Path $data ("canary-" + [Guid]::NewGuid().ToString('N') + '.txt')
$marker = [Guid]::NewGuid().ToString('N')
$probeRoot = $null
$profileDataDirectory = '-'
$uiFailures = New-Object 'System.Collections.Generic.List[string]'

try {
    if ($ProfileProbeDirectory) {
        $source = Get-Item -LiteralPath $ProfileProbeDirectory
        if (-not (Test-Path -LiteralPath (Join-Path $source.FullName 'sutty.Command.SelfTest.dll') -PathType Leaf)) {
            throw 'The built x64 saved-profile test harness is required.'
        }
        $probeRoot = Join-Path $source.Parent.FullName ('retention-' + [Guid]::NewGuid().ToString('N'))
        Copy-Item -LiteralPath $source.FullName -Destination $probeRoot -Recurse
    }
    Add-AppxPackage -Path $previous.Path
    $initial = Assert-Installed $previous.Version
    if ($LaunchWindow) { Test-Window $initial -Previous }
    if ($ProfileProbeDirectory -and $LaunchWindow) { $profileDataDirectory = Get-InstalledProfileDirectory $initial }
    Test-SavedProfile $initial 'seed'
    [void][IO.Directory]::CreateDirectory($data)
    [IO.File]::WriteAllText($sentinel, $marker)
    Update-TestPackage $candidate $previous.Version
    $updated = Assert-Installed $candidate.Version
    Test-SavedProfile $updated 'upgrade'
    if ($LaunchWindow) { Test-Window $updated -CheckSavedHost:([bool]$ProfileProbeDirectory) }
    if ([IO.File]::ReadAllText($sentinel) -ne $marker) { throw 'Upgrade lost local data.' }
    Update-TestPackage $previous $candidate.Version -Rollback
    $rolledBack = Assert-Installed $previous.Version
    if ($LaunchWindow) { Test-Window $rolledBack -Previous -CheckSavedHost:([bool]$ProfileProbeDirectory) }
    Test-SavedProfile $rolledBack 'rollback'
    if ([IO.File]::ReadAllText($sentinel) -ne $marker) { throw 'Rollback lost local data.' }
    Remove-AppxPackage -Package $rolledBack.PackageFullName
    if (Get-AppxPackage -Name $packageName) { throw 'Uninstall left a registered package.' }
    if ([IO.File]::ReadAllText($sentinel) -ne $marker) { throw 'Uninstall unexpectedly removed the external data marker.' }
    if ($uiFailures.Count) { throw ($uiFailures -join [Environment]::NewLine) }
    [pscustomobject]@{
        PreviousVersion = $previous.Version.ToString(); CandidateVersion = $candidate.Version.ToString()
        PreviousSha256 = $previous.Hash; CandidateSha256 = $candidate.Hash
        Install = 'pass'; Upgrade = 'pass'; Rollback = 'pass'; Uninstall = 'pass'; ExternalDataMarker = 'retained'
        NativeWindow = $(if ($LaunchWindow) { 'opened and closed' } else { 'not tested' })
        SavedHostAndCredential = $(if ($ProfileProbeDirectory) { 'verified after upgrade and rollback' } else { 'not tested' })
    }
} finally {
    if ($probeRoot -and (Test-Path -LiteralPath $probeRoot)) { Remove-Item -LiteralPath $probeRoot -Recurse -Force }
    $left = Get-AppxPackage -Name $packageName
    if ($left -and $left.Publisher -ceq $ExpectedPublisher -and $left.Version -in @($previous.Version, $candidate.Version)) {
        Remove-AppxPackage -Package $left.PackageFullName
    }
    if (Test-Path -LiteralPath $sentinel) { Remove-Item -LiteralPath $sentinel }
    # Only remove our now-empty directory. Never erase other files created during the run.
    if ((Test-Path -LiteralPath $data) -and -not (Get-ChildItem -LiteralPath $data -Force)) {
        [IO.Directory]::Delete($data)
    }
}
