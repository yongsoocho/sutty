# PowerShell 7 on an interactive Windows desktop. Starts the single-file sutty.exe once, under
# its own name, with an empty extraction directory of its own, and reports what this one build
# unpacked. Extraction from other builds or earlier runs is never counted.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [string]$SummaryPath = $env:GITHUB_STEP_SUMMARY
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$file = Get-Item -LiteralPath $Exe
if ($file.Name -cne 'sutty.exe') { throw 'Measure the EXE under its original name, sutty.exe.' }
$base = Join-Path ([IO.Path]::GetTempPath()) ('sutty-extract-' + [guid]::NewGuid())
$null = New-Item -ItemType Directory -Path $base
$previous = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $base
try {
    $started = $false
    $process = Start-Process -FilePath $file.FullName -ArgumentList '--version' -PassThru -WorkingDirectory $env:SystemRoot
    try {
        [void]$process.Handle
        $until = [datetime]::UtcNow.AddSeconds(90)
        while ([datetime]::UtcNow -lt $until) {
            $process.Refresh()
            if ($process.HasExited) { break }
            # The host extracts everything before the app creates its first window.
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) { $started = $true; break }
            Start-Sleep -Milliseconds 100
        }
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
    $files = @(Get-ChildItem -LiteralPath $base -File -Recurse -Force)
    if (!$files.Count) { throw 'Measurement failed: sutty.exe extracted nothing into its dedicated directory.' }
    if (!$started) { throw 'Measurement failed: sutty.exe did not reach its first window, so extraction may be incomplete.' }
    $bytes = [long]($files | Measure-Object Length -Sum).Sum
    $text = "Extracted at run time by the x64 single file: $('{0:N0}' -f $bytes) bytes in $($files.Count) files. " +
        "EXE $('{0:N0}' -f $file.Length) bytes. On disk after the first start: $('{0:N0}' -f ($bytes + $file.Length)) bytes."
    Write-Host $text
    if ($SummaryPath) { Add-Content -LiteralPath $SummaryPath -Value $text -Encoding utf8NoBOM }
} finally {
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $previous
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}
