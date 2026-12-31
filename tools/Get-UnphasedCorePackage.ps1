# Get-UnphasedCorePackage.ps1 - coordinated Unphased Core dependency operation.
# Single product-side operation that selects/updates the Core dependency identity
# (UnphasedCore.pin) and automatically generates or validates the supporting records:
#   - provenance.json (Core commit, package version, resource SHA-256 hashes,
#     locked dependency list) embedded in the package,
#   - the package itself in the repository-relative local feed (
#     local-feed-only distribution; external publication is not authorised).
# Package-version reuse prevention: a cached package whose provenance commit differs
# from the current Core source HEAD is REJECTED, never silently reused; bump the pin
# version to generate a new identity.
# Usage:
#   .\tools\Get-UnphasedCorePackage.ps1                     # ensure pinned identity is coherent
#   .\tools\Get-UnphasedCorePackage.ps1 -Version 1.1.0-local.1   # coordinated version update + generation
#   .\tools\Get-UnphasedCorePackage.ps1 -CoreSourceRoot <path>   # pack from a pinned Core checkout
#   .\tools\Get-UnphasedCorePackage.ps1 -Regenerate         # force the verified generation path (guards +
#                                                           # pack + normalise), skipping provenance-based
#                                                           # reuse; release qualification uses this so the
#                                                           # trusted package hash is established through
#                                                           # verified generation, not a cached package's
#                                                           # self-declared identity (per-build verification)
param(
  [string]$Version,
  [string]$CoreSourceRoot,
  [string]$FeedDir,
  [switch]$Regenerate
)
$ErrorActionPreference = 'Stop'
$releasePin = (Get-Content "$PSScriptRoot/../global.json" -Raw | ConvertFrom-Json).releaseSdkVersion
$selectedSdk = dotnet --version
if ($LASTEXITCODE -or !$releasePin -or $selectedSdk -ne $releasePin) {
    throw "Expected release SDK $releasePin, selected $selectedSdk. Use an isolated SDK installation."
}
Write-Verbose "Release SDK $selectedSdk" -Verbose
$repo = Split-Path $PSScriptRoot -Parent
if (-not $CoreSourceRoot) { $CoreSourceRoot = Join-Path $repo '../unphased-core' }
if (-not $FeedDir) { $FeedDir = Join-Path $repo '.unphased-feed' }
$pinPath = Join-Path $repo 'UnphasedCore.pin'
if (-not (Test-Path $pinPath)) { throw "Core identity pin not found: $pinPath" }

function Read-Pin {
  [xml]$xml = Get-Content $pinPath -Raw
  $pg = $xml.Project.PropertyGroup
  [pscustomobject]@{
    Version    = $pg.UnphasedCoreVersion
    Commit     = $pg.UnphasedCoreCommit
    Astronomy  = $pg.UnphasedCoreAstronomyEngineVersion
  }
}

