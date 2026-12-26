# PowerShell 7. Each case changes one thing in a small valid repository.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$script = Join-Path $PSScriptRoot 'Assert-PlatformBoundary.ps1'
$scratch = Join-Path ([IO.Path]::GetTempPath()) "sutty-boundary-$([Guid]::NewGuid().ToString('N'))"
$failures = 0

$project = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{0}</TargetFramework></PropertyGroup><ItemGroup>{1}</ItemGroup></Project>'
$valid = @{
    'sutty.slnx' = '<Solution><Project Path="src/sutty.UI/sutty.UI.csproj" /></Solution>'
    'src/sutty.UI/sutty.UI.csproj' = $project -f 'net10.0-windows10.0.26100.0', '<Content Include="Assets\**\*.png" /><ProjectReference Include="..\sutty.Core\sutty.Core.csproj" />'
    'src/sutty.UI/packages.lock.json' = '{"version":1,"dependencies":{"net10.0":{"Microsoft.WindowsAppSDK":{}}}}'
    'src/sutty.Core/sutty.Core.csproj' = $project -f 'net10.0', '<Compile Include="..\Shared\A.cs" />'
    'src/sutty.Core/B.cs' = 'if (OperatingSystem.IsWindows()) { }'
    'src/sutty.UI.Mac/sutty.UI.Mac.csproj' = $project -f 'net10.0', '<PackageReference Include="Avalonia.Native" /><ProjectReference Include="..\sutty.Core\sutty.Core.csproj" /><Content Include="..\sutty.UI\Assets\Terminal\**\*" />'
    'src/sutty.UI.Mac/packages.lock.json' = '{"version":1,"dependencies":{"net10.0":{"Avalonia.Native":{}}}}'
    'macos/sutty.mac.slnx' = '<Solution><Project Path="../src/sutty.UI.Mac/sutty.UI.Mac.csproj" /><Project Path="../src/sutty.Core/sutty.Core.csproj" /></Solution>'
    '.github/workflows/ci.yml' = 'run: dotnet build sutty.slnx'
}

function Test-Case([string]$Name, [hashtable]$Change, [string]$Expected) {
    $folder = Join-Path $scratch ([Guid]::NewGuid().ToString('N'))
    foreach ($entry in ($valid.Keys + $Change.Keys | Sort-Object -Unique)) {
        $content = if ($Change.ContainsKey($entry)) { $Change[$entry] } else { $valid[$entry] }
        if ($null -eq $content) { continue }
        $file = Join-Path $folder $entry
        $null = New-Item -ItemType Directory -Path (Split-Path $file) -Force
        Set-Content -LiteralPath $file -Value $content
    }
    $message = ''
    try { & $script -RepositoryRoot $folder 6>$null } catch { $message = $_.Exception.Message }
    $passed = if ($Expected) { $message -match $Expected } else { $message -eq '' }
    Write-Host "$(if ($passed) { 'PASS' } else { 'FAIL' }) $Name"
    if (!$passed) { Write-Host "  $message"; $script:failures++ }
}

$ui = 'src/sutty.UI/sutty.UI.csproj'
$mac = 'src/sutty.UI.Mac/sutty.UI.Mac.csproj'
$core = 'src/sutty.Core/sutty.Core.csproj'
try {
    Test-Case 'a separated repository passes' @{} ''
    Test-Case 'removing every macOS path still passes' @{ $mac = $null; 'src/sutty.UI.Mac/packages.lock.json' = $null; 'macos/sutty.mac.slnx' = $null } ''
    Test-Case 'Windows must not reference the macOS app' @{ $ui = $project -f 'net10.0-windows10.0.26100.0', '<ProjectReference Include="..\sutty.UI.Mac\sutty.UI.Mac.csproj" />' } 'refers to a macOS-only path'
    Test-Case 'the Windows solution must not list a macOS project' @{ 'sutty.slnx' = '<Solution><Project Path="src/sutty.Platform.Mac/sutty.Platform.Mac.csproj" /></Solution>' } 'sutty\.slnx:1'
    Test-Case 'Windows workflows must not use macOS files' @{ '.github/workflows/ci.yml' = 'run: ./macos/package-app.sh' } 'ci\.yml:1'
    Test-Case 'a Windows wildcard must not take in macOS files' @{ $ui = $project -f 'net10.0-windows10.0.26100.0', '<Compile Include="..\**\*.cs" />' } 'wildcard'
    Test-Case 'a macOS package must not reach Windows' @{ 'src/sutty.UI/packages.lock.json' = '{"version":1,"dependencies":{"net10.0":{"SkiaSharp.NativeAssets.macOS":{}}}}' } 'SkiaSharp'
    Test-Case 'macOS must not reference the Windows app' @{ $mac = $project -f 'net10.0', '<ProjectReference Include="..\sutty.UI\sutty.UI.csproj" />' } 'ProjectReference must not reach'
    Test-Case 'macOS must not compile Windows source' @{ $mac = $project -f 'net10.0', '<Compile Include="..\sutty.UI\Helpers\Loc.cs" />' } 'Compile must not reach'
    Test-Case 'macOS must not take other Windows assets' @{ $mac = $project -f 'net10.0', '<Content Include="..\sutty.UI\Assets\sutty.ico" />' } 'Content must not reach'
    Test-Case 'macOS must not compile the terminal folder' @{ $mac = $project -f 'net10.0', '<EmbeddedResource Include="..\sutty.UI\Assets\Terminal\index.html" />' } 'only Content'
    Test-Case 'macOS must not pull a Windows backend' @{ 'src/sutty.UI.Mac/packages.lock.json' = '{"version":1,"dependencies":{"net10.0":{"Avalonia.Win32":{}}}}' } 'Avalonia\.Win32'
    Test-Case 'macOS must not target Windows' @{ $mac = $project -f 'net10.0-windows', '' } 'platform-neutral'
    Test-Case 'shared code must not reference the Windows app' @{ $core = $project -f 'net10.0', '<Compile Include="..\sutty.UI\A.cs" />' } 'shared code must not reach'
    Test-Case 'shared code must not reference macOS' @{ $core = $project -f 'net10.0', '<ProjectReference Include="..\sutty.Platform.Mac\sutty.Platform.Mac.csproj" />' } 'refers to a macOS-only path'
    Test-Case 'shared code must not use a UI package' @{ $core = $project -f 'net10.0', '<PackageReference Include="Avalonia" />' } 'other platform'
    Test-Case 'shared code must not branch for macOS' @{ 'src/sutty.Core/B.cs' = 'if (OperatingSystem.IsMacOS()) { }' } 'must not branch'
    Test-Case 'the root keeps one solution' @{ 'sutty.mac.slnx' = '<Solution />' } 'no other solution'
    Test-Case 'the macOS solution must not list the Windows app' @{ 'macos/sutty.mac.slnx' = '<Solution><Project Path="../src/sutty.UI/sutty.UI.csproj" /></Solution>' } 'must not contain'
}
finally { if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force } }
if ($failures) { throw "$failures platform boundary test(s) failed." }
Write-Host 'All platform boundary tests passed.'
