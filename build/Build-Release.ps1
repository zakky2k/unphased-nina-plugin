[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$Repository,
    [string]$DownloadBase,
    [string]$AtlasCacheSetPath = $env:UNPHASED_ATLAS_CACHE_SET,
    [string]$MarsCacheZipPath,
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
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
            $shared = "https://raw.githubusercontent.com/zakky2k/unphased-core/$CoreRevision/*"
            if ($links.Count -ne 1 -or $links[0].documents.Count -ne 2 -or
                $links[0].documents['/_/*'] -cne $expected -or $links[0].documents['/_1/*'] -cne $shared) {
                throw 'Packaged symbols must link to the exact plugin and shared Core commits. Check the Git origin.'
            }
        } finally { $provider.Dispose() }
    } finally { $zip.Dispose() }
}


$root = Split-Path $PSScriptRoot
$sourceCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Could not determine the release source commit.' }
$changes = git -C $root status --porcelain
if ($LASTEXITCODE -or $changes) { throw 'Build the release from a clean, committed checkout.' }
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
# The SDK resolves source links from the checkout origin. The manifest's
# Repository identifies plugin source. Homepage identifies the distribution site.
$metadata = @("-p:Version=$($settings.Version)", "-p:SourceRevisionId=$sourceCommit", "-p:EnableSourceLink=true",
    "-p:RepositoryUrl=$($settings.SourceRepositoryUrl)", "-p:PluginHomepage=$($settings.Homepage)",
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
[IO.File]::WriteAllText((Join-Path $output $notesName), (Get-ReleaseNotes $settings))
Export-ReleaseSource -Root $root -Commit $sourceCommit -Prefix $sourceName -OutputPath (Join-Path $output "$sourceName.zip")
& "$PSScriptRoot/Verify-ReleaseArtifacts.ps1" -Directory $output -Tag $Tag -Repository $Repository -AssemblyName $assemblyName -SourceCommit $sourceCommit -Channel $Channel -DownloadBase $DownloadBase
Assert-PluginSourceLink (Join-Path $output "$basename.zip") $assemblyName $sourceCommit $coreRevision
Write-Host "Validated release $Tag ($Channel). Assets: $output"

} finally { $env:UnphasedCoreMode = $previousMode }
