param(
    [string]$AssetScript = (Resolve-Path (Join-Path $PSScriptRoot '..\..\.github\scripts\Assert-PublicReleaseAssets.ps1')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$scratch = Join-Path ([IO.Path]::GetTempPath()) "sutty-public-assets-tests-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$failures = 0
$single = 'Sutty-v1.2.3-single-win-x64.zip'
$regular = 'Sutty-v1.2.3-win-x64.zip'

$verifiedExe = Join-Path $scratch 'sutty.exe'
[IO.File]::WriteAllBytes($verifiedExe, [Text.Encoding]::ASCII.GetBytes('verified single-file fixture'))
$otherExe = [Text.Encoding]::ASCII.GetBytes('another build')

function New-Zip([string]$Path, [hashtable]$Entries) {
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $Entries.GetEnumerator()) {
            $stream = $zip.CreateEntry($entry.Key).Open()
            try { $stream.Write([byte[]]$entry.Value, 0, $entry.Value.Length) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}

# Archives: file name -> entries. Sums: 'auto' lists every app ZIP that is present.
function New-AssetFolder([string]$Name, [hashtable]$Archives, [string[]]$Sums = @('auto')) {
    $folder = Join-Path $scratch $Name
    New-Item -ItemType Directory -Path $folder | Out-Null
    foreach ($archive in $Archives.GetEnumerator()) { New-Zip (Join-Path $folder $archive.Key) $archive.Value }
    if ($Sums.Count -eq 1 -and $Sums[0] -eq 'auto') {
        $Sums = @(Get-ChildItem -LiteralPath $folder -Filter *.zip | Where-Object Name -cmatch '^Sutty-v' | ForEach-Object {
                "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" })
    }
    if ($Sums.Count) { Set-Content -LiteralPath (Join-Path $folder 'SHA256SUMS.txt') -Value $Sums -Encoding utf8NoBOM }
    return $folder
}

function Test-Assets([string]$Folder) {
    try { & $AssetScript -AssetDirectory $Folder -VerifiedExe $verifiedExe *> $null; return $true }
    catch { return $false }
}

function Assert-Result([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS $Name" }
    else { Write-Host "FAIL $Name"; $script:failures++ }
}

$exe = [IO.File]::ReadAllBytes($verifiedExe)
$good = @{ 'sutty.exe' = $exe }
$text = [Text.Encoding]::ASCII.GetBytes('source')

try {
    Assert-Result (Test-Assets (New-AssetFolder 'single' @{ $single = $good })) 'one x64 single-file ZIP with the verified EXE can be published'
    Assert-Result (Test-Assets (New-AssetFolder 'with-source' @{
                $single = $good; 'sutty-1.2.3.zip' = @{ 'sutty-1.2.3/README.md' = $text }; 'Source code.zip' = @{ 'README.md' = $text } })) `
        'GitHub source archives are not counted'

    $stopped = [ordered]@{
        'no app ZIP' = New-AssetFolder 'none' @{} @()
        'the regular ZIP beside the single-file ZIP' = New-AssetFolder 'both' @{ $single = $good; $regular = @{ 'sutty.exe' = $exe; 'sutty.dll' = $text } }
        'two single-file ZIPs' = New-AssetFolder 'two' @{ $single = $good; 'Sutty-v1.2.4-single-win-x64.zip' = $good }
        'the regular ZIP alone' = New-AssetFolder 'regular' @{ $regular = $good }
        'an ARM64 ZIP alone' = New-AssetFolder 'arm64' @{ 'Sutty-v1.2.3-win-arm64.zip' = $good }
        'a sutty.exe that differs from the verified EXE' = New-AssetFolder 'other-exe' @{ $single = @{ 'sutty.exe' = $otherExe } }
        'a sutty.exe below the ZIP root' = New-AssetFolder 'nested' @{ $single = @{ 'app/sutty.exe' = $exe } }
        'a ZIP without sutty.exe' = New-AssetFolder 'empty' @{ $single = @{ 'README.txt' = $text } }
        'a second executable in the ZIP' = New-AssetFolder 'extra' @{ $single = @{ 'sutty.exe' = $exe; 'putty.exe' = $exe } }
        'a missing SHA256SUMS.txt' = New-AssetFolder 'no-sums' @{ $single = $good } @()
        'a SHA256SUMS.txt with another hash' = New-AssetFolder 'bad-sums' @{ $single = $good } @("$('0' * 64)  $single")
        'a SHA256SUMS.txt that also lists the regular ZIP' = & {
            $folder = New-AssetFolder 'listed-regular' @{ $single = $good }
            Add-Content -LiteralPath (Join-Path $folder 'SHA256SUMS.txt') -Value "$('0' * 64)  $regular"
            $folder
        }
    }
    foreach ($case in $stopped.GetEnumerator()) {
        Assert-Result (!(Test-Assets $case.Value)) "publishing stops for $($case.Key)"
    }
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures) { throw "$failures public release asset test(s) failed." }
Write-Host 'Public release asset guard tests passed.'
