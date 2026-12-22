param(
    [string]$BundleScript = (Resolve-Path (Join-Path $PSScriptRoot '..\..\.github\scripts\Assert-SingleFileBundle.ps1')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression

$scratch = Join-Path ([IO.Path]::GetTempPath()) "sutty-bundle-tests-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$marker = [Convert]::FromHexString('8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE')
$failures = 0

function Compress-Bytes([byte[]]$Bytes) {
    $target = [IO.MemoryStream]::new()
    $deflate = [IO.Compression.DeflateStream]::new($target, [IO.Compression.CompressionLevel]::Optimal, $true)
    $deflate.Write($Bytes, 0, $Bytes.Length)
    $deflate.Dispose()
    return , $target.ToArray()
}

# Entry keys: Name, Bytes, Compress. Offset, Size and Compressed override what the manifest declares.
function New-Bundle {
    param([string]$Name, [hashtable[]]$Entries, [int]$Truncate = 0, [switch]$NoMarker, [uint64]$Flags = 1)

    $stream = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($stream)
    $writer.Write([byte[]]::new(64))
    $headerField = $stream.Position
    $writer.Write([long]0)
    if (!$NoMarker) { $writer.Write($marker) }
    $records = foreach ($entry in $Entries) {
        $plain = [byte[]]$entry.Bytes
        $data = if ($entry['Compress']) { Compress-Bytes $plain } else { $plain }
        $record = @{
            Name = $entry.Name
            Offset = if ($entry.ContainsKey('Offset')) { [long]$entry.Offset } else { [long]$stream.Position }
            Size = if ($entry.ContainsKey('Size')) { [long]$entry.Size } else { [long]$plain.Length }
            Compressed = if ($entry.ContainsKey('Compressed')) { [long]$entry.Compressed }
                elseif ($entry['Compress']) { [long]$data.Length } else { [long]0 }
        }
        $writer.Write([byte[]]$data)
        $record
    }
    $header = $stream.Position
    $writer.Write([uint32]6)
    $writer.Write([uint32]0)
    $writer.Write([int]@($records).Count)
    $writer.Write([string]'synthetic')
    $writer.Write([byte[]]::new(32))
    $writer.Write([uint64]$Flags)
    foreach ($record in $records) {
        $writer.Write([long]$record.Offset)
        $writer.Write([long]$record.Size)
        $writer.Write([long]$record.Compressed)
        $writer.Write([byte]1)
        $writer.Write([string]$record.Name)
    }
    $writer.Flush()
    $bytes = $stream.ToArray()
    [BitConverter]::GetBytes([long]$header).CopyTo($bytes, $headerField)
    if ($Truncate) { $bytes = $bytes[0..($bytes.Length - $Truncate - 1)] }
    $file = Join-Path $scratch "$Name.exe"
    [IO.File]::WriteAllBytes($file, [byte[]]$bytes)
    return $file
}

function Test-Bundle([string]$File, [string[]]$Required = @('plain.dll', 'packed.dll')) {
    try {
        $count = & $BundleScript -Path $File -RequiredEntries $Required
        return [int]$count
    }
    catch { return -1 }
}

function Assert-Result([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS $Name" }
    else { Write-Host "FAIL $Name"; $script:failures++ }
}

$text = [Text.Encoding]::ASCII.GetBytes('single-file bundle fixture ' * 200)
$plain = @{ Name = 'plain.dll'; Bytes = $text }
$packed = @{ Name = 'packed.dll'; Bytes = $text; Compress = $true }
$packedLength = (Compress-Bytes $text).Length

try {
    Assert-Result ((Test-Bundle (New-Bundle 'mixed' @($plain, $packed))) -eq 2) 'a bundle with stored and compressed entries passes'
    Assert-Result ((Test-Bundle (New-Bundle 'plain-only' @($plain)) @('plain.dll')) -eq 1) 'an uncompressed bundle still passes'

    $rejected = [ordered]@{
        'a missing bundle marker' = New-Bundle 'no-marker' @($plain, $packed) -NoMarker
        'a bundle without full extraction' = New-Bundle 'flags' @($plain, $packed) -Flags 0
        'a negative offset' = New-Bundle 'negative-offset' @($plain, ($packed + @{ Offset = -1 }))
        'a negative size' = New-Bundle 'negative-size' @(($plain + @{ Size = -1 }), $packed)
        'a negative stored size' = New-Bundle 'negative-stored' @($plain, ($packed + @{ Compressed = -1 }))
        'an offset past the manifest' = New-Bundle 'offset-range' @($plain, ($packed + @{ Offset = 1GB }))
        'an uncompressed entry that runs past the manifest' = New-Bundle 'plain-range' @(($plain + @{ Size = 1GB }), $packed)
        'a compressed entry whose stored size runs past the manifest' =
            New-Bundle 'stored-range' @($plain, ($packed + @{ Compressed = 1GB; Size = 2GB }))
        'a stored size larger than the original size' =
            New-Bundle 'stored-larger' @($plain, ($packed + @{ Size = $packedLength - 1 }))
        'a compressed entry cut short' = New-Bundle 'cut-entry' @($plain, ($packed + @{ Compressed = [int]($packedLength / 2) }))
        'a compressed entry that expands to another size' = New-Bundle 'wrong-size' @($plain, ($packed + @{ Size = $text.Length + 1 }))
        'a compressed entry that is not compressed data' =
            New-Bundle 'not-deflate' @($plain, @{ Name = 'packed.dll'; Bytes = $text; Compressed = 100 })
        'a manifest cut short' = New-Bundle 'cut-manifest' @($plain, $packed) -Truncate 6
        'a duplicate path' = New-Bundle 'duplicate' @($plain, $packed, @{ Name = 'PLAIN.dll'; Bytes = $text })
        'a path outside the bundle' = New-Bundle 'traversal' @($plain, $packed, @{ Name = '../escape.dll'; Bytes = $text })
        'a forbidden file' = New-Bundle 'forbidden' @($plain, $packed, @{ Name = 'sutty.pdb'; Bytes = $text; Compress = $true })
    }
    foreach ($case in $rejected.GetEnumerator()) {
        Assert-Result ((Test-Bundle $case.Value) -eq -1) "$($case.Key) is rejected"
    }
    Assert-Result ((Test-Bundle (New-Bundle 'missing' @($plain)) @('plain.dll', 'packed.dll')) -eq -1) 'a missing required entry is rejected'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures) { throw "$failures single-file bundle test(s) failed." }
Write-Host 'Single-file bundle guard tests passed.'