# Normalise the zip-entry timestamps of a generated package so the package BYTES are reproducible.
# dotnet pack stamps the NuGet-generated entries (nuspec, [Content_Types].xml, .rels, .psmdcp) with
# the pack clock and embedded content files inherit their file mtime, so even a content-identical
# regeneration produces different bytes - and NuGet's lock-file contentHash is computed over the raw
# package bytes. Rewriting every entry with a fixed timestamp (preserving entry order and using
# deterministic optimal compression) makes the package byte-identical across regenerations of the
# same source, which is what stabilises the committed lock-file record for a fresh-clone locked
# restore. This only touches archive metadata; the extracted payload is untouched.
function Set-ReproduciblePackageTimestamps {
  param([string]$Path)
  if (-not (Test-Path $Path)) { return }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $fixed = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
  $read = [System.IO.Compression.ZipFile]::OpenRead($Path)
  $order = @(); $payload = @{}
  try {
    foreach ($entry in $read.Entries) {
      $ms = New-Object System.IO.MemoryStream
      $stream = $entry.Open(); $stream.CopyTo($ms); $stream.Dispose()
      $payload[$entry.FullName] = $ms.ToArray(); $order += $entry.FullName; $ms.Dispose()
    }
  } finally { $read.Dispose() }
  $tmp = "$Path.norm"
  $write = [System.IO.Compression.ZipFile]::Open($tmp, [System.IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($name in $order) {
      $entry = $write.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
      $entry.LastWriteTime = $fixed
      $bytes = $payload[$name]
      $stream = $entry.Open(); $stream.Write($bytes, 0, $bytes.Length); $stream.Dispose()
    }
  } finally { $write.Dispose() }
  Move-Item $tmp $Path -Force
}

$pin = Read-Pin
if (-not $pin.Version) { throw 'UnphasedCore.pin declares no UnphasedCoreVersion.' }
# Only an explicit change of version can select a different revision.
$identityMoved = [bool]($Version -and $Version -ne $pin.Version)
$version = if ($identityMoved) { $Version } else { $pin.Version }
if ($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?$') { throw 'Invalid package version.' }

# Current authoritative Core source identity.
$sha = (git -C $CoreSourceRoot rev-parse HEAD).Trim().ToLowerInvariant()

# Supporting-dependency lock check: the Core project's explicit dependencies must match
# the pinned alignment version (AstronomyEngine) - fail fast on drift.
$coreCsproj = Join-Path $CoreSourceRoot 'src/UnphasedCore/UnphasedCore.csproj'
if (-not (Test-Path $coreCsproj)) { throw "Core project not found: $coreCsproj" }
$aeMatch = Select-String -Path $coreCsproj -Pattern 'Include="CosineKitty\.AstronomyEngine"\s+Version="([^"]+)"'
if (-not $aeMatch) { throw 'CosineKitty.AstronomyEngine reference not found in UnphasedCore.csproj.' }
$aeVersion = $aeMatch.Matches[0].Groups[1].Value
if ($pin.Astronomy -and $aeVersion -ne $pin.Astronomy) {
  throw "AstronomyEngine version drift: Core project uses $aeVersion but pin aligns to $($pin.Astronomy). Update both through the coordinated operation."
}

New-Item -ItemType Directory -Force -Path $FeedDir | Out-Null
$nupkg = Join-Path $FeedDir "Unphased.Core.$version.nupkg"

# Resource inputs embedded by the Core package (must match the csproj EmbeddedResource list).
$resources = @(
  'tools/saturn-views.json', 'tools/saturn-profile-v1.bin', 'tools/saturn-opal-2025.bin',
  'tools/titan-products.json', 'tools/callisto-products.json', 'tools/ganymede-products.json',
  'tools/europa-products.json', 'tools/atlas-bodies.json', 'tools/planner-palettes.json',
  'tools/viewer-display-settings.json')
$resources += @(Get-ChildItem -LiteralPath "$CoreSourceRoot/src/UnphasedCore/Terrain" -Filter '*.wgsl' -File |
    Sort-Object Name | ForEach-Object { "src/UnphasedCore/Terrain/$($_.Name)" })
# Post-split: embedded resource inputs live in the Core checkout
# (ownership matrix §2.1), not in the consuming plugin repository.
$resourceRecords = foreach ($r in $resources) {
  $p = Join-Path $CoreSourceRoot $r
  if (-not (Test-Path $p)) { throw "Missing resource input: $r" }
  [pscustomobject]@{ path = $r; sha256 = (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() }
}

# Enforce the pin on both generated and cached packages, including build calls.
if ($LASTEXITCODE -ne 0 -or $sha -notmatch '^[a-f0-9]{40}$') { throw 'Cannot resolve Core HEAD.' }
if (!$identityMoved -and $sha -ne $pin.Commit) { throw 'Core HEAD differs from the exact pinned commit.' }
$dirty = git -C $CoreSourceRoot status --porcelain --untracked-files=all
if ($LASTEXITCODE -ne 0 -or $dirty) { throw 'Core source has uncommitted changes or cannot be inspected.' }

# Generate: write provenance, then pack (exclusive lock guards parallel restores).
# Provenance records the DECLARED Core source identity so the generated package is reproducible
# across checkouts: the immutable-identity guard above guarantees the working tree matches the
# pinned commit, so the pinned commit is the stable source identity; only a coordinated -Version
# move re-anchors it to the checkout HEAD. Validate-UnphasedCore.ps1 requires provenance
# coreCommit to equal the pin's UnphasedCoreCommit. No generation timestamp is embedded: a clock
# would make every regeneration produce a different package hash, breaking the locked restore
# against the committed lock-file record (package reproducibility follow-up).
$identityCommit = if ($identityMoved) { $sha } else { $pin.Commit }
if (-not $identityCommit) { throw 'Cannot record Core source identity in provenance: no pinned commit declared; establish the identity through the coordinated operation.' }
$prov = [pscustomobject]@{
  coreCommit     = $identityCommit
  packageVersion = $version
  dependencies   = @([pscustomobject]@{ id = 'CosineKitty.AstronomyEngine'; version = $aeVersion })
  resources      = @($resourceRecords)
}
$provJson = $prov | ConvertTo-Json -Depth 6
$provOut = Join-Path $CoreSourceRoot 'src/UnphasedCore/provenance.json'

$lockPath = Join-Path $FeedDir '.generation.lock'
$lock = $null
for ($i = 0; $i -lt 60; $i++) {
  try {
    $lock = [System.IO.File]::Open($lockPath, [System.IO.FileMode]::OpenOrCreate,
      [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
    break
  } catch { Start-Sleep -Milliseconds 500 }
}
if (-not $lock) { throw "Could not acquire feed generation lock: $lockPath" }
try {
  # Validate even when another restore won the generation lock.
  if (Test-Path $nupkg) {
    if ($identityMoved) { throw 'Select a fresh version for a new identity.' }
    if (!$Regenerate) {
      & pwsh -NoProfile -File "$PSScriptRoot/Validate-UnphasedCore.ps1" -CoreSourceRoot $CoreSourceRoot -FeedDir $FeedDir
      if ($LASTEXITCODE) { throw 'Invalid cached Core package.' }
      exit 0
    }
  }
  Set-Content $provOut $provJson -Encoding utf8
  dotnet pack $coreCsproj -c Release -p:UnphasedRelease=true "-p:UnphasedCorePackageVersion=$version" -o $FeedDir
  if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed for Unphased.Core $version" }
  # Make the generated packages byte-reproducible (fixed zip-entry timestamps) so the lock-file
  # contentHash is stable across regenerations of the same source (package reproducibility).
  Set-ReproduciblePackageTimestamps $nupkg
  Set-ReproduciblePackageTimestamps (Join-Path $FeedDir "Unphased.Core.$version.snupkg")
  # Record the generated identity back into the pin (single declaration point) - only when
  # the coordinated -Version operation intentionally moved the identity to this checkout.
  # Plain-mode and build-invoked generation is governed by the pinned identity; moving the
  # pin to HEAD here would silently re-anchor the declared identity and break reproducibility.
  if ($identityMoved) {
    $raw = Get-Content $pinPath -Raw
    $raw = $raw -replace '<UnphasedCoreVersion>[^<]*</UnphasedCoreVersion>', "<UnphasedCoreVersion>$version</UnphasedCoreVersion>"
    $raw = $raw -replace '<UnphasedCoreCommit>[^<]*</UnphasedCoreCommit>', "<UnphasedCoreCommit>$sha</UnphasedCoreCommit>"
    Set-Content $pinPath $raw -Encoding utf8 -NoNewline
  }
  Write-Host "PACKED Unphased.Core $version from commit $sha into $FeedDir"
} finally {
  $lock.Dispose()
}
exit 0