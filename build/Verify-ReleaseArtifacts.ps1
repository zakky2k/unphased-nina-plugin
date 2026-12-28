[CmdletBinding()]
param(
    [string]$CoreSourceRoot = "$PSScriptRoot/../../unphased-core",
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Tag,
    [string]$Repository,
    [string]$DownloadBase,
    [ValidatePattern('^[A-Za-z0-9_.-]+$')][string]$AssemblyName = 'UnphasedNina',
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$SourceCommit,
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Release-Settings.ps1"
$AtlasPackagePrefix = 'atlas-cache/'
$MarsPackagePrefix = 'mars-atlas/'
. "$CoreSourceRoot/build/Orrery-Package.ps1"
. "$PSScriptRoot/Terrain-Package.ps1"
if (!$Repository) { $Repository = $UnphasedPublicReleaseRepository }
$settings = Get-ReleaseSettings -Tag $Tag -Repository $Repository -Channel $Channel -DownloadBase $DownloadBase
$archiveName = "$AssemblyName.$($settings.Version).zip"
$archivePath = Join-Path $Directory $archiveName
$manifestPath = Join-Path $Directory "$AssemblyName.$($settings.Version).manifest.json"
$sourceName = "$AssemblyName.$($settings.Version)-source"
$sourcePath = Join-Path $Directory "$sourceName.zip"
$json = Get-Content -LiteralPath $manifestPath -Raw
if (!(Test-Json -Json $json -SchemaFile "$PSScriptRoot/vendor/manifest.schema.json")) { throw 'Invalid manifest.' }
$manifest = $json | ConvertFrom-Json
# The vendored manifest writer emits Channel only for beta releases.
$channelField = $manifest.PSObject.Properties['Channel']
if ($Channel -eq 'Beta') {
    if (!$channelField -or $channelField.Value -cne 'Beta') { throw 'Expected a Beta manifest.' }
} elseif ($channelField) {
    throw 'Stable release manifests must omit Channel.'
}
$version = "$($manifest.Version.Major).$($manifest.Version.Minor).$($manifest.Version.Patch).$($manifest.Version.Build)"
if ($version -ne $settings.Version) { throw 'Manifest version differs from tag.' }
$expectedUrl = "$($settings.DownloadBase)/$archiveName"
$sourceUrl = "$($settings.DownloadBase)/$sourceName.zip"
if ($manifest.Repository -cne $settings.SourceRepositoryUrl) { throw 'Unexpected plugin source repository.' }
if ($manifest.Homepage -ne $settings.Homepage -or
    $manifest.ChangelogURL -ne "$($settings.DownloadBase)/$AssemblyName.$($settings.Version)-notes.md" -or
    $manifest.Descriptions.FeaturedImageURL -ne $settings.FeaturedImage -or
    $manifest.Identifier -ne '09572065-E196-4DBA-B954-48F84B351DD1' -or
    $manifest.License -ne 'MPL-2.0') { throw 'Unexpected release metadata.' }
if ($manifest.Name -eq 'My NINA Plugin' -or $manifest.Author -eq 'Plugin Author') { throw 'Set your plugin display name and author in Plugin.props before releasing.' }
if ($manifest.Installer.URL -ne $expectedUrl -or $manifest.Installer.Type -ne 'ARCHIVE' -or $manifest.Installer.ChecksumType -ne 'SHA256') { throw 'Unexpected installer metadata.' }
if ((Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -ne $manifest.Installer.Checksum) { throw 'Archive checksum differs from manifest.' }

& python -B "$PSScriptRoot/verify_graphics.py" $archivePath $CoreSourceRoot
if ($LASTEXITCODE) { throw "Plugin graphics dependency check failed." }
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $archivePath).Path)
try {
    $expectedFiles = @("$AssemblyName.dll", "$AssemblyName.pdb", 'UnphasedCore.dll', 'astronomy.dll', 'LICENSE.txt',
        'THIRD-PARTY-NOTICES.txt', 'SOURCE.txt') + $OrreryPackageFiles + $TerrainPackageFiles
    $pluginFiles = @($archive.Entries.FullName | Where-Object { !$_.StartsWith($AtlasPackagePrefix, [StringComparison]::Ordinal) -and
        !$_.StartsWith($MarsPackagePrefix, [StringComparison]::Ordinal) })
    if ($pluginFiles.Count -ne $expectedFiles.Count -or
        (Compare-Object -ReferenceObject $expectedFiles -DifferenceObject $pluginFiles -CaseSensitive)) {
        throw 'Unexpected files in the installer archive.'
    }
    if ($pluginFiles.Count -ne $archive.Entries.Count) {
        if (!$env:UNPHASED_CACHE_HELPER) { throw 'Cannot verify bundled caches without the cache validation helper.' }
        . $env:UNPHASED_CACHE_HELPER
        Test-AtlasPackageCache $archive
    }
    # Packaged Core assembly identity: the shipped UnphasedCore.dll must match the
    # payload of the verified authoritative local package at the pinned identity. Lock files do not
    # cover extracted-content substitution; this is the artifact-level guard (owner 2026-12-26).
    $coreRepoRoot = Split-Path $PSScriptRoot -Parent
    [xml]$corePin = Get-Content (Join-Path $coreRepoRoot 'UnphasedCore.pin') -Raw
    # Rebuild from the exact clean Core checkout. Do not trust a staged DLL
    # or load a native library supplied by the installer under inspection.
    $revision = git -C $CoreSourceRoot rev-parse --verify HEAD
    if ($LASTEXITCODE -or $revision -cne $corePin.Project.PropertyGroup.UnphasedCoreCommit) {
        throw 'Terrain source differs from the pinned Core commit.'
    }
    $changes = git -C $CoreSourceRoot status --porcelain --untracked-files=all
    if ($LASTEXITCODE -or $changes) { throw 'Verify terrain against a clean Core checkout.' }
    $native = Join-Path $coreRepoRoot 'artifacts/verify-terrain'
    & "$CoreSourceRoot/build/Build-VulkanTerrain.ps1" -Output $native -Rebuild
    foreach ($entry in $TerrainPackageFiles) {
        Assert-PackageInput $archive $entry $native
    }
    $coreVersion = $corePin.Project.PropertyGroup.UnphasedCoreVersion
    $coreNupkg = Join-Path $coreRepoRoot ".unphased-feed\Unphased.Core.$coreVersion.nupkg"
    if (-not (Test-Path $coreNupkg)) { throw "Verified local Core package not found: $coreNupkg" }
    $coreFeedZip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $coreNupkg).Path)
    try {
        $coreMs = New-Object IO.MemoryStream
        $coreStream = $coreFeedZip.GetEntry('lib/net8.0/UnphasedCore.dll').Open()
        $coreStream.CopyTo($coreMs); $coreStream.Dispose()
        $corePayloadHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($coreMs.ToArray()))
        $coreMs.Dispose()
    } finally { $coreFeedZip.Dispose() }
    $coreMs2 = New-Object IO.MemoryStream
    $coreStream2 = $archive.GetEntry('UnphasedCore.dll').Open()
    $coreStream2.CopyTo($coreMs2); $coreStream2.Dispose()
    $corePackagedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($coreMs2.ToArray()))
    $coreMs2.Dispose()
    if ($corePackagedHash -ne $corePayloadHash) {
        throw 'The packaged UnphasedCore.dll differs from the verified local package payload (extracted-cache or source substitution).'
    }
    if ($archive.Entries.FullName -clike "$MarsPackagePrefix*") {
        Get-VerifiedMarsCacheEntries $archive | Out-Null
    }
    $reader = [IO.StreamReader]::new($archive.GetEntry('SOURCE.txt').Open())
    try {
        if ($sourceUrl -cnotin @($reader.ReadToEnd() -split '\r?\n')) {
            throw 'The installer source notice does not link to the matching versioned source ZIP.'
        }
    } finally { $reader.Dispose() }

    $reader = [IO.StreamReader]::new($archive.GetEntry('LICENSE.txt').Open())
    try {
        $license = $reader.ReadToEnd().Replace("`r`n", "`n")
    } finally { $reader.Dispose() }
    $licenseHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($license)))
    # Mozilla's official plain-text MPL-2.0, with LF line endings and no trailing spaces.
    # https://www.mozilla.org/media/MPL/2.0/index.815ca599c9df.txt
    if ($licenseHash -ne '1F256ECAD192880510E84AD60474EAB7589218784B9A50BC7CEEE34C2B91F1D5') {
        throw 'The installer must contain the full MPL-2.0 licence text.'
    }

    $dll = [IO.Path]::ChangeExtension([IO.Path]::GetRandomFileName(), '.dll')
    $dll = Join-Path ([IO.Path]::GetTempPath()) $dll
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry("$AssemblyName.dll"), $dll)
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll)
        if ($info.FileVersion -ne $settings.Version -or $info.ProductVersion -ne "$($settings.Version)+$SourceCommit") {
            throw 'The packaged DLL version or source revision differs from the release build.'
        }
    } finally { [IO.File]::Delete($dll) }
} finally { $archive.Dispose() }
$expectedSource = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.zip')
try {
    Export-ReleaseSource -Root (Split-Path $PSScriptRoot) -Commit $SourceCommit -Prefix $sourceName -OutputPath $expectedSource
    if ((Get-FileHash -LiteralPath $sourcePath).Hash -ne (Get-FileHash -LiteralPath $expectedSource).Hash) {
        throw 'The source snapshot differs from the commit used for the installer.'
    }
} finally { [IO.File]::Delete($expectedSource) }
Write-Host 'Verified the installer, NINA manifest, plugin identity and matching source snapshot.'
