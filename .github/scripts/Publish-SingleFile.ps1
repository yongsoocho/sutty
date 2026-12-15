# PowerShell 7 on Windows, after the locked x64 restore used by ci.yml.
[CmdletBinding()]
param([string]$OutputDirectory = 'artifacts/single-win-x64')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (Test-Path -LiteralPath $OutputDirectory) {
    if (Get-ChildItem -LiteralPath $OutputDirectory -Force) { throw 'Use a fresh output directory.' }
}
$project = Join-Path $PSScriptRoot '../../src/sutty.UI/sutty.UI.csproj'
$publish = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '--no-restore', '--output', $OutputDirectory, '-p:Platform=x64', '-p:WindowsPackageType=None',
    '-p:WindowsAppSDKSelfContained=true', '-p:PublishSingleFile=true',
    # WinUI looks for its compiled XBF in the main resource index even after rename.
    # Do not include project files, launch settings or raw XAML from the SDK's None glob.
    '-p:ProjectPriFileName=resources.pri', '-p:AutoIncludeCopyToPublishDirectoryItems=false',
    '-p:IncludeAllContentForSelfExtract=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:GenerateAppxPackageOnBuild=false', '-p:AppxPackageSigningEnabled=false',
    '-p:PublishReadyToRun=false', '-p:PublishTrimmed=false', '-p:DebugSymbols=false', '-p:DebugType=None')
& dotnet @publish
if ($LASTEXITCODE) { throw 'Single-file publish failed.' }
$files = @(Get-ChildItem -LiteralPath $OutputDirectory -File -Recurse -Force)
$exe = Get-Item -LiteralPath (Join-Path $OutputDirectory 'sutty.exe')
if ($files.Count -ne 1 -or $exe.VersionInfo.ProductName -ne 'Sutty') {
    throw 'Expected one Sutty apphost.'
}

# Check the SDK bundle directory, not incidental file names in assembly strings.
# .NET bundle v6 uses an Int64 header offset immediately before the host marker.
$reader = [IO.BinaryReader]::new($exe.OpenRead())
try {
    $encoding = [Text.Encoding]::Latin1
    $marker = $encoding.GetString([Convert]::FromHexString('8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE'))
    $prefix = $reader.ReadBytes(16MB)
    $index = $encoding.GetString($prefix).IndexOf($marker, [StringComparison]::Ordinal)
    if ($index -lt 8) { throw 'Missing .NET bundle marker.' }
    $header = [BitConverter]::ToInt64($prefix, $index - 8)
    $reader.BaseStream.Position = $header
    if ($reader.ReadUInt32() -ne 6 -or $reader.ReadUInt32() -ne 0) { throw 'Unexpected bundle version.' }
    $count = $reader.ReadInt32()
    if ($count -le 0 -or $count -gt 10000) { throw 'Invalid bundle count.' }
    $null = $reader.ReadString()
    $reader.BaseStream.Position += 32 # deps and runtimeconfig offsets and sizes
    if (($reader.ReadUInt64() -band 1) -eq 0) { throw 'Full content extraction required.' }
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    for ($i = 0; $i -lt $count; $i++) {
        $offset = $reader.ReadInt64()
        $size = $reader.ReadInt64()
        $compressed = $reader.ReadInt64()
        $null = $reader.ReadByte()
        $name = $reader.ReadString().Replace('\', '/')
        if ($offset -lt 0 -or $size -lt 0 -or $compressed -ne 0 -or $size -gt ($header - $offset) -or
            $name -match '(^Properties/|^artifacts/|^packages\.lock\.json$|\.xaml$|^/|:|(^|/)\.\.(/|$)|\.(pdb|pfx|ppk|pem|key|sqlite|db|log)$)' -or !$names.Add($name)) {
            throw "Unexpected bundle entry $name"
        }
    }
    foreach ($name in @('sutty.dll','sutty.Core.dll','sutty.Command.dll','sutty.deps.json','sutty.runtimeconfig.json',
            'Microsoft.UI.Xaml.dll','Microsoft.UI.pri','resources.pri',
            'WebView2Loader.dll','Assets/sutty.ico','Assets/Terminal/index.html',
            'Assets/Terminal/xterm-6.0.0.js','Assets/Terminal/sutty-terminal.js','System.Private.CoreLib.dll')) {
        if (!$names.Contains($name)) { throw "Missing bundle entry $name" }
    }
} finally { $reader.Dispose() }
Write-Host "Verified $count entries in unsigned sutty.exe. SHA256 $((Get-FileHash -LiteralPath $exe.FullName).Hash)"
