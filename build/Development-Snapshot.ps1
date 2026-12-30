# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Capture')]
    [ValidatePattern('^[0-9]{3,}$')][string]$Number,
    [Parameter(Mandatory, ParameterSetName='Compare')][string]$Record,
    [Parameter(Mandatory, ParameterSetName='Compare')][ValidatePattern('^[a-f0-9]{64}$')][string]$RecordSha256,
    [Parameter(Mandatory, ParameterSetName='Compare')][string]$Installer,
    [Parameter(Mandatory)][ValidateSet('Base','Medium')][string]$CacheProfile,
    [string]$Checkout = (Split-Path $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
$plugin = (Resolve-Path -LiteralPath $Checkout).Path
$core = (Resolve-Path -LiteralPath "$plugin/../unphased-core").Path

function Get-BuildInputs {
    $pin = ([xml](Get-Content "$plugin/UnphasedCore.pin" -Raw)).Project.PropertyGroup
    $props = [xml](Get-Content "$plugin/build/Plugin.props" -Raw)
    $version = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    if ($version -cnotmatch '\A\d+\.\d+\.\d+\.\d+\z') { throw 'Invalid plugin version.' }
    [ordered]@{
        Plugin = Get-CheckoutIdentity $plugin 'unphased-nina-plugin'
        Core = Get-CheckoutIdentity $core 'unphased-core'
        CorePin = $pin.UnphasedCoreCommit
        CoreVersion = $pin.UnphasedCoreVersion
        Version = $version
        CacheProfile = $CacheProfile
    }
}

function Get-SnapshotHashes([string]$Zip) {
    $manifest = [IO.Path]::ChangeExtension($Zip, 'manifest.json')
    $metadata = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    $hash = (Get-FileHash -LiteralPath $Zip).Hash
    if ($metadata.Installer.ChecksumType -cne 'SHA256' -or $metadata.Installer.Checksum -ne $hash) {
        throw 'Installer differs from the snapshot manifest.'
    }
    [ordered]@{ Installer = $hash; Manifest = (Get-FileHash -LiteralPath $manifest).Hash }
}

$inputs = Get-BuildInputs
if ($PSCmdlet.ParameterSetName -eq 'Compare') {
    # Use a separately retained digest. Never execute commands from a receipt.
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Record).Path)
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ne $RecordSha256) {
        throw 'Unexpected snapshot record digest.'
    }
    $saved = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -AsHashtable
    if ($saved.Schema -cne 'development-snapshot-v1' -or
        $saved.Id -cnotmatch ('\A' + [regex]::Escape($saved.Inputs.Version) + '_dev\.[0-9]{3,}\z')) {
        throw 'Invalid development snapshot.'
    }
    $hashes = Get-SnapshotHashes $Installer
    foreach ($key in $hashes.Keys) {
        if ($hashes[$key] -ne $saved.SHA256[$key]) { throw "Snapshot $key changed." }
    }
    foreach ($name in 'Plugin','Core') {
        if ($saved.Inputs[$name].Dirty -or $saved.Inputs[$name].LocalProps) {
            throw "$name had local changes. Commit intended inputs and rebuild a new snapshot."
        }
    }
    Assert-Checkout $plugin 'unphased-nina-plugin' $saved.Inputs.Plugin.Commit
    Assert-Checkout $core 'unphased-core' $saved.Inputs.Core.Commit
    foreach ($key in 'CorePin','CoreVersion','Version','CacheProfile') {
        if ($inputs[$key] -cne $saved.Inputs[$key]) { throw "$key differs. Rebuild and requalify." }
    }
    if ($inputs.Core.Commit -cne $inputs.CorePin) { throw 'Snapshot Core does not match the committed pin.' }
    Write-Output "Matched $($saved.Id). Run a fresh release build and qualification. Do not publish the development installer."
    return
}

$id = "$($inputs.Version)_dev.$Number"
$directory = "$plugin/artifacts/snapshots/$id"
if (Test-Path -LiteralPath $directory) { throw "Snapshot $id already exists." }
# Reuse one development staging tree without overwriting qualification assets.
$work = "$plugin/artifacts/snapshot-build"
$project = "$plugin/src/UnphasedNina/UnphasedNina.csproj"
Push-Location $plugin
try {
    & dotnet msbuild $project -restore -t:PackagePlugin -p:Configuration=Release -p:UnphasedCoreMode=Development @(
        "-p:UnphasedCoreSourceRoot=$core", "-p:UnphasedCoreCheckoutRoot=$core",
        "-p:PluginArtifactDirectory=$work", "-p:ReleaseCacheProfile=$CacheProfile",
        '-p:PluginSourceCommit=', '-p:PluginInstallerUrl='
    )
    if ($LASTEXITCODE) { throw 'Snapshot build failed.' }
} finally { Pop-Location }
if ((Get-BuildInputs | ConvertTo-Json -Depth 4) -cne ($inputs | ConvertTo-Json -Depth 4)) {
    throw 'Checkout state changed during packaging.'
}

$base = "UnphasedNina.$($inputs.Version)"
$zip = "$work/release/$base.zip"
$hashes = Get-SnapshotHashes $zip
$stage = "$work/stage/Release"
Assert-StagedRevisions $stage $inputs.Plugin.Commit $inputs.Core.Commit
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($name in 'UnphasedNina.dll','UnphasedCore.dll','renderer/Unphased.Orrery.dll','UnphasedNina.pdb') {
        $path = Join-Path $stage $name
        $stream = $archive.GetEntry($name).Open()
        try { $digest = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($digest -ne (Get-FileHash -LiteralPath $path).Hash) { throw "Staged $name differs from package." }
    }
} finally { $archive.Dispose() }

$null = New-Item -ItemType Directory -Path $directory
foreach ($suffix in 'zip','manifest.json') {
    Copy-Item -LiteralPath "$work/release/$base.$suffix" -Destination $directory
}
$copy = Get-SnapshotHashes "$directory/$base.zip"
if ($copy.Installer -ne $hashes.Installer -or $copy.Manifest -ne $hashes.Manifest) { throw 'Snapshot changed during copy.' }
$path = "$directory/snapshot.json"
[ordered]@{ Schema = 'development-snapshot-v1'; Id = $id; Inputs = $inputs; SHA256 = $hashes } |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $path -Encoding utf8
if ($inputs.Plugin.Dirty -or $inputs.Core.Dirty -or $inputs.Plugin.LocalProps -or $inputs.Core.LocalProps -or
    $inputs.CorePin -cne $inputs.Core.Commit) {
    Write-Warning 'Local edits, overrides or mismatched pin. This snapshot cannot be matched to a clean release candidate.'
}
Get-FileHash -LiteralPath $path
