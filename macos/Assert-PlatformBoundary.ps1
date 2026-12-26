# PowerShell 7. Keeps the Windows and macOS apps separate, so that deleting the macOS-owned
# paths below leaves a repository in which Windows builds, tests and ships exactly as before.
[CmdletBinding()]
param([string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$macOwned = @('macos/', 'src/sutty.UI.Mac/', 'src/sutty.Platform.Mac/', 'tests/sutty.Mac.SelfTest/',
    '.github/workflows/ci-macos.yml', '.github/workflows/release-macos.yml')
$macName = '(?i)sutty\.(?:UI|Platform)\.Mac\b|sutty\.Mac\.|(?:^|[\s''"/\\=])macos[/\\]|\b(?:ci|release)-macos\b'
$shared = @('src/sutty.Core/', 'src/sutty.Command/', 'src/sutty.Setting/', 'src/sutty.SshAgent/', 'src/Shared/')
$windowsApp = 'src/sutty.UI/'
# The one thing the macOS app takes from the Windows project folder: the terminal page, as data.
$terminalPage = 'src/sutty.UI/Assets/Terminal/'
$macPackages = '^(?:Avalonia|SkiaSharp|HarfBuzzSharp|MicroCom)(?:\.|$)'
$windowsPackages = '^(?:Avalonia\.(?:Desktop|Win32|X11|Angle\.Windows.*)|Microsoft\.WindowsAppSDK.*|Microsoft\.Web\.WebView2|Microsoft\.Windows\..*|CommunityToolkit\.WinUI.*)$'

$violations = [Collections.Generic.List[string]]::new()
$root = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('/', '\')

function Get-Relative([string]$Path) { [IO.Path]::GetRelativePath($root, $Path).Replace('\', '/') }
function Test-Under([string]$Path, [string[]]$Folders) {
    foreach ($folder in $Folders) { if ($Path -eq $folder -or $Path.StartsWith($folder, [StringComparison]::OrdinalIgnoreCase)) { return $true } }
    return $false
}

function Get-SourceFiles([string]$Folder) {
    foreach ($entry in Get-ChildItem -LiteralPath $Folder -Force) {
        if ($entry.PSIsContainer) {
            if ($entry.Name -notin 'bin', 'obj', 'artifacts', '.git', '.worktrees', '.vs', 'node_modules') { Get-SourceFiles $entry.FullName }
        } elseif ($entry.Name -match '\.(?:csproj|props|targets|slnx?|proj|yml|ps1|psm1|sh|py|cs|xaml|appxmanifest|pubxml)$|^(?:packages\.lock|global)\.json$') { $entry }
    }
}

$files = @(Get-SourceFiles $root)
foreach ($file in $files) {
    $path = Get-Relative $file.FullName
    $isMac = Test-Under $path $macOwned
    $isShared = Test-Under $path $shared

    # 1. Nothing outside the macOS-owned paths knows that they exist.
    if (!$isMac) {
        foreach ($match in Select-String -LiteralPath $file.FullName -Pattern $macName) {
            $violations.Add("${path}:$($match.LineNumber): refers to a macOS-only path")
        }
    }
    if ($isShared -and $file.Extension -eq '.cs') {
        foreach ($match in Select-String -LiteralPath $file.FullName -Pattern '^\s*#(?:el)?if\b.*\b(?:WINDOWS|MACOS|OSX)|OperatingSystem\.IsMacOS|OSPlatform\.OSX') {
            $violations.Add("${path}:$($match.LineNumber): shared code must not branch for macOS")
        }
    }

    # 2. Resolved packages, including indirect ones.
    if ($file.Name -eq 'packages.lock.json') {
        $lock = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable
        $names = @($lock['dependencies'].Values | ForEach-Object { $_.Keys } | Sort-Object -Unique)
        $forbidden = if ($isMac) { $windowsPackages } else { $macPackages }
        foreach ($name in $names) { if ($name -match $forbidden) { $violations.Add("${path}: the package $name belongs to the other platform") } }
    }

    if ($file.Extension -ne '.csproj' -and $file.Extension -notin '.props', '.targets') { continue }
    $project = [xml](Get-Content -LiteralPath $file.FullName -Raw)

    # 3. Project settings and packages.
    if ($file.Extension -eq '.csproj' -and ($isMac -or $isShared)) {
        $frameworks = @($project.SelectNodes('//*[local-name()="TargetFramework" or local-name()="TargetFrameworks"]') | ForEach-Object InnerText)
        if ($frameworks.Count -ne 1 -or $frameworks[0] -notmatch '^net\d+\.0$') { $violations.Add("${path}: must target one platform-neutral framework") }
    }
    foreach ($node in $project.SelectNodes('//*[local-name()="PackageReference"]')) {
        $name = $node.GetAttribute('Include')
        if (($isMac -and $name -match $windowsPackages) -or (!$isMac -and $name -match $macPackages)) {
            $violations.Add("${path}: the package $name belongs to the other platform")
        }
        if ($isShared -and $name -match $windowsPackages) { $violations.Add("${path}: shared code must not reference the UI package $name") }
    }

    # 4. Every file and project a project names.
    foreach ($node in $project.SelectNodes('//*[@Include or @Project]')) {
        $kind = $node.LocalName
        if ($kind -in 'PackageReference', 'InternalsVisibleTo', 'AssemblyAttribute', 'ProjectCapability', 'SupportedPlatform') { continue }
        $value = if ($node.HasAttribute('Include')) { $node.GetAttribute('Include') } else { $node.GetAttribute('Project') }
        foreach ($item in $value.Split(';', [StringSplitOptions]'RemoveEmptyEntries, TrimEntries')) {
            if ($item -match '^\$\(|^@\(|^%') { continue }
            $wildcard = $item.IndexOfAny([char[]]'*?')
            $literal = if ($wildcard -ge 0) { $item.Substring(0, $wildcard) -replace '[^/\\]*$', '' } else { $item }
            $target = Get-Relative ([IO.Path]::GetFullPath((Join-Path $file.DirectoryName $literal.Replace('\', '/'))))
            if ($wildcard -ge 0) { $target = $target.TrimEnd('/') + '/' }
            if ($isMac) {
                $ownFolder = Test-Under $target $macOwned
                $allowed = switch ($kind) {
                    'ProjectReference' { $ownFolder -or (Test-Under $target $shared) }
                    'Compile' { $ownFolder }
                    'Import' { $ownFolder }
                    default { $ownFolder -or (Test-Under $target $terminalPage) -or $target -in 'THIRD_PARTY_NOTICES.txt', 'LICENSE' }
                }
                if (!$allowed) { $violations.Add("${path}: $kind must not reach $target") }
                if ($kind -ne 'Content' -and (Test-Under $target $windowsApp)) { $violations.Add("${path}: only Content may name $target") }
            } else {
                if ($isShared -and (Test-Under $target $windowsApp)) { $violations.Add("${path}: shared code must not reach $target") }
                # A wildcard above a macOS folder would silently compile or ship its files.
                if ($wildcard -ge 0 -and $item.Contains('**') -and @($macOwned | Where-Object { $_.StartsWith($target.Replace('./', ''), [StringComparison]::OrdinalIgnoreCase) }).Count) {
                    $violations.Add("${path}: the wildcard $item includes macOS files")
                }
            }
        }
    }
}

# 5. One solution in the root keeps a plain `dotnet build` there working.
$solutions = @(Get-ChildItem -LiteralPath $root -File | Where-Object Extension -in '.sln', '.slnx')
if ($solutions.Count -ne 1 -or $solutions[0].Name -ne 'sutty.slnx') { $violations.Add('the repository root must hold sutty.slnx and no other solution') }
$macSolution = Join-Path $root 'macos/sutty.mac.slnx'
if (Test-Path -LiteralPath $macSolution) {
    foreach ($node in ([xml](Get-Content -LiteralPath $macSolution -Raw)).SelectNodes('//Project')) {
        $target = Get-Relative ([IO.Path]::GetFullPath((Join-Path (Split-Path $macSolution) $node.GetAttribute('Path'))))
        if (!(Test-Under $target ($macOwned + $shared))) { $violations.Add("macos/sutty.mac.slnx: must not contain $target") }
    }
}

if ($violations.Count) { throw "Platform boundary check failed:`n - $(@($violations | Sort-Object -Unique) -join "`n - ")" }
Write-Host "Platform boundary check passed for $($files.Count) files."
