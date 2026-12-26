# PowerShell 7 on macOS. Checks what a built Sutty.app really contains, and reports its size.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][ValidateSet('arm64', 'x64')][string]$Architecture,
    [string]$SummaryPath = $env:GITHUB_STEP_SUMMARY
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$App = (Resolve-Path -LiteralPath $App).Path.TrimEnd('/')
$files = @(Get-ChildItem -LiteralPath $App -Recurse -File -Force)
$code = @($files | Where-Object FullName -like "$App/Contents/MacOS/*")
$machine = if ($Architecture -eq 'arm64') { 'arm64' } else { 'x86_64' }

# Every program and library must run on this architecture and on the oldest supported macOS.
foreach ($file in $code) {
    $architectures = (& lipo -archs $file.FullName) -split ' '
    if ($LASTEXITCODE -or $machine -notin $architectures) { throw "$($file.Name) has no $machine code." }
    $minimum = @(& otool -arch $machine -l $file.FullName | Select-String '^\s+(?:minos|version) (\d+)\.' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value })
    if (!$minimum.Count -or $minimum[0] -gt 14) { throw "$($file.Name) needs macOS $($minimum -join ', ')." }
    # The first line of a library is its own name, not something it needs.
    $ownName = if ($file.Extension -eq '.dylib') { @(& otool -arch $machine -D $file.FullName)[-1].Trim() } else { '' }
    # Only system libraries, or libraries shipped beside the program. Never Homebrew or Mono.
    foreach ($library in @(& otool -arch $machine -L $file.FullName | Select-Object -Skip 1 | ForEach-Object { ($_.Trim() -split ' ')[0] })) {
        if ($library -ne $ownName -and $library -notmatch '^(?:/usr/lib/|/System/Library/|@rpath/|@loader_path/|@executable_path/)') { throw "$($file.Name) needs $library." }
    }
}

# The managed code is inside the program. Read the names from its bundle manifest (version 6).
$names = [Collections.Generic.List[string]]::new()
$stream = [IO.File]::OpenRead("$App/Contents/MacOS/Sutty")
$reader = [IO.BinaryReader]::new($stream)
try {
    $marker = [Convert]::FromHexString('8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE')
    $prefix = $reader.ReadBytes(64MB)
    $index = [Text.Encoding]::Latin1.GetString($prefix).IndexOf([Text.Encoding]::Latin1.GetString($marker), [StringComparison]::Ordinal)
    if ($index -lt 8) { throw 'Missing .NET bundle marker.' }
    $stream.Position = [BitConverter]::ToInt64($prefix, $index - 8)
    if ($reader.ReadUInt32() -ne 6) { throw 'Unexpected bundle version.' }
    $null = $reader.ReadUInt32()
    $count = $reader.ReadInt32()
    $null = $reader.ReadString()
    $stream.Position += 40
    for ($entry = 0; $entry -lt $count; $entry++) {
        $stream.Position += 24
        $type = $reader.ReadByte()
        $name = $reader.ReadString()
        # A native library in the bundle would be unpacked to disk at every first start.
        if ($type -eq 2) { throw "$name is a native library inside the program." }
        $names.Add($name)
    }
} finally { $reader.Dispose() }

$foreign = '(?i)^(?:Avalonia\.(?:Win32|X11|Desktop).*|Microsoft\.(?:UI\..*|WindowsAppSDK.*|Web\.WebView2.*|Windows\..*|WinUI.*)|WebView2Loader|WinRT\.Runtime|CommunityToolkit\.WinUI.*|libSkiaSharp|libHarfBuzzSharp|libEGL|av_libglesv2|libglesv2)\.dll$|\.(?:exe|pri|winmd|xbf|msix|so)$'
$found = @(@($names) + @($files.Name) | Where-Object { $_ -match $foreign })
if ($found.Count) { throw "Files of another platform are in the app: $($found -join ', ')" }
foreach ($name in 'Sutty.dll', 'sutty.Core.dll', 'sutty.Setting.dll', 'sutty.Platform.Mac.dll', 'Renci.SshNet.dll', 'System.Private.CoreLib.dll') {
    if ($name -notin $names) { throw "$name is missing from the app." }
}
foreach ($name in 'Contents/Info.plist', 'Contents/Resources/LICENSE', 'Contents/Resources/THIRD_PARTY_NOTICES.txt',
    'Contents/Resources/Terminal/index.html', 'Contents/Resources/Terminal/sutty-terminal.js',
    'Contents/Resources/Terminal/xterm-6.0.0.js', 'Contents/Resources/Terminal/LICENSE.xterm.txt') {
    if (!(Test-Path -LiteralPath "$App/$name")) { throw "$name is missing from the app." }
}

$total = ($files | Measure-Object Length -Sum).Sum
$report = @("### Sutty.app $Architecture", '', '| File | MiB |', '|---|---:|') +
    @($code | Sort-Object Length -Descending | ForEach-Object { '| {0} | {1:N1} |' -f $_.Name, ($_.Length / 1MB) }) +
    ('| Total, {0} files and {1} bundled assemblies | {2:N1} |' -f $files.Count, $names.Count, ($total / 1MB))
$report | Write-Host
if ($SummaryPath) { $report | Add-Content -LiteralPath $SummaryPath }
Write-Host "Checked $($code.Count) native files and $($names.Count) bundled entries."
