<#
.SYNOPSIS
    Builds Velopack packages for the UnderMine launcher (Windows, Linux and macOS).

.DESCRIPTION
    Debug build:
- configuration: Debug
- API: https://staging.undermine.click/
- .env source: .env.debug
- Velopack pack id: UnderMineDebug

    Release build:
- configuration: Release
- API: https://api.undermine.click/
- .env source: .env.release
- Velopack pack id: UnderMine

    Self-contained packages are produced for the current OS/runtime. On Windows
    the script additionally builds a GUI MSI wrapper around Velopack Setup.exe.
    Linux produces an AppImage and macOS produces a .pkg plus a portable zip.

.PARAMETER Target
    Both (default), Debug or Release.

.PARAMETER DebugVersion
    SemVer version for the debug installer (default: 1.0.0-debug.1).

.PARAMETER ReleaseVersion
    SemVer version for the release installer (default: 1.0.0).

.PARAMETER Runtime
    .NET runtime identifier (default: win-x64). Use linux-x64, osx-x64 or
    osx-arm64 when packaging on the corresponding OS.

.PARAMETER Channel
    Optional Velopack channel name (for example win-debug or linux-x64-release).
    CI sets a unique channel per OS, architecture and release type.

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

    [string]$Channel = '',

    [string]$DebugEnvFile = '.env.debug',

    [string]$ReleaseEnvFile = '.env.release'
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$launcherDir = Join-Path $root 'UnderMineLauncher'
$project = Join-Path $launcherDir 'UnderMineLauncher.csproj'
$artifactsRoot = Join-Path $root 'artifacts'

$runningOnWindows = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::Windows)
$runningOnMacOS = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::OSX)
$runningOnLinux = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
    [System.Runtime.InteropServices.OSPlatform]::Linux)

if ($runningOnWindows -and $Runtime -notlike 'win-*') {
    throw "On Windows use a win-* runtime (got '$Runtime')."
}
if ($runningOnLinux -and $Runtime -notlike 'linux-*') {
    throw "On Linux use a linux-* runtime (got '$Runtime')."
}
if ($runningOnMacOS -and $Runtime -notlike 'osx-*') {
    throw "On macOS use an osx-* runtime (got '$Runtime')."
}

if (-not (Test-Path -LiteralPath $project)) {
    throw "Launcher project not found: $project"
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet CLI is not installed or not on PATH.'
}

function Ensure-DotnetGlobalTool {
    param(
        [Parameter(Mandatory = $true)][string]$CommandName,
        [Parameter(Mandatory = $true)][string]$PackageId
    )

    if (-not (Get-Command $CommandName -ErrorAction SilentlyContinue)) {
        Write-Host "$PackageId ($CommandName) is not installed. Installing it globally..." -ForegroundColor Yellow
        & dotnet tool install --global $PackageId | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to install $PackageId (exit code $LASTEXITCODE)."
        }

        $toolsPath = if ($runningOnWindows) {
            Join-Path $env:USERPROFILE '.dotnet\tools'
        } else {
            Join-Path $HOME '.dotnet/tools'
        }
        if ((Test-Path -LiteralPath $toolsPath) -and ($env:PATH -notlike "*$toolsPath*")) {
            $env:PATH = "$toolsPath$([IO.Path]::PathSeparator)$env:PATH"
        }

        if (-not (Get-Command $CommandName -ErrorAction SilentlyContinue)) {
            throw "$CommandName is still not available on PATH after installation."
        }
    }
}

$wixVersion = '5.0.2'
$wixUiExt = "WixToolset.UI.wixext/$wixVersion"

Ensure-DotnetGlobalTool -CommandName 'vpk' -PackageId 'vpk'

