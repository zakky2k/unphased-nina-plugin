#Requires -Version 7.0
<#
.SYNOPSIS
Install a versioned Unphased Nights release from the public GitHub repository.

.EXAMPLE
pwsh -NoProfile -File ./build/Install-UnphasedRelease.ps1

.EXAMPLE
pwsh -NoProfile -File ./build/Install-UnphasedRelease.ps1 -Version 1.0.0.1 -StageOnly

.EXAMPLE
pwsh -NoProfile -File ./build/Install-UnphasedRelease.ps1 -InstallerZip .\UnphasedNina.1.0.0.1.zip -ManifestFile .\UnphasedNina.1.0.0.1.manifest.json
#>
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')][string]$Version = '1.0.0.1',
    [string]$InstallerZip,
    [string]$ManifestFile,
    [string]$NinaExecutable = (Join-Path $env:ProgramFiles "N.I.N.A. - Nighttime Imaging 'N' Astronomy/NINA.exe"),
    [string]$NinaDataDirectory = (Join-Path $env:LOCALAPPDATA 'NINA'),
    [switch]$StageOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-PlainPath([string]$Path) {
    for ($parent = $Path; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
        $item = Get-Item -LiteralPath $parent -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Deployment paths cannot pass through a filesystem link ($parent)."
        }
    }
}

function Assert-NinaClosed {
    if (Get-Process -Name NINA -ErrorAction SilentlyContinue) {
        throw 'Close N.I.N.A. before replacing the plugin. Use -StageOnly to verify and extract the release while it is open.'
    }
}

if (!$IsWindows) { throw 'This installer requires Windows.' }
if (!$StageOnly) { Assert-NinaClosed }
# Published versions through 1.11.0.0 remain at their original location.
$repository = if ([version]$Version -le [version]'1.11.0.0') {
    'zakky2k/unphased-nights-plugin-release'
} else {
    'zakky2k/unphased-nina-plugin'
}
$base = "https://github.com/$repository/releases/download/v$Version"
$name = "UnphasedNina.$Version"
$installerUrl = "$base/$name.zip"
$root = [IO.Path]::GetFullPath($NinaDataDirectory)
$destination = Join-Path $root 'Plugins/3.0.0/Unphased Nights'
$deploymentRoot = Join-Path $root 'UnphasedDeployments'
$deployment = Join-Path $deploymentRoot ('release-' + [Guid]::NewGuid().ToString('N'))
$staged = Join-Path $deployment 'stage'
$previous = Join-Path $deployment 'previous'
Assert-PlainPath $deployment
if (!$StageOnly) {
    Assert-PlainPath $destination
    if ((Test-Path -LiteralPath $destination) -and !(Test-Path -LiteralPath (Join-Path $destination 'UnphasedNina.dll') -PathType Leaf)) {
        throw "The destination exists but does not contain UnphasedNina.dll ($destination)."
    }
}

if (!$ManifestFile) {
    $manifest = Invoke-RestMethod -Uri "$base/$name.manifest.json" -TimeoutSec 30
} else {
    $manifest = Get-Content -LiteralPath $ManifestFile -Raw | ConvertFrom-Json
}
$publishedVersion = "$($manifest.Version.Major).$($manifest.Version.Minor).$($manifest.Version.Patch).$($manifest.Version.Build)"
if ($manifest.Name -cne 'Unphased Nights' -or
    $manifest.Identifier -ne '09572065-E196-4DBA-B954-48F84B351DD1' -or $publishedVersion -ne $Version -or
    $manifest.Installer.URL -cne $installerUrl -or $manifest.Installer.Type -ne 'ARCHIVE' -or
    $manifest.Installer.ChecksumType -ne 'SHA256' -or $manifest.Installer.Checksum -notmatch '^[a-f0-9]{64}$') {
    throw 'The manifest does not describe the selected Unphased Nights release.'
}
$minimum = $manifest.MinimumApplicationVersion
$required = [version]"$($minimum.Major).$($minimum.Minor).$($minimum.Patch).$($minimum.Build)"
if (!$StageOnly) {
    $hostVersion = [version](Get-Item -LiteralPath $NinaExecutable).VersionInfo.FileVersion
    if ($hostVersion -lt $required) { throw "This release needs N.I.N.A. $required or later. Found $hostVersion." }
}

New-Item -ItemType Directory -Path $deployment -Force | Out-Null
if (!$InstallerZip) {
    $InstallerZip = Join-Path $deployment "$name.zip"
    Invoke-WebRequest -Uri $installerUrl -OutFile $InstallerZip -TimeoutSec 180
}
$archive = (Resolve-Path -LiteralPath $InstallerZip).Path
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $manifest.Installer.Checksum) {
    throw 'The installer SHA-256 does not match the release manifest.'
}
[IO.Compression.ZipFile]::ExtractToDirectory($archive, $staged)
$assembly = Get-Item -LiteralPath (Join-Path $staged 'UnphasedNina.dll')
if ($assembly.VersionInfo.FileVersion -ne $Version) { throw 'The installer DLL version does not match the release.' }

if ($StageOnly) {
    Write-Output "Verified and extracted Unphased Nights $Version to $staged"
    return
}

Assert-NinaClosed
Assert-PlainPath $destination
New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
$hasPrevious = Test-Path -LiteralPath $destination
if ($hasPrevious) { [IO.Directory]::Move($destination, $previous) }
try {
    [IO.Directory]::Move($staged, $destination)
} catch {
    if ($hasPrevious) { [IO.Directory]::Move($previous, $destination) }
    throw
}
Write-Output "Installed Unphased Nights $Version for N.I.N.A. $hostVersion at $destination"
if ($hasPrevious) { Write-Output "Previous plugin saved at $previous" }
Write-Output 'Start N.I.N.A. and open Unphased Nights from the Imaging tab.'
