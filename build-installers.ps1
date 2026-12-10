<#
.SYNOPSIS
    Builds Windows installers for the UnderMine launcher.

.DESCRIPTION
    Debug installer:
      - configuration: Debug
      - API: https://staging.undermine.click/
      - .env source: .env.debug
      - Velopack pack id: UnderMineDebug

    Release installer:
      - configuration: Release
      - API: https://api.undermine.click/
      - .env source: .env.release
      - Velopack pack id: UnderMine

    Both installers are self-contained win-x64 builds. The selected .env file is
    copied into the publish folder as ".env", so the installed launcher reads its
    API settings from the environment file next to the executable.

.PARAMETER Target
    Both (default), Debug or Release.

.PARAMETER DebugVersion
    SemVer version for the debug installer (default: 1.0.0-debug.1).

.PARAMETER ReleaseVersion
    SemVer version for the release installer (default: 1.0.0).

.PARAMETER Runtime
    .NET runtime identifier (default: win-x64).

.EXAMPLE
    .\build-installers.ps1

.EXAMPLE
    .\build-installers.ps1 -Target Debug

.EXAMPLE
    .\build-installers.ps1 -ReleaseVersion 1.2.0
#>
[CmdletBinding()]
param(
    [ValidateSet('Both', 'Debug', 'Release')]
    [string]$Target = 'Both',

    [string]$DebugVersion = '1.0.0-debug.1',

    [string]$ReleaseVersion = '1.0.0',

    [string]$Runtime = 'win-x64',

    [string]$DebugEnvFile = '.env.debug',

    [string]$ReleaseEnvFile = '.env.release'
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'UnderMineLauncher\UnderMineLauncher.csproj'
$artifactsRoot = Join-Path $root 'artifacts'

if (-not (Test-Path -LiteralPath $project)) {
    throw "Launcher project not found: $project"
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet CLI is not installed or not on PATH.'
}

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
    Write-Host 'Velopack CLI (vpk) is not installed. Installing it globally...' -ForegroundColor Yellow
    dotnet tool install --global vpk
    $toolsPath = Join-Path $env:USERPROFILE '.dotnet\tools'
    if (Test-Path -LiteralPath $toolsPath) {
        $env:PATH = "$toolsPath;$env:PATH"
    }
    if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
        throw 'vpk is still not available on PATH after installation.'
    }
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Build-Installer {
    param(
        [Parameter(Mandatory = $true)][string]$Configuration,
        [Parameter(Mandatory = $true)][string]$EnvironmentFile,
        [Parameter(Mandatory = $true)][string]$PackId,
        [Parameter(Mandatory = $true)][string]$PackVersion,
        [Parameter(Mandatory = $true)][string]$ApiUrl
    )

    $envPath = if ([IO.Path]::IsPathRooted($EnvironmentFile)) {
        $EnvironmentFile
    } else {
        Join-Path $root $EnvironmentFile
    }

    if (-not (Test-Path -LiteralPath $envPath)) {
        throw "Environment file not found: $envPath. Copy .env.example to $EnvironmentFile and fill the API settings, or pass -DebugEnvFile / -ReleaseEnvFile. Local env files are gitignored; CI reads the ENV_FILE secret."
    }

    $workDir = Join-Path $artifactsRoot $Configuration.ToLowerInvariant()
    $publishDir = Join-Path $workDir 'publish'
    $releaseDir = Join-Path $workDir 'releases'

    Write-Host ''
    Write-Host "=== $Configuration installer ===" -ForegroundColor Cyan
    Write-Host "API:       $ApiUrl"
    Write-Host "Pack id:   $PackId"
    Write-Host "Version:   $PackVersion"
    Write-Host "Publish:   $publishDir"
    Write-Host "Releases:  $releaseDir"

    Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $publishDir, $releaseDir | Out-Null

    & dotnet publish $project `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:Version=$PackVersion `
        -o $publishDir `
        --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $Configuration (exit code $LASTEXITCODE)."
    }

    Copy-Item -LiteralPath $envPath -Destination (Join-Path $publishDir '.env') -Force

    # appsettings.json is no longer part of the launcher; remove stale copies if any.
    $staleSettings = Join-Path $publishDir 'appsettings.json'
    if (Test-Path -LiteralPath $staleSettings) {
        Remove-Item -LiteralPath $staleSettings -Force
    }

    & vpk pack `
        --packId $PackId `
        --packVersion $PackVersion `
        --packDir $publishDir `
        --mainExe UnderMineLauncher.exe `
        --outputDir $releaseDir | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "vpk pack failed for $Configuration (exit code $LASTEXITCODE)."
    }

    $installers = @(Get-ChildItem -LiteralPath $releaseDir -Filter '*Setup.exe' -File)
    if ($installers.Count -eq 0) {
        throw "No installer was produced in $releaseDir."
    }

    Write-Host 'Installer(s):' -ForegroundColor Green
    $installers | ForEach-Object { Write-Host "  $($_.FullName)" }

    return $installers
}

$built = @()

if ($Target -in @('Both', 'Debug')) {
    $built += Build-Installer `
        -Configuration 'Debug' `
        -EnvironmentFile $DebugEnvFile `
        -PackId 'UnderMineDebug' `
        -PackVersion $DebugVersion `
        -ApiUrl 'https://staging.undermine.click/'
}

if ($Target -in @('Both', 'Release')) {
    $built += Build-Installer `
        -Configuration 'Release' `
        -EnvironmentFile $ReleaseEnvFile `
        -PackId 'UnderMine' `
        -PackVersion $ReleaseVersion `
        -ApiUrl 'https://api.undermine.click/'
}

Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
$built | ForEach-Object { Write-Host $_.FullName }
