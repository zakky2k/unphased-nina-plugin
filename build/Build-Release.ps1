[CmdletBinding()]
param(
    [ValidateSet('Medium','Base')][string]$CacheProfile = 'Medium',
    [Parameter(Mandatory)][string]$Tag,
    [ValidateSet('All','Build','Tests','Assets')][string]$Stage = 'All',
    [string]$Repository,
    [string]$DownloadBase,
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
$releasePin = (Get-Content "$PSScriptRoot/../global.json" -Raw | ConvertFrom-Json).releaseSdkVersion
$selectedSdk = dotnet --version
if ($LASTEXITCODE -or !$releasePin -or $selectedSdk -ne $releasePin) {
    throw "Expected release SDK $releasePin, selected $selectedSdk. Use an isolated SDK installation."
}
Write-Verbose "Release SDK $selectedSdk" -Verbose
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
if (!$Repository) { $Repository = $UnphasedPublicReleaseRepository }
$settings = Get-ReleaseSettings -Tag $Tag -Repository $Repository -Channel $Channel -DownloadBase $DownloadBase
function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet failed with exit code $LASTEXITCODE." }
}
# Git can report a clean tree even when checkout filters changed source bytes.
# Portable PDB checksums must match the blobs fetched by the debugger.
function Assert-SourceBytes([string]$Checkout, [string]$Project) {
    $entries = @(git -C $Checkout -c core.quotepath=false ls-tree -r HEAD -- $Project)
    if ($LASTEXITCODE) { throw "Cannot inspect source tree: $Checkout" }
    $sources = @($entries | Where-Object { $_ -match '\.(cs|xaml)$' })
    if (!$sources.Count) { throw "No tracked sources in $Project." }
    $paths = @($sources | ForEach-Object { $_.Split("`t")[1] })
    $actual = @($paths | git -C $Checkout hash-object --no-filters --stdin-paths)
    if ($LASTEXITCODE -or $actual.Count -ne $paths.Count) { throw "Cannot hash $Project sources." }
    for ($i = 0; $i -lt $paths.Count; $i++) {
        $expected = ($sources[$i] -split '\s+')[2]
        if ($actual[$i] -cne $expected) {
            throw "SourceLink checksum mismatch for $($paths[$i]). Use a fresh clone with git clone -c core.autocrlf=false."
        }
    }
}

function Assert-PluginSourceLink([string]$Installer, [string]$Assembly, [string]$Revision, [string]$CoreRevision) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Installer)
    try {
        $buffer = [IO.MemoryStream]::new()
        $stream = $zip.GetEntry("$Assembly.pdb").Open()
        try { $stream.CopyTo($buffer) } finally { $stream.Dispose() }
        $buffer.Position = 0
        $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($buffer)
        try {
            $reader = $provider.GetMetadataReader()
            $links = @(foreach ($handle in $reader.CustomDebugInformation) {
                $item = $reader.GetCustomDebugInformation($handle)
                # Portable PDB Source Link custom debug information.
                if ($reader.GetGuid($item.Kind) -eq 'CC110556-A091-4D38-9FEC-25AB9A351A6A') {
                    [Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($item.Value)) | ConvertFrom-Json -AsHashtable
                }
            })
            $expected = "https://raw.githubusercontent.com/zakky2k/unphased-nina-plugin/$Revision/*"
            if ($links.Count -ne 1 -or $links[0].documents.Count -ne 2 -or
                $links[0].documents['/_/*'] -cne $expected) {
                throw 'Packaged symbols must link to the exact plugin and shared Core commits. Check the Git origin.'
            }
            $null = Get-SharedSourcePrefix $links[0].documents $CoreRevision
        } finally { $provider.Dispose() }
    } finally { $zip.Dispose() }
}


