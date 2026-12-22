# TEMPORARY (#86). Same commit, SDK and runner; only the options differ. Removed before merge.
$ErrorActionPreference = 'Stop'
$root = New-Item -ItemType Directory -Force -Path .\artifacts\experiment
$project = '.\src\sutty.UI\sutty.UI.csproj'
$restore = @('-p:Platform=x64', '-p:Configuration=Release', '-p:PublishReadyToRun=false', '--force-evaluate')
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '--no-restore',
    '-p:Platform=x64', '-p:GenerateAppxPackageOnBuild=false', '-p:AppxPackageSigningEnabled=false',
    '-p:PublishReadyToRun=false', '-p:DebugSymbols=false', '-p:DebugType=None')
$single = @('-p:WindowsPackageType=None', '-p:WindowsAppSDKSelfContained=true', '-p:PublishSingleFile=true',
    '-p:ProjectPriFileName=resources.pri', '-p:AutoIncludeCopyToPublishDirectoryItems=false',
    '-p:IncludeAllContentForSelfExtract=true', '-p:IncludeNativeLibrariesForSelfExtract=true')
$shapes = [ordered]@{
    'folder' = @()
    'single' = $single
    'single-compressed' = $single + '-p:EnableCompressionInSingleFile=true'
}
$names = @()
function Publish-Variant([string]$Name, [string[]]$Options) {
    $out = Join-Path $root.FullName $Name
    & dotnet publish $project @common @Options --output $out | Select-Object -Last 3 | Write-Host
    if ($LASTEXITCODE) { throw "publish $Name failed" }
    $target = if ($Name -like '*single*') { Join-Path $out 'sutty.exe' } else { $out }
    .\.github\scripts\Measure-PublishSize.ps1 -Path $target -Label $Name -JsonPath (Join-Path $root.FullName "$Name.json")
}

& dotnet restore .\sutty.slnx @restore -p:PublishTrimmed=false -p:SuttySizeBaseline=true
if ($LASTEXITCODE) { throw 'baseline restore failed' }
Write-Host "Baseline lock file differs from the commit: $([bool](git status --porcelain -- '*packages.lock.json'))"
git checkout -- .
foreach ($shape in $shapes.Keys) {
    Publish-Variant "base-$shape" (@($shapes[$shape]) + '-p:PublishTrimmed=false' + '-p:SuttySizeBaseline=true')
    $names += "base-$shape"
}

& dotnet restore .\sutty.slnx @restore -p:PublishTrimmed=false
if ($LASTEXITCODE) { throw 'optimized restore failed' }
Write-Host '=====LOCK BEGIN====='
Get-Content -LiteralPath .\src\sutty.UI\packages.lock.json -Raw | Write-Host
Write-Host '=====LOCK END====='
git status --porcelain | Write-Host
foreach ($shape in $shapes.Keys) {
    Publish-Variant "opt-$shape" (@($shapes[$shape]) + '-p:PublishTrimmed=false')
    $names += "opt-$shape"
}

$rows = @('### Size comparison', '', '| Variant | ZIP bytes | On-disk bytes | Files |', '| --- | ---: | ---: | ---: |')
foreach ($name in $names) {
    $json = Get-Content -LiteralPath (Join-Path $root.FullName "$name.json") -Raw | ConvertFrom-Json
    $rows += "| $name | $('{0:N0}' -f $json.zipBytes) | $('{0:N0}' -f $json.diskBytes) | $($json.files) |"
}

function Measure-Start([string]$Exe, [string]$ExtractDirectory) {
    if ($ExtractDirectory) { $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $ExtractDirectory }
    else { Remove-Item Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -ErrorAction SilentlyContinue }
    $began = [datetime]::Now
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = Start-Process -FilePath $Exe -ArgumentList '--version' -PassThru -WorkingDirectory $env:SystemRoot
    try {
        [void]$process.Handle
        while ($watch.Elapsed.TotalSeconds -lt 90) {
            $process.Refresh()
            if ($process.HasExited) {
                Start-Sleep -Seconds 3
                Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $began.AddSeconds(-2) } -ErrorAction SilentlyContinue |
                    Where-Object { $_.ProviderName -eq '.NET Runtime' } | Select-Object -First 1 |
                    ForEach-Object { Write-Host (($_.Message -split "`n" | Select-Object -First 12) -join "`n") }
                throw "Premature exit $($process.ExitCode)"
            }
            if ($process.MainWindowHandle -ne [IntPtr]::Zero) { return [int]$watch.ElapsedMilliseconds }
            Start-Sleep -Milliseconds 10
        }
        throw 'No window.'
    } finally {
        if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}
