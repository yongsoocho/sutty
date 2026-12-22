# PowerShell 7. Reports what a publish folder or a single-file sutty.exe is made of.
# It only measures. It never fails a build because of a size.
[CmdletBinding()]
param(
    # A publish folder, or the single-file sutty.exe.
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][string]$Label,
    [string]$SummaryPath = $env:GITHUB_STEP_SUMMARY,
    # Optional machine-readable totals, used to compare two builds.
    [string]$JsonPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-Sha256([byte[]]$Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes))
}

function Format-Size([long]$Bytes) {
    '{0:N0} ({1:N2} MiB)' -f $Bytes, ($Bytes / 1MB)
}

# Entries are the bundle's inputs: path, original size, stored size and content hash.
function Read-BundleEntries([string]$File) {
    $stream = [IO.File]::OpenRead($File)
    $reader = [IO.BinaryReader]::new($stream)
    try {
        $encoding = [Text.Encoding]::Latin1
        $marker = $encoding.GetString([Convert]::FromHexString('8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE'))
        $prefix = $reader.ReadBytes(16MB)
        $index = $encoding.GetString($prefix).IndexOf($marker, [StringComparison]::Ordinal)
        if ($index -lt 8) { throw 'Missing .NET bundle marker.' }
        $stream.Position = [BitConverter]::ToInt64($prefix, $index - 8)
        if ($reader.ReadUInt32() -ne 6) { throw 'Unexpected bundle version.' }
        $null = $reader.ReadUInt32()
        $count = $reader.ReadInt32()
        $null = $reader.ReadString()
        $stream.Position += 40 # deps and runtimeconfig offsets and sizes, then flags
        $headers = for ($i = 0; $i -lt $count; $i++) {
            [pscustomobject]@{
                Offset = $reader.ReadInt64(); Size = $reader.ReadInt64(); Compressed = $reader.ReadInt64()
                Type = $reader.ReadByte(); Name = $reader.ReadString().Replace('\', '/')
            }
        }
        foreach ($header in $headers) {
            $stream.Position = $header.Offset
            $stored = if ($header.Compressed) { $header.Compressed } else { $header.Size }
            $bytes = $reader.ReadBytes([int]$stored)
            if ($header.Compressed) {
                $inflate = [IO.Compression.DeflateStream]::new(
                    [IO.MemoryStream]::new($bytes), [IO.Compression.CompressionMode]::Decompress)
                $plain = [IO.MemoryStream]::new()
                try { $inflate.CopyTo($plain) } finally { $inflate.Dispose() }
                $bytes = $plain.ToArray()
            }
            [pscustomobject]@{
                Name = $header.Name; Size = [long]$header.Size; Stored = [long]$stored
                Hash = Get-Sha256 $bytes
                Text = if ($header.Name -like '*.deps.json') { [Text.Encoding]::UTF8.GetString($bytes) } else { $null }
            }
        }
    } finally { $reader.Dispose() }
}

function Read-FolderEntries([string]$Folder) {
    foreach ($file in Get-ChildItem -LiteralPath $Folder -File -Recurse -Force) {
        [pscustomobject]@{
            Name = [IO.Path]::GetRelativePath($Folder, $file.FullName).Replace('\', '/')
            Size = [long]$file.Length; Stored = [long]$file.Length
            Hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            Text = if ($file.Name -like '*.deps.json') { [IO.File]::ReadAllText($file.FullName) } else { $null }
        }
    }
}

# File name -> NuGet package or runtime pack, taken from the app's own deps.json.
function Get-PackageMap([string]$DepsJson) {
    $map = @{}
    if (!$DepsJson) { return $map }
    $targets = ($DepsJson | ConvertFrom-Json -AsHashtable)['targets']
    foreach ($target in $targets.Values) {
        foreach ($library in $target.GetEnumerator()) {
            $package = $library.Key.Split('/')[0]
            foreach ($section in 'runtime', 'native', 'resources') {
                if (!$library.Value.ContainsKey($section)) { continue }
                foreach ($asset in $library.Value[$section].Keys) {
                    $map[[IO.Path]::GetFileName($asset)] = $package
                }
            }
        }
    }
    $map
}

$item = Get-Item -LiteralPath $Path
$isBundle = !$item.PSIsContainer
$entries = @(if ($isBundle) { Read-BundleEntries $item.FullName } else { Read-FolderEntries $item.FullName })
if (!$entries.Count) { throw "Nothing to measure in $Path" }
$depsJson = $entries | Where-Object Text | Select-Object -First 1 -ExpandProperty Text
$packages = Get-PackageMap ([string]$depsJson)

$sdkNames = '^(Microsoft\.(UI|Windows|WindowsAppRuntime|InteractiveExperiences|Graphics|Internal|DirectManipulation|' +
    'InputStateManager|Web\.WebView2|ML)\b|WinRT\.|WindowsAppRuntime|WindowsAppSdk|WebView2Loader|CoreMessagingXP|' +
    'dcompi|dwmcorei|DwmSceneI|DWriteCore|marshal\.dll|MRM\.dll|PushNotifications|WinUIEdit|wuceffectsi|' +
    'onnxruntime|DirectML|SessionHandleIPCProxyStub|RestartAgent|DeploymentAgent)'
foreach ($entry in $entries) {
    $leaf = [IO.Path]::GetFileName($entry.Name)
    $package = if ($packages.ContainsKey($leaf)) { $packages[$leaf] } else { '' }
    $folders = @($entry.Name.Split('/') | Select-Object -SkipLast 1)
    $language = @($folders | Where-Object { $_ -cmatch '^[a-z]{2,3}(-[A-Za-z0-9]{2,8}){0,3}$' }) | Select-Object -First 1
    $group = if ($language) { 'Language resources' }
    elseif ($package -like 'runtimepack.Microsoft.NETCore.App*') { '.NET runtime' }
    elseif ($package -match '^(runtimepack\.)?Microsoft\.(WindowsAppSDK|Windows\.|Web\.WebView2)') { 'Windows App SDK' }
    elseif ($package -like 'sutty*' -or $entry.Name -match '^(sutty\.|Assets/|resources\.pri$)') { 'App' }
    elseif ($package) { 'Other libraries' }
    elseif ($leaf -match $sdkNames -or $leaf -match '\.(winmd|pri)$') { 'Windows App SDK' }
    else { 'Unclassified' }
    $entry | Add-Member -NotePropertyMembers @{
        Group = $group; Package = $package; Language = if ($language) { $language } else { '' }
    }
}

# The ZIP is built the same way as the release archives: Deflate, optimal level.
$zip = Join-Path ([IO.Path]::GetTempPath()) ("sutty-size-" + [guid]::NewGuid() + '.zip')
try {
    if ($isBundle) {
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $item.FullName, $item.Name, [IO.Compression.CompressionLevel]::Optimal)
        } finally { $archive.Dispose() }
    } else {
        [IO.Compression.ZipFile]::CreateFromDirectory(
            $item.FullName, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    }
    $zipBytes = (Get-Item -LiteralPath $zip).Length
} finally { Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue }

$contentBytes = [long]($entries | Measure-Object Size -Sum).Sum
$diskBytes = if ($isBundle) { [long]$item.Length } else { $contentBytes }
function Get-Totals([string]$Property) {
    $entries | Group-Object $Property | ForEach-Object {
        [pscustomobject]@{ Name = $_.Name; Files = $_.Count; Bytes = [long]($_.Group | Measure-Object Size -Sum).Sum }
    } | Sort-Object Bytes -Descending
}
$groups = @(Get-Totals Group)
$duplicates = @($entries | Where-Object Size -gt 0 | Group-Object Hash | Where-Object Count -gt 1 | ForEach-Object {
        [pscustomobject]@{
            Wasted = [long]$_.Group[0].Size * ($_.Count - 1)
            Names = ($_.Group.Name | Sort-Object) -join ', '
        }
    } | Sort-Object Wasted -Descending)

$lines = [Collections.Generic.List[string]]::new()
$lines.Add("### Package size: $Label")
$lines.Add('')
$lines.Add('| Measure | Bytes |')
$lines.Add('| --- | ---: |')
$lines.Add("| ZIP download | $(Format-Size $zipBytes) |")
$lines.Add("| On disk after unzip | $(Format-Size $diskBytes) |")
if ($isBundle) {
    $lines.Add("| Bundled content before compression | $(Format-Size $contentBytes) |")
    $lines.Add("| Bundled content as stored | $(Format-Size ([long]($entries | Measure-Object Stored -Sum).Sum)) |")
}
$lines.Add("| Files | $($entries.Count) |")
$lines.Add('')
$lines.Add('| Group | Files | Bytes | Share |')
$lines.Add('| --- | ---: | ---: | ---: |')
foreach ($group in $groups) {
    $lines.Add("| $($group.Name) | $($group.Files) | $(Format-Size $group.Bytes) | $('{0:P1}' -f ($group.Bytes / $contentBytes)) |")
}
function Add-Details([string]$Title, [string]$Header, [string[]]$Rows) {
    $lines.Add('')
    $lines.Add("<details><summary>$Title</summary>")
    $lines.Add('')
    $lines.Add($Header)
    $lines.Add(($Header -replace '[^|]+', ' --- '))
    foreach ($row in $Rows) { $lines.Add($row) }
    $lines.Add('')
    $lines.Add('</details>')
}
Add-Details 'Largest 20 files' '| File | Group | Bytes |' @(
    $entries | Sort-Object Size -Descending | Select-Object -First 20 |
        ForEach-Object { "| $($_.Name) | $($_.Group) | $(Format-Size $_.Size) |" })
Add-Details 'Packages' '| Package | Files | Bytes |' @(
    Get-Totals Package | Where-Object Name | Select-Object -First 20 |
        ForEach-Object { "| $($_.Name) | $($_.Files) | $(Format-Size $_.Bytes) |" })
Add-Details 'Languages' '| Language | Files | Bytes |' @(
    Get-Totals Language | Where-Object Name | ForEach-Object { "| $($_.Name) | $($_.Files) | $(Format-Size $_.Bytes) |" })
Add-Details "Identical files ($(Format-Size ([long]($duplicates | Measure-Object Wasted -Sum).Sum)) repeated)" '| Repeated bytes | Files |' @(
    $duplicates | Select-Object -First 20 | ForEach-Object { "| $(Format-Size $_.Wasted) | $($_.Names) |" })
$unclassified = @($entries | Where-Object Group -eq 'Unclassified' | Sort-Object Size -Descending)
if ($unclassified) {
    Add-Details 'Unclassified files' '| File | Bytes |' @(
        $unclassified | Select-Object -First 40 | ForEach-Object { "| $($_.Name) | $(Format-Size $_.Size) |" })
}
$lines.Add('')

$report = $lines -join [Environment]::NewLine
Write-Host $report
if ($SummaryPath) { Add-Content -LiteralPath $SummaryPath -Value $report -Encoding utf8NoBOM }
if ($JsonPath) {
    [ordered]@{
        label = $Label; zipBytes = $zipBytes; diskBytes = $diskBytes; contentBytes = $contentBytes
        files = $entries.Count; groups = $groups
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $JsonPath -Encoding utf8NoBOM
}
