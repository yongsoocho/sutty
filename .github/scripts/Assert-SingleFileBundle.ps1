# PowerShell 7. Checks the SDK bundle directory of a single-file sutty.exe, not incidental
# file names in assembly strings. Writes the number of verified entries.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string[]]$RequiredEntries = @('sutty.dll', 'sutty.Core.dll', 'sutty.Command.dll', 'sutty.deps.json',
        'sutty.runtimeconfig.json', 'Microsoft.UI.Xaml.dll', 'Microsoft.UI.pri', 'resources.pri',
        'WebView2Loader.dll', 'LICENSE.txt', 'THIRD_PARTY_NOTICES.txt',
        'Licenses/WindowsAppSDK-LICENSE.txt', 'Licenses/WindowsAppSDK-NOTICE.txt',
        'Licenses/SshNetAgent-LICENSE.txt', 'Licenses/dotnet-Library-LICENSE.txt',
        'Licenses/dotnet-LICENSE.txt', 'Licenses/dotnet-ThirdPartyNotices.txt', 'Assets/sutty.ico', 'Assets/Terminal/index.html',
        'Assets/Terminal/sutty-autosuggest-data.js', 'Assets/Terminal/sutty-autosuggest-search.js',
        'Assets/Terminal/sutty-inline-suggestions.js', 'Assets/Terminal/sutty-terminal.css',
        'Assets/Terminal/xterm-6.0.0.js', 'Assets/Terminal/sutty-terminal.js', 'System.Private.CoreLib.dll')
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression

$stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
$reader = [IO.BinaryReader]::new($stream)
try {
    # .NET bundle v6 uses an Int64 header offset immediately before the host marker.
    $encoding = [Text.Encoding]::Latin1
    $marker = $encoding.GetString([Convert]::FromHexString('8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE'))
    $prefix = $reader.ReadBytes(16MB)
    $index = $encoding.GetString($prefix).IndexOf($marker, [StringComparison]::Ordinal)
    if ($index -lt 8) { throw 'Missing .NET bundle marker.' }
    $header = [BitConverter]::ToInt64($prefix, $index - 8)
    if ($header -le 0 -or $header -ge $stream.Length) { throw 'Invalid bundle header offset.' }
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $compressedEntries = [Collections.Generic.List[object]]::new()
    try {
        $stream.Position = $header
        if ($reader.ReadUInt32() -ne 6 -or $reader.ReadUInt32() -ne 0) { throw 'Unexpected bundle version.' }
        $count = $reader.ReadInt32()
        if ($count -le 0 -or $count -gt 10000) { throw 'Invalid bundle count.' }
        $null = $reader.ReadString()
        $stream.Position += 32 # deps and runtimeconfig offsets and sizes
        if (($reader.ReadUInt64() -band 1) -eq 0) { throw 'Full content extraction required.' }
        for ($i = 0; $i -lt $count; $i++) {
            $offset = $reader.ReadInt64()
            $size = $reader.ReadInt64()
            $compressed = $reader.ReadInt64()
            $null = $reader.ReadByte()
            $name = $reader.ReadString().Replace('\', '/')
            # A compressed entry occupies its stored size. Any other entry occupies its original size.
            $stored = if ($compressed) { $compressed } else { $size }
            if ($offset -lt 0 -or $size -lt 0 -or $compressed -lt 0 -or $compressed -gt $size -or
                $offset -gt $header -or $stored -gt ($header - $offset) -or
                $name -match '(^Properties/|^artifacts/|^packages\.lock\.json$|\.xaml$|^/|:|(^|/)\.\.(/|$)|\.(pdb|pfx|ppk|pem|key|sqlite|db|log)$)' -or !$names.Add($name)) {
                throw "Unexpected bundle entry $name"
            }
            if ($compressed) { $compressedEntries.Add(@{ Name = $name; Offset = $offset; Stored = $compressed; Size = $size }) }
        }
    } catch {
        if ($_.Exception.GetBaseException() -is [IO.EndOfStreamException]) { throw 'Truncated bundle manifest.' }
        throw
    }
    # A compressed entry must expand to exactly the size the manifest declares.
    foreach ($entry in $compressedEntries) {
        $stream.Position = $entry.Offset
        $plain = [IO.MemoryStream]::new()
        $inflate = [IO.Compression.DeflateStream]::new(
            [IO.MemoryStream]::new($reader.ReadBytes([int]$entry.Stored)), [IO.Compression.CompressionMode]::Decompress)
        try { $inflate.CopyTo($plain) }
        catch { throw "Damaged compressed bundle entry $($entry.Name)" }
        finally { $inflate.Dispose() }
        if ($plain.Length -ne $entry.Size) { throw "Damaged compressed bundle entry $($entry.Name)" }
    }
    foreach ($name in $RequiredEntries) {
        if (!$names.Contains($name)) { throw "Missing bundle entry $name" }
    }
    $names.Count
} finally { $reader.Dispose() }
