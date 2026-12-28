[CmdletBinding()]
param(
    [string]$CoreSourceRoot = "$PSScriptRoot/../../unphased-core",
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][string]$AssemblyName,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$InstallerUrl,
    [string]$AtlasCacheSetPath,
    [string]$SourceSnapshotUrl,
    [string]$MarsCacheZipPath,
    [string]$VulkanTerrainRoot,
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($AtlasCacheSetPath -or $MarsCacheZipPath) {
    if (!$env:UNPHASED_CACHE_HELPER) { throw 'Cache packages require an explicit cache validation helper.' }
    . $env:UNPHASED_CACHE_HELPER
}
. "$CoreSourceRoot/build/Orrery-Package.ps1"
$Stage = (Resolve-Path -LiteralPath $Stage).Path
if ($VulkanTerrainRoot) { $VulkanTerrainRoot = (Resolve-Path -LiteralPath $VulkanTerrainRoot).Path }
if ($AtlasCacheSetPath) { $AtlasCacheSetPath = (Resolve-Path -LiteralPath $AtlasCacheSetPath).Path }
if ($MarsCacheZipPath) { $MarsCacheZipPath = (Resolve-Path -LiteralPath $MarsCacheZipPath).Path }
$assembly = Join-Path $Stage $AssemblyName
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).FileVersion
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Invalid plugin file version: $version" }
$name = [IO.Path]::GetFileNameWithoutExtension($AssemblyName)
$archiveName = "$name.$version"
if ([string]::IsNullOrWhiteSpace($InstallerUrl)) {
    # A local validation artifact only. A real release must provide its immutable download URL.
    $InstallerUrl = "https://example.invalid/releases/$archiveName.zip"
}
$uri = [uri]$InstallerUrl
if (!$uri.IsAbsoluteUri -or $uri.Scheme -ne 'https') { throw 'InstallerUrl must be an absolute HTTPS URL.' }
if ($SourceSnapshotUrl -and (![uri]::IsWellFormedUriString($SourceSnapshotUrl, 'Absolute') -or
    ([uri]$SourceSnapshotUrl).Scheme -ne 'https')) { throw 'SourceSnapshotUrl must be an absolute HTTPS URL.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).Path
$workDirectory = Join-Path $OutputDirectory ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $workDirectory | Out-Null
$zip = Join-Path $workDirectory "$archiveName.zip"
$manifestPath = Join-Path $workDirectory "$archiveName.manifest.json"
Push-Location $workDirectory
try {
    # The staging ownership marker must not enter the distributable archive.
    $files = @(Get-ChildItem -LiteralPath $Stage -Recurse -File -Force | Where-Object Name -ne '.nina-template-stage' | Sort-Object FullName -CaseSensitive -Culture en-US)
    $renderer = @($files | ForEach-Object { [IO.Path]::GetRelativePath($Stage, $_.FullName).Replace('\', '/') } |
        Where-Object { $_ -match '^(orrery/|renderer/)|WebView2|^WinRT\.Runtime\.dll$|^Microsoft\.Windows\.SDK\.NET\.dll$' })
    if (Compare-Object -ReferenceObject $OrreryPackageFiles -DifferenceObject $renderer -CaseSensitive) {
        throw 'Missing or unexpected native Orrery files. Restage the plugin before packaging.'
    }
    if ($VulkanTerrainRoot) {
        # The isolated renderer uses project references. This check is additional
        # to the release verifier, which still requires the pinned Core package.
        $terrain = @('UnphasedTerrain.dll', 'wgpu_native-release.dll', 'Terrain-NOTICES.txt')
        $expected = @($AssemblyName, "$name.pdb", 'UnphasedCore.dll', 'astronomy.dll',
            'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') + $OrreryPackageFiles + $terrain
        $actual = @($files | ForEach-Object { [IO.Path]::GetRelativePath($Stage, $_.FullName).Replace('\', '/') })
        if ($actual.Count -ne $expected.Count -or (Compare-Object $expected $actual -CaseSensitive)) {
            throw 'Unexpected files in the Vulkan plugin stage.'
        }
    }
    $stream = [IO.File]::Create($zip)
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $fixedTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $orreryBytes = 0L
        foreach ($file in $files) {
            $entry = [IO.Path]::GetRelativePath($Stage, $file.FullName).Replace('\', '/')
            $start = $stream.Position
            $item = $archive.CreateEntry($entry)
            $item.LastWriteTime = $fixedTime
            $inputFile = $file.OpenRead()
            try {
                $destination = $item.Open()
                try { $inputFile.CopyTo($destination) } finally { $destination.Dispose() }
            } finally { $inputFile.Dispose() }
            if ($entry -cin $OrreryPackageFiles) { $orreryBytes += $stream.Position - $start }
        }
        if ($SourceSnapshotUrl) {
            $sourceEntry = $archive.CreateEntry('SOURCE.txt')
            $sourceEntry.LastWriteTime = $fixedTime
            $notice = [IO.StreamWriter]::new($sourceEntry.Open())
            try {
                $notice.WriteLine('The source code corresponding to this Unphased Nights release is available under the Mozilla Public License 2.0.')
                $notice.WriteLine($SourceSnapshotUrl)
            } finally { $notice.Dispose() }
        }
        # Account for the prepared cache separately from the compressed plugin.
        $baseBytes = $stream.Position - $orreryBytes
        Write-Host "Compressed plugin $baseBytes bytes, native Orrery $orreryBytes bytes."
        if ($baseBytes -gt (2112634 + 10500000)) {
            throw "Base plugin exceeds the Lunar Atlas package budget ($baseBytes > 12612634 bytes)."
        }
        if ($orreryBytes -gt 48MB) {
            throw "Native Orrery exceeds the 48 MiB package budget ($orreryBytes bytes)."
        }
        if ($AtlasCacheSetPath) { Add-AtlasPackageCache -Archive $archive -CacheSet $AtlasCacheSetPath }
        if ($MarsCacheZipPath) { Add-MarsPackageCache -Archive $archive -CacheZip $MarsCacheZipPath }
    } finally { $archive.Dispose() }
    if ($VulkanTerrainRoot -or $AtlasCacheSetPath -or $MarsCacheZipPath) {
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            if ($VulkanTerrainRoot) {
                $names = @($archive.Entries.FullName | Where-Object {
                    !($AtlasCacheSetPath -and $_.StartsWith('atlas-cache/', [StringComparison]::Ordinal)) -and
                    !($MarsCacheZipPath -and $_.StartsWith('mars-atlas/', [StringComparison]::Ordinal))
                })
                $inventory = if ($SourceSnapshotUrl) { $expected + 'SOURCE.txt' } else { $expected }
                if ($names.Count -ne $inventory.Count -or (Compare-Object $inventory $names -CaseSensitive)) {
                    throw 'Unexpected files in the Vulkan plugin archive.'
                }
                foreach ($entry in $expected) {
                    $inputRoot = if ($entry -cin $terrain) { $VulkanTerrainRoot } else { $Stage }
                    $original = Get-Item -LiteralPath (Join-Path $inputRoot $entry)
                    $item = $archive.GetEntry($entry)
                    if (!$item -or !$original.Length -or $item.Length -ne $original.Length) {
                        throw "Missing or mismatched plugin file: $entry"
                    }
                    $stream = $item.Open()
                    try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                    finally { $stream.Dispose() }
                    if ($hash -ne (Get-FileHash -LiteralPath $original.FullName -Algorithm SHA256).Hash) {
                        throw "Plugin archive hash differs from input: $entry"
                    }
                }
            }
            if ($AtlasCacheSetPath -or $MarsCacheZipPath) { Test-AtlasPackageCache $archive }
            if ($MarsCacheZipPath) { Get-VerifiedMarsCacheEntries $archive | Out-Null }
        } finally { $archive.Dispose() }
    }
    & "$PSScriptRoot/vendor/CreateManifest.ps1" -file $assembly -installerUrl $InstallerUrl -beta:($Channel -eq 'Beta') | Out-Null
    $manifest = Get-Content -LiteralPath 'manifest.json' -Raw | ConvertFrom-Json
    $manifest.Tags = @($manifest.Tags | Where-Object { ![string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() })
    $manifest.Installer.Type = 'ARCHIVE'
    $manifest.Installer.Checksum = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    $manifest.Installer.ChecksumType = 'SHA256'
    $json = $manifest | ConvertTo-Json -Depth 20
    if (!(Test-Json -Json $json -SchemaFile "$PSScriptRoot/vendor/manifest.schema.json" -ErrorAction Stop)) { throw 'Manifest schema validation failed.' }
    Set-Content -LiteralPath $manifestPath -Value $json -Encoding utf8
    $finalZip = Join-Path $OutputDirectory "$archiveName.zip"
    $finalManifest = Join-Path $OutputDirectory "$archiveName.manifest.json"
    [IO.File]::Move($zip, $finalZip, $true)
    [IO.File]::Move($manifestPath, $finalManifest, $true)
    Write-Host "Created $finalZip and $finalManifest"
} finally {
    Pop-Location
    foreach ($path in @($zip, $manifestPath, (Join-Path $workDirectory 'manifest.json'))) {
        [IO.File]::Delete($path)
    }
    [IO.Directory]::Delete($workDirectory)
}
