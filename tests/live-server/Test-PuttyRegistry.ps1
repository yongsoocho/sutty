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
        $controls = $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                $_.Current.ProcessId -eq $process.Id -and !$_.Current.IsOffscreen
            }
        $edits = @($controls | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit } |
            Sort-Object { $_.Current.BoundingRectangle.Top }, { $_.Current.BoundingRectangle.Left })
        $save = @($controls | Where-Object { $_.Current.Name -eq 'Save' -and
            $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button })
        if ($edits.Count -ne 3 -or $save.Count -ne 1) {
            throw "Unexpected session controls: $($edits.Count) edits, $($save.Count) Save buttons."
        }
        # No foreground activation, keyboard input, mouse input or Open action.
        $pattern = [System.Windows.Automation.ValuePattern]::Pattern
        $edits[0].GetCurrentPattern($pattern).SetValue('127.0.0.1')
        $edits[2].GetCurrentPattern($pattern).SetValue($name)
        $save[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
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
dotnet run --project .\tests\sutty.Command.SelfTest --no-restore --no-build -- --putty-profiles
if ($LASTEXITCODE) { exit $LASTEXITCODE }