function Get-Median($Values) { if ($Values.Count) { (@($Values) | Sort-Object)[[int][Math]::Floor($Values.Count / 2)] } }
# Run each package from its own folder outside the build tree, as a user would after unzipping.
$run = @{}
foreach ($name in $names) {
    $folder = Join-Path $env:RUNNER_TEMP "run-$name"
    if ($name -like '*single*') {
        $null = New-Item -ItemType Directory -Force -Path $folder
        Copy-Item -LiteralPath (Join-Path $root.FullName "$name\sutty.exe") -Destination $folder
    } else { Copy-Item -LiteralPath (Join-Path $root.FullName $name) -Destination $folder -Recurse }
    $run[$name] = Join-Path $folder 'sutty.exe'
}
$extracted = Join-Path ([IO.Path]::GetTempPath()) '.net\sutty'
foreach ($probe in 'in place, default extraction', 'copied, custom extraction') {
    $result = try {
        if ($probe -like 'in place*') { Measure-Start (Join-Path $root.FullName 'opt-single\sutty.exe') '' }
        else { Measure-Start $run['opt-single'] (Join-Path $env:RUNNER_TEMP 'x-probe') }
    } catch { "$_" }
    Write-Host "PROBE opt-single ${probe}: $result"
}
$first = @{}; $repeat = @{}; $broken = @{}
foreach ($name in $names) { $first[$name] = @(); $repeat[$name] = @() }
# Interleave the variants so runner noise is shared between them.
foreach ($pass in 'first', 'repeat') {
    foreach ($round in 1..5) {
        foreach ($name in $names) {
            if ($broken[$name]) { continue }
            try {
                if ($pass -eq 'first') {
                    # A first start of a single file has to extract its content again.
                    if (Test-Path -LiteralPath $extracted) { Remove-Item -LiteralPath $extracted -Recurse -Force }
                    $first[$name] += Measure-Start $run[$name] ''
                } else {
                    if ($round -eq 1) { $null = Measure-Start $run[$name] '' }
                    $repeat[$name] += Measure-Start $run[$name] ''
                }
            } catch { $broken[$name] = "$_"; Write-Host "::warning::$name $_" }
        }
    }
}
$rows += @('', '### Startup: process start to first window (`--version`), 5 runs each', '',
    '| Variant | First start median ms | Runs | Repeat start median ms | Runs | Failure |', '| --- | ---: | --- | ---: | --- | --- |')
foreach ($name in $names) {
    $rows += "| $name | $(Get-Median $first[$name]) | $($first[$name] -join ', ') | $(Get-Median $repeat[$name]) | $($repeat[$name] -join ', ') | $($broken[$name]) |"
}

# Trimming, kept apart from the rest: it needs its own restore.
try {
    & dotnet restore $project -r win-x64 -p:Platform=x64 -p:Configuration=Release -p:PublishReadyToRun=false -p:PublishTrimmed=true --force-evaluate
    if ($LASTEXITCODE) { throw 'trim restore failed' }
    $log = Join-Path $root.FullName 'trim.log'
    $out = Join-Path $root.FullName 'trim-single'
    & dotnet publish $project @common @single -p:PublishTrimmed=true --output $out *> $log
    $exit = $LASTEXITCODE
    $warnings = @(Select-String -LiteralPath $log -Pattern 'warning (IL\d+)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    $rows += @('', '### Trimming experiment', '', "Publish exit code $exit. Trim warnings: $($warnings.Count) ($((($warnings | Group-Object | Sort-Object Count -Descending | Select-Object -First 8 | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', ')))")
    Select-String -LiteralPath $log -Pattern 'warning IL|error' | Select-Object -First 25 | ForEach-Object { Write-Host $_.Line.Substring(0, [Math]::Min(300, $_.Line.Length)) }
    if (!$exit) {
        .\.github\scripts\Measure-PublishSize.ps1 -Path (Join-Path $out 'sutty.exe') -Label 'trim-single' -JsonPath (Join-Path $root.FullName 'trim.json')
        $json = Get-Content -LiteralPath (Join-Path $root.FullName 'trim.json') -Raw | ConvertFrom-Json
        $launch = try { "window after $(Measure-Start (Join-Path $out 'sutty.exe') '') ms" } catch { "launch failed: $_" }
        $rows += "Trimmed single file: ZIP $('{0:N0}' -f $json.zipBytes), on disk $('{0:N0}' -f $json.diskBytes); $launch"
    }
} catch { $rows += @('', "Trimming experiment did not complete: $_") }

$text = $rows -join [Environment]::NewLine
Write-Host $text
Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $text -Encoding utf8NoBOM
