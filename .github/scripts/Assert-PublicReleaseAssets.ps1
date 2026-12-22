# PowerShell 7. Run before uploading release assets. The folder holds exactly what will be
# uploaded. The only public Windows app ZIP is the x64 single file, and the sutty.exe inside
# it must be the EXE that passed Publish-SingleFile.ps1.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AssetDirectory,
    [Parameter(Mandatory)][string]$VerifiedExe
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$folder = (Resolve-Path -LiteralPath $AssetDirectory).Path
$expected = (Get-FileHash -LiteralPath $VerifiedExe -Algorithm SHA256).Hash
# GitHub adds its own source archives to every release. They are not app packages.
$sourceArchive = '(?i)^(Source code.*|sutty-\d[\w.+-]*)\.zip$'
$archives = @(Get-ChildItem -LiteralPath $folder -File -Filter *.zip | Where-Object Name -notmatch $sourceArchive)
if ($archives.Count -ne 1) {
    throw "Expected exactly one Windows app ZIP to publish, found $($archives.Count): $(($archives | ForEach-Object Name) -join ', ')"
}
$archive = $archives[0]
if ($archive.Name -cnotmatch '^Sutty-v\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?-single-win-x64\.zip$') {
    throw "The public Windows app ZIP must be the x64 single file, not $($archive.Name)"
}

$zip = [IO.Compression.ZipFile]::OpenRead($archive.FullName)
try {
    $entries = @($zip.Entries | Where-Object { !$_.FullName.EndsWith('/') -and !$_.FullName.EndsWith('\') })
    $names = @($entries | ForEach-Object { $_.FullName.Replace('\', '/') })
    foreach ($name in $names) {
        if ($name -ceq 'sutty.exe') { continue }
        if ($name -match '(^/|:|(^|/)\.\.(/|$)|\.(exe|dll|msix|pdb|pfx|ppk|pem|key)$)') {
            throw "Unexpected entry in the public ZIP: $name"
        }
    }
    $apps = @($entries | Where-Object { $_.FullName -ceq 'sutty.exe' })
    if ($apps.Count -ne 1) { throw 'The public ZIP must hold one sutty.exe at its root.' }
    $stream = $apps[0].Open()
    try { $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
    finally { $stream.Dispose() }
} finally { $zip.Dispose() }
if ($actual -ne $expected) {
    throw "sutty.exe in $($archive.Name) is not the verified single-file EXE. Expected $expected, found $actual."
}

# SHA256SUMS.txt is what users compare against. It must name this ZIP and no other.
$sums = Join-Path $folder 'SHA256SUMS.txt'
if (!(Test-Path -LiteralPath $sums -PathType Leaf)) { throw 'SHA256SUMS.txt is missing.' }
$archiveHash = (Get-FileHash -LiteralPath $archive.FullName -Algorithm SHA256).Hash
$listed = @(Get-Content -LiteralPath $sums | Where-Object { $_ -match '\.zip\s*$' })
if ($listed.Count -ne 1 -or $listed[0] -notmatch ('^(?i:' + $archiveHash + ')\s+\*?' + [regex]::Escape($archive.Name) + '\s*$')) {
    throw "SHA256SUMS.txt must list $($archive.Name) with its SHA-256 and no other ZIP."
}

Write-Host "Public Windows app ZIP: $($archive.Name), SHA256 $archiveHash, sutty.exe SHA256 $actual"