if ($runningOnWindows) {
    $globalTools = (& dotnet tool list --global | Out-String)
    if ($globalTools -notmatch "(?m)^wix\s+$([regex]::Escape($wixVersion))\b") {
        if ($globalTools -match '(?m)^wix\s+') {
            Write-Host "Switching wix to $wixVersion (without OSMF EULA)..." -ForegroundColor Yellow
            & dotnet tool uninstall --global wix | Out-Host
            if ($LASTEXITCODE -ne 0) {
                throw "Failed to uninstall existing wix (exit code $LASTEXITCODE)."
            }
        } else {
            Write-Host "Installing wix $wixVersion globally..." -ForegroundColor Yellow
        }

        & dotnet tool install --global wix --version $wixVersion | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to install wix $wixVersion (exit code $LASTEXITCODE)."
        }

        $toolsPath = Join-Path $env:USERPROFILE '.dotnet\tools'
        if ((Test-Path -LiteralPath $toolsPath) -and ($env:PATH -notlike "*$toolsPath*")) {
            $env:PATH = "$toolsPath;$env:PATH"
        }
    }

    $wixExtensions = (& wix extension list -g | Out-String)
    if ($wixExtensions -notmatch "WixToolset\.UI\.wixext.*$([regex]::Escape($wixVersion))") {
        Write-Host "Installing $wixUiExt..." -ForegroundColor Yellow
        & wix extension add -g $wixUiExt | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to install $wixUiExt (exit code $LASTEXITCODE)."
        }
    }
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Build-MsiWrapper {
    param(
        [Parameter(Mandatory = $true)][string]$WorkDir,
        [Parameter(Mandatory = $true)][string]$ReleaseDir,
        [Parameter(Mandatory = $true)][string]$PackId,
        [Parameter(Mandatory = $true)][string]$ProductName,
        [Parameter(Mandatory = $true)][string]$PackVersion,
        [Parameter(Mandatory = $true)][string]$UpgradeCode,
        [Parameter(Mandatory = $true)][string]$ComponentGuid,
        [Parameter(Mandatory = $true)][string]$SetupExePath
    )

    # MSI поддерживает только числовой формат Major.Minor.Build (без -debug.1).
    # For debug builds use the pre-release number as the patch component so
    # 1.2.0-debug.3 -> 1.2.3 and newer debug MSI packages actually upgrade.
    $msiVersion = ($PackVersion -split '[-+]')[0]
    if ($PackVersion -match '-(?:debug|dev|beta)\.(\d+)$') {
        $msiParts = $msiVersion.Split('.')
        if ($msiParts.Count -eq 3) {
            $msiParts[2] = $matches[1]
            $msiVersion = $msiParts -join '.'
        }
    }
    $wxsPath = Join-Path $WorkDir 'installer.wxs'
    $msiPath = Join-Path $ReleaseDir "$PackId-$Runtime-Setup.msi"

    $wxsContent = @'
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"
     xmlns:ui="http://wixtoolset.org/schemas/v4/wxs/ui">
  <Package Name="$(var.ProductName)"
           Manufacturer="UnderMine"
           Version="$(var.MsiVersion)"
           UpgradeCode="$(var.UpgradeCode)"
           Scope="perUser">

    <MajorUpgrade DowngradeErrorMessage="A newer version of [ProductName] is already installed." />

    <Property Id="ARPSYSTEMCOMPONENT" Value="1" />

    <StandardDirectory Id="LocalAppDataFolder">
      <Directory Id="INSTALLFOLDER" Name="$(var.PackId)" />
    </StandardDirectory>

    <Feature Id="MainFeature" Title="$(var.ProductName)" Level="1">
      <Component Id="WrapperMarker" Directory="INSTALLFOLDER" Guid="$(var.ComponentGuid)">
        <RegistryValue Root="HKCU"
                       Key="Software\UnderMine\$(var.PackId)"
                       Name="MsiWrapper"
                       Type="integer"
                       Value="1"
                       KeyPath="yes" />
        <RemoveFolder Id="RemoveInstallFolder" On="uninstall" />
      </Component>
    </Feature>

    <Binary Id="VelopackSetupExe" SourceFile="$(var.SetupExePath)" />

    <CustomAction Id="RunVelopackSetup"
                  BinaryRef="VelopackSetupExe"
                  ExeCommand='--silent --installto "[INSTALLFOLDER]\"'
                  Execute="immediate"
                  Return="check" />

    <InstallExecuteSequence>
      <Custom Action="RunVelopackSetup" After="InstallFinalize"
              Condition="NOT Installed OR UPGRADINGPRODUCTCODE" />
    </InstallExecuteSequence>

    <ui:WixUI Id="WixUI_InstallDir" InstallDirectory="INSTALLFOLDER" />
  </Package>
</Wix>
'@

    [IO.File]::WriteAllText($wxsPath, $wxsContent, [Text.UTF8Encoding]::new($false))

    $wixArch = switch ($Runtime) {
        'win-x64'   { 'x64' }
        'win-x86'   { 'x86' }
        'win-arm64' { 'arm64' }
        default     { 'x64' }
    }

    & wix build $wxsPath `
        -ext WixToolset.UI.wixext `
        -arch $wixArch `
        -d "PackId=$PackId" `
        -d "ProductName=$ProductName" `
        -d "MsiVersion=$msiVersion" `
        -d "UpgradeCode=$UpgradeCode" `
        -d "ComponentGuid=$ComponentGuid" `
        -d "SetupExePath=$SetupExePath" `
        -o $msiPath | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "wix build failed for $PackId (exit code $LASTEXITCODE)."
    }

    return Get-Item -LiteralPath $msiPath
}

function Build-Installer {
    param(
        [Parameter(Mandatory = $true)][string]$Configuration,
        [Parameter(Mandatory = $true)][string]$EnvironmentFile,
        [Parameter(Mandatory = $true)][string]$PackId,
        [Parameter(Mandatory = $true)][string]$ProductName,
        [Parameter(Mandatory = $true)][string]$PackVersion,
        [Parameter(Mandatory = $true)][string]$ApiUrl,
        [Parameter(Mandatory = $true)][string]$UpgradeCode,
        [Parameter(Mandatory = $true)][string]$ComponentGuid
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
    Write-Host "Runtime:   $Runtime"
    Write-Host "Channel:   $(if ($Channel) { $Channel } else { '<default>' })"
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

    $vpkArgs = @(
        'pack'
        '--packId', $PackId
        '--packVersion', $PackVersion
        '--packDir', $publishDir
        '--packTitle', $ProductName
        '--packAuthors', 'UnderMine'
        '--runtime', $Runtime
        '--outputDir', $releaseDir
    )

    if ($Channel) {
        $vpkArgs += @('--channel', $Channel)
    }

    if ($runningOnWindows) {
        $vpkArgs += @(
            '--mainExe', 'UnderMineLauncher.exe'
            '--icon', (Join-Path $launcherDir '256x256.ico')
        )
    } elseif ($runningOnMacOS) {
        $vpkArgs += @(
            '--mainExe', 'UnderMineLauncher'
            '--icon', (Join-Path $launcherDir 'AppIcon.icns')
        )
    } else {
        $vpkArgs += @(
            '--mainExe', 'UnderMineLauncher'
            '--icon', (Join-Path $launcherDir '256x256.png')
        )
    }

    & vpk @vpkArgs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "vpk pack failed for $Configuration (exit code $LASTEXITCODE)."
    }

    $installers = @()

    if ($runningOnWindows) {
        $setupInstallers = @(Get-ChildItem -LiteralPath $releaseDir -Filter '*Setup.exe' -File)
        if ($setupInstallers.Count -eq 0) {
            throw "No Setup.exe installer was produced in $releaseDir."
        }

        $msiFile = Build-MsiWrapper `
            -WorkDir $workDir `
            -ReleaseDir $releaseDir `
            -PackId $PackId `
            -ProductName $ProductName `
            -PackVersion $PackVersion `
            -UpgradeCode $UpgradeCode `
            -ComponentGuid $ComponentGuid `
            -SetupExePath $setupInstallers[0].FullName

        $installers = @($setupInstallers + $msiFile)
    } elseif ($runningOnMacOS) {
        $packages = @(Get-ChildItem -LiteralPath $releaseDir -Filter '*.pkg' -File)
        $portable = @(Get-ChildItem -LiteralPath $releaseDir -Filter '*.zip' -File)
        if ($packages.Count -eq 0 -and $portable.Count -eq 0) {
            throw "No .pkg or portable .zip was produced in $releaseDir."
        }
        $installers = @($packages + $portable)
    } else {
        $appImages = @(Get-ChildItem -LiteralPath $releaseDir -Filter '*.AppImage' -File)
        if ($appImages.Count -eq 0) {
            throw "No .AppImage was produced in $releaseDir."
        }
        $installers = $appImages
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
        -ProductName 'UnderMine Launcher (Debug)' `
        -PackVersion $DebugVersion `
        -ApiUrl 'https://staging.undermine.click/' `
        -UpgradeCode '6E9D3B4A-7C21-4F08-9B42-1F8E5D3A9C01' `
        -ComponentGuid '8B14E7C2-4D53-4A91-8F26-3C7A9E1B2D02'
}

if ($Target -in @('Both', 'Release')) {
    $built += Build-Installer `
        -Configuration 'Release' `
        -EnvironmentFile $ReleaseEnvFile `
        -PackId 'UnderMine' `
        -ProductName 'UnderMine Launcher' `
        -PackVersion $ReleaseVersion `
        -ApiUrl 'https://api.undermine.click/' `
        -UpgradeCode '2A4F8C1D-9E63-4B75-A1D8-7C5E2F9B4A10' `
        -ComponentGuid '5D71A9E4-2B86-4C13-9E47-6A2D8F3C5B11'
}

Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
$built | ForEach-Object { Write-Host $_.FullName }