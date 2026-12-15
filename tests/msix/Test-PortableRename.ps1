# Run in an interactive Windows desktop against an approved, unpacked ZIP.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Payload, [switch]$RequireSignature, [switch]$SingleFile)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$folder = Join-Path ([IO.Path]::GetTempPath()) ("Sutty " + [char]0xD55C + " " + [guid]::NewGuid())
if ($SingleFile) {
    [void][IO.Directory]::CreateDirectory($folder)
    Copy-Item -LiteralPath (Join-Path $Payload 'sutty.exe') -Destination $folder
} else {
    Copy-Item -LiteralPath $Payload -Destination $folder -Recurse
}
$original = Join-Path $folder 'sutty.exe'
$aliasPath = Join-Path $folder 'putty.exe'
if (Test-Path -LiteralPath $aliasPath) { throw 'Unexpected putty.exe in payload.' }
$hash = (Get-FileHash -LiteralPath $original).Hash
Write-Output "Apphost SHA256 $hash"
function Test-LaunchDialog([string]$Path, [string]$Arguments = '--version',
    [string]$Expected = 'Sutty [0-9]+\.', [string]$ButtonName = '^OK$', [int]$ExitCode = 0) {
    if ((Get-FileHash -LiteralPath $Path).Hash -ne $hash) { throw 'Apphost changed.' }
    $status = (Get-AuthenticodeSignature -LiteralPath $Path).Status
    if ($RequireSignature -and $status -ne 'Valid') { throw 'Signature verification failed.' }
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru -WorkingDirectory $env:SystemRoot
    try {
        [void]$process.get_Handle()
        $until = [datetime]::UtcNow.AddSeconds(30)
        $automation = [System.Windows.Automation.AutomationElement]
        $scope = [System.Windows.Automation.TreeScope]::Descendants
        do {
            Start-Sleep -Milliseconds 250
            $process.Refresh()
            if ($process.HasExited) { throw "Premature exit $($process.ExitCode)" }
            if ($process.MainWindowHandle -eq [IntPtr]::Zero) { continue }
            $root = $automation::FromHandle($process.MainWindowHandle)
            if ($root.Current.ProcessId -ne $process.Id) { continue }
            $controls = $root.FindAll($scope, [System.Windows.Automation.Condition]::TrueCondition)
            $button = $controls | Where-Object { $_.Current.Name -match $ButtonName -and
                $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button } | Select-Object -First 1
            if ($button -and ($controls | Where-Object { $_.Current.Name -match $Expected })) {
                $process.Refresh()
                if ($process.HasExited -or $button.Current.ProcessId -ne $process.Id -or
                    $root.Current.NativeWindowHandle -ne $process.MainWindowHandle.ToInt64()) { continue }
                $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                if (!$process.WaitForExit(15000) -or $process.ExitCode -ne $ExitCode) { throw "Unexpected process exit ($($process.ExitCode))." }
                Write-Output "Pass $([IO.Path]::GetFileName($Path)) signature=$status"
                return
            }
        } while ([datetime]::UtcNow -lt $until)
        throw "Launch dialog timed out for PID $($process.Id)."
    }
    finally {
        try {
            if (!$process.HasExited) {
                $process.Kill()
                $process.WaitForExit()
            }
        }
        finally { $process.Dispose() }
    }
}
Test-LaunchDialog $original
Rename-Item -LiteralPath $original -NewName 'putty.exe'
try {
    Test-LaunchDialog $aliasPath
    Test-LaunchDialog $aliasPath '-unsupported' 'sutty.exe --help' '^OK$' 2
    $file = Join-Path $folder 'test command.txt'
    Set-Content -LiteralPath $file -Value 'echo review-only' -Encoding ascii
    # Cancel with no credentials or network access. The host is a reserved test name.
    $cancel = '^Cancel$|^' + [char]0xCDE8 + [char]0xC18C + '$'
    Test-LaunchDialog $aliasPath ('-ssh test@host.invalid -P 2202 -m "' + $file + '"') 'test@host.invalid:2202' $cancel 3
    Remove-Item -LiteralPath $file
    Test-LaunchDialog $aliasPath ('-ssh test@host.invalid -m "' + $file + '"') 'Sutty' '^OK$' 5
}
finally { Rename-Item -LiteralPath $aliasPath -NewName 'sutty.exe' }
Test-LaunchDialog $original