$root = Split-Path $PSScriptRoot
$sourceCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Could not determine the release source commit.' }
Assert-Checkout $root 'unphased-nina-plugin' $sourceCommit
Assert-SourceBytes $root 'src/UnphasedNina'
$core = (Resolve-Path -LiteralPath (Join-Path $root '../unphased-core')).Path
foreach ($override in $env:UnphasedCoreCheckoutRoot, $env:UnphasedCoreFeedSourceRoot) {
    if ($override -and (Resolve-Path -LiteralPath $override).Path -ne $core) {
        throw 'Release builds require the pinned sibling Core checkout.'
    }
}
Assert-SourceBytes $core 'src/UnphasedCore'
Assert-SourceBytes $core 'src/AtlasShared'
$coreRevision = ([xml](Get-Content "$root/UnphasedCore.pin" -Raw)).Project.PropertyGroup.UnphasedCoreCommit
Assert-Checkout $core 'unphased-core' $coreRevision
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
$notesName = "$basename-notes.md"
# The SDK resolves source links from the checkout origin. The manifest's
# Repository identifies plugin source. Homepage identifies the distribution site.
$metadata = @("-p:Version=$($settings.Version)", "-p:SourceRevisionId=$sourceCommit", "-p:EnableSourceLink=true",
    "-p:RepositoryUrl=$($settings.SourceRepositoryUrl)", "-p:PluginHomepage=$($settings.Homepage)",
    "-p:PluginChangelogUrl=$($settings.DownloadBase)/$notesName", "-p:PluginFeaturedImageUrl=$($settings.FeaturedImage)")
$previousMode = $env:UnphasedCoreMode
try {
$env:UnphasedCoreMode = 'Release'
# Standalone builds run all phases. Split builds require matching prior results.
$state = "$root/artifacts/release-build.stage"
$identity = "$sourceCommit/$coreRevision/$Tag/$Channel/$CacheProfile/sdk-$selectedSdk"
if ($Stage -in 'All','Build') {
    New-Item -ItemType Directory -Force "$root/artifacts" | Out-Null
    Set-Content $state 'incomplete'
    Invoke-Dotnet @('restore', $solution)
    Invoke-Dotnet (@('build', $solution, '-c', 'Release', '--no-restore') + $metadata)
    Set-Content $state "$identity/Build"
    if ($Stage -eq 'Build') { return }
}
if ($Stage -in 'All','Tests') {
    if ((Get-Content $state -Raw).Trim() -cne "$identity/Build") { throw 'Matching build required.' }
    Invoke-Dotnet @('test', $solution, '-c', 'Release', '--no-build', '--no-restore', '--',
        "NUnit.TestOutputXml=$root/artifacts/qualification/results/Plugin")
    Set-Content $state "$identity/Tests"
    if ($Stage -eq 'Tests') { return }
}
if ((Get-Content $state -Raw).Trim() -cne "$identity/Tests") { throw 'Passing regression tests required.' }
Set-Content $state "$identity/Packaging"
Invoke-Dotnet (@('msbuild', $project, '-t:PackagePlugin', '-p:Configuration=Release',
    "-p:PluginInstallerUrl=$($settings.DownloadBase)/$basename.zip",
    "-p:PluginSourceCommit=$sourceCommit",
    "-p:PluginChannel=$Channel", "-p:ReleaseCacheProfile=$CacheProfile") + $metadata)
$currentCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -or $currentCommit -ne $sourceCommit) { throw 'HEAD changed during the build.' }
Assert-Checkout $root 'unphased-nina-plugin' $sourceCommit
Assert-Checkout $core 'unphased-core' $coreRevision
$output = Join-Path $root 'artifacts/release'
[IO.File]::WriteAllText((Join-Path $output $notesName), (Get-ReleaseNotes $settings $sourceCommit))
& "$PSScriptRoot/Verify-ReleaseArtifacts.ps1" -CacheProfile $CacheProfile -Directory $output -Tag $Tag -Repository $Repository -AssemblyName $assemblyName -SourceCommit $sourceCommit -Channel $Channel -DownloadBase $DownloadBase
Assert-PluginSourceLink (Join-Path $output "$basename.zip") $assemblyName $sourceCommit $coreRevision
Write-Host "Validated release $Tag ($Channel). Assets: $output"

} finally { $env:UnphasedCoreMode = $previousMode }
