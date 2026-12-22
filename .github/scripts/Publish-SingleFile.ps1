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
    # The EXE is stored compressed. Everything is still extracted on first start (#86).
    '-p:EnableCompressionInSingleFile=true',
    '-p:GenerateAppxPackageOnBuild=false', '-p:AppxPackageSigningEnabled=false',
    '-p:PublishReadyToRun=false', '-p:PublishTrimmed=false', '-p:DebugSymbols=false', '-p:DebugType=None')
& dotnet @publish
if ($LASTEXITCODE) { throw 'Single-file publish failed.' }
$files = @(Get-ChildItem -LiteralPath $OutputDirectory -File -Recurse -Force)
$exe = Get-Item -LiteralPath (Join-Path $OutputDirectory 'sutty.exe')
if ($files.Count -ne 1 -or $exe.VersionInfo.ProductName -ne 'Sutty') {
    throw 'Expected one Sutty apphost.'
}

$count = & (Join-Path $PSScriptRoot 'Assert-SingleFileBundle.ps1') -Path $exe.FullName
Write-Host "Verified $count entries in unsigned sutty.exe. SHA256 $((Get-FileHash -LiteralPath $exe.FullName).Hash)"
