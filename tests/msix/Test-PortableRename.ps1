# Run in an interactive Windows desktop against an approved, unpacked ZIP.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Payload, [switch]$RequireSignature)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$folder = Join-Path ([IO.Path]::GetTempPath()) ("Sutty " + [char]0xD55C + " " + [guid]::NewGuid())
Copy-Item -LiteralPath $Payload -Destination $folder -Recurse
$original = Join-Path $folder 'sutty.exe'
$aliasPath = Join-Path $folder 'putty.exe'
if (Test-Path -LiteralPath $aliasPath) { throw 'Unexpected putty.exe in payload.' }
$hash = (Get-FileHash -LiteralPath $original).Hash
Write-Output "Apphost SHA256 $hash"
function Test-VersionWindow([string]$Path) {
    if ((Get-FileHash -LiteralPath $Path).Hash -ne $hash) { throw 'Apphost changed.' }
    $status = (Get-AuthenticodeSignature -LiteralPath $Path).Status
    if ($RequireSignature -and $status -ne 'Valid') { throw 'Signature verification failed.' }
    $process = Start-Process -FilePath $Path -ArgumentList '--version' -PassThru -WorkingDirectory $env:SystemRoot
    $until = [datetime]::UtcNow.AddSeconds(30)
    $automation = [System.Windows.Automation.AutomationElement]
    $scope = [System.Windows.Automation.TreeScope]::Descendants
    do {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw "Premature exit $($process.ExitCode)" }
        if ($process.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        $root = $automation::FromHandle($process.MainWindowHandle)
        $controls = $root.FindAll($scope, [System.Windows.Automation.Condition]::TrueCondition)
        $button = $controls | Where-Object { $_.Current.Name -eq 'OK' -and
            $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button } | Select-Object -First 1
        if ($button -and ($controls | Where-Object { $_.Current.Name -match 'Sutty [0-9]+\.' })) {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            if (!$process.WaitForExit(15000) -or $process.ExitCode -ne 0) { throw 'Unclean exit.' }
            Write-Output "Pass $([IO.Path]::GetFileName($Path)) signature=$status"
            return
        }
    } while ([datetime]::UtcNow -lt $until)
    throw "Version dialog timed out for PID $($process.Id)."
}
Test-VersionWindow $original
Rename-Item -LiteralPath $original -NewName 'putty.exe'
try { Test-VersionWindow $aliasPath }
finally { Rename-Item -LiteralPath $aliasPath -NewName 'sutty.exe' }
Test-VersionWindow $original
