[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$Repository = 'zakky2k/unphased-nights-plugin-release',
    [string]$DownloadBase,
    [string]$AtlasCacheSetPath = $env:UNPHASED_ATLAS_CACHE_SET,
    [string]$MarsCacheZipPath,
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
$settings = Get-ReleaseSettings -Tag $Tag -Repository $Repository -Channel $Channel -DownloadBase $DownloadBase
function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet failed with exit code $LASTEXITCODE." }
}
$root = Split-Path $PSScriptRoot
$sourceCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Could not determine the release source commit.' }
$changes = git -C $root status --porcelain
if ($LASTEXITCODE -or $changes) { throw 'Build the release from a clean, committed checkout.' }
$localTag = git -C $root tag --list $Tag
if ($LASTEXITCODE) { throw 'Could not check the local release tag.' }
if ($localTag) {
    $tagCommit = git -C $root rev-parse --verify "refs/tags/${Tag}^{commit}"
    if ($LASTEXITCODE -or $tagCommit -ne $sourceCommit) { throw "$Tag points to a different commit." }
}
$solution = Join-Path $root 'UnphasedNina.slnx'
$project = Join-Path $root 'src/UnphasedNina/UnphasedNina.csproj'
$assemblyName = (& dotnet msbuild $project -getProperty:AssemblyName).Trim()
if ($LASTEXITCODE -or [string]::IsNullOrWhiteSpace($assemblyName)) { throw 'Could not read AssemblyName.' }
$basename = "$assemblyName.$($settings.Version)"
$sourceName = "$basename-source"
$notesName = "$basename-notes.md"
# The public source is a versioned archive. Debug symbols can resolve a local extracted copy.
$metadata = @("-p:Version=$($settings.Version)", "-p:SourceRevisionId=$sourceCommit", "-p:EnableSourceLink=false",
    "-p:RepositoryUrl=$($settings.Homepage)", "-p:PluginHomepage=$($settings.Homepage)",
    "-p:PluginChangelogUrl=$($settings.DownloadBase)/$notesName", "-p:PluginFeaturedImageUrl=$($settings.FeaturedImage)")
$previousMode = $env:UnphasedCoreMode
try {
$env:UnphasedCoreMode = 'Release'
Invoke-Dotnet @('restore', $solution)
Invoke-Dotnet (@('build', $solution, '-c', 'Release', '--no-restore') + $metadata)
Invoke-Dotnet @('test', $solution, '-c', 'Release', '--no-build', '--no-restore')
Invoke-Dotnet (@('msbuild', $project, '-t:PackagePlugin', '-p:Configuration=Release',
    "-p:PluginInstallerUrl=$($settings.DownloadBase)/$basename.zip",
    "-p:PluginSourceSnapshotUrl=$($settings.DownloadBase)/$sourceName.zip",
    "-p:PluginChannel=$Channel", "-p:AtlasCacheSetPath=$AtlasCacheSetPath",
    "-p:MarsCacheZipPath=$MarsCacheZipPath") + $metadata)
$currentCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -or $currentCommit -ne $sourceCommit) { throw 'HEAD changed during the build.' }
$changes = git -C $root status --porcelain
if ($LASTEXITCODE -or $changes) { throw 'The checkout changed during the build.' }
$output = Join-Path $root 'artifacts/release'
Export-ReleaseSource -Root $root -Commit $sourceCommit -Prefix $sourceName -OutputPath (Join-Path $output "$sourceName.zip")
& "$PSScriptRoot/Verify-ReleaseArtifacts.ps1" -Directory $output -Tag $Tag -Repository $Repository -AssemblyName $assemblyName -SourceCommit $sourceCommit -Channel $Channel -DownloadBase $DownloadBase
Write-Host "Validated release $Tag ($Channel). Assets: $output"

} finally { $env:UnphasedCoreMode = $previousMode }
