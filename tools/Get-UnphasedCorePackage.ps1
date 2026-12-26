# Get-UnphasedCorePackage.ps1 - coordinated Unphased Core dependency operation (UPN-304.9).
# Single product-side operation that selects/updates the Core dependency identity
# (UnphasedCore.pin) and automatically generates or validates the supporting records:
#   - provenance.json (Core commit, package version, resource SHA-256 hashes,
#     locked dependency list) embedded in the package,
#   - the package itself in the repository-relative local feed (decision-4:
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
#                                                           # self-declared identity (UPN-310 modified Option B)
param(
  [string]$Version,
  [string]$CoreSourceRoot,
  [string]$FeedDir,
  [switch]$Regenerate
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $CoreSourceRoot) { $CoreSourceRoot = $repo }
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
# Explicit coordinated update (-Version): the operator intentionally moves the identity to
# the current checkout. Plain "ensure coherent" mode is governed by the pinned identity.
$coordinatedUpdate = [bool]$Version
# A coordinated identity move is an explicit -Version that CHANGES the declared version. The
# build-invoked "ensure coherent" call (build/UnphasedCore.props passes the already-pinned
# version) and plain mode are governed by the pinned identity and must not move it; only a real
# version change re-anchors the identity (and the provenance source commit) to the checkout.
$identityMoved = [bool]($Version -and $Version -ne $pin.Version)
if ($Version -and $Version -ne $pin.Version) {
  # Coordinated selection/update: rewrite the pin version (single declaration point).
  $raw = Get-Content $pinPath -Raw
  $raw = $raw -replace '<UnphasedCoreVersion>[^<]*</UnphasedCoreVersion>', "<UnphasedCoreVersion>$Version</UnphasedCoreVersion>"
  Set-Content $pinPath $raw -Encoding utf8 -NoNewline
  $pin = Read-Pin
  Write-Host "Pin updated: UnphasedCoreVersion=$($pin.Version)"
}
$version = $pin.Version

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
$resourceRecords = foreach ($r in $resources) {
  $p = Join-Path $repo $r
  if (-not (Test-Path $p)) { throw "Missing resource input: $r" }
  [pscustomobject]@{ path = $r; sha256 = (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() }
}

if ((Test-Path $nupkg) -and -not $Regenerate) {
  # Package-version reuse prevention: a cached package is reused only when the Core
  # source CONTENT it was generated from is still identical. HEAD moving without
  # touching Core source (pin updates, tooling fixes) does not invalidate it; any
  # Core source or resource change does - bump UnphasedCoreVersion instead.
  $tmp = Join-Path $env:TEMP ("corecheck-" + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Force -Path $tmp | Out-Null
  try {
    Copy-Item $nupkg "$tmp\p.zip"
    Expand-Archive "$tmp\p.zip" "$tmp\pkg" -Force
    $provPath = "$tmp\pkg\provenance\provenance.json"
    if (-not (Test-Path $provPath)) { throw "Feed package $nupkg has no embedded provenance; remove it and regenerate." }
    $prov = Get-Content $provPath -Raw | ConvertFrom-Json
    $provCommit = $prov.coreCommit.ToLowerInvariant()
    $corePathSpecs = @('src/UnphasedCore') + $resources
    $changed = git -C $CoreSourceRoot diff --name-only $provCommit HEAD -- $corePathSpecs 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $changed) {
      # Unresolvable provenance commit: treat as incompatible rather than trusting it.
      if ($LASTEXITCODE -ne 0) {
        throw "PACKAGE VERSION REUSE REJECTED: provenance commit $($provCommit) is not resolvable in the Core source; regenerate."
      }
      Write-Host "OK: Unphased.Core $version (generated from $provCommit) is still coherent - Core source content unchanged since generation."
      exit 0
    }
    throw "PACKAGE VERSION REUSE REJECTED: Unphased.Core $version in the feed was generated from commit $provCommit, but Core source changed since (since-committed: $($changed -join ', ')). Bump UnphasedCoreVersion for a new identity; do not reuse cached artifacts for different source."
  } finally { Remove-Item $tmp -Recurse -Force }
}

# Immutable identity guard (UPN-304.9 owner review section 2): in plain mode the declared
# pinned Core identity governs generation - the current checkout must not silently diverge
# from it. HEAD may move without touching Core source (content-identical generation stays
# valid); Core source/resource divergence or uncommitted Core edits are rejected, because
# the generated package's provenance would not match its content. Check out the pinned
# commit, or run the coordinated -Version update to move the identity intentionally.
# Development-mode (in-tree ProjectReference) consumption is unaffected by this guard.
if (-not $coordinatedUpdate -and $pin.Commit) {
  $guardSpecs = @('src/UnphasedCore') + $resources
  $diverged = git -C $CoreSourceRoot diff --name-only $pin.Commit HEAD -- $guardSpecs 2>$null
  if ($LASTEXITCODE -ne 0) {
    throw "Pinned Core commit $($pin.Commit) is not resolvable in the Core source; regenerate or re-pin through the coordinated operation."
  }
  if ($diverged) {
    throw "RELEASE GENERATION REJECTED (immutable Core identity): the pinned Core commit $($pin.Commit) and current HEAD diverge in Core source or resources ($($diverged -join ', ')). The declared immutable dependency identity governs release preparation, not the current development checkout HEAD. Check out the pinned commit, or run the coordinated operation with -Version to move the identity intentionally."
  }
  $dirty = git -C $CoreSourceRoot status --porcelain -- $guardSpecs
  if ($dirty) {
    throw "RELEASE GENERATION REJECTED: Core source has uncommitted changes; the generated package's provenance commit would not match its content. Commit the Core changes (and bump UnphasedCoreVersion if the identity moves) or clean the working tree first."
  }
}

# Generate: write provenance, then pack (exclusive lock guards parallel restores).
# Provenance records the DECLARED Core source identity so the generated package is reproducible
# across checkouts: the immutable-identity guard above guarantees the working tree matches the
# pinned commit, so the pinned commit is the stable source identity; only a coordinated -Version
# move re-anchors it to the checkout HEAD. Validate-UnphasedCore.ps1 requires provenance
# coreCommit to equal the pin's UnphasedCoreCommit. No generation timestamp is embedded: a clock
# would make every regeneration produce a different package hash, breaking the locked restore
# against the committed lock-file record (UPN-310 reproducibility follow-up).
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
  # Re-check after acquiring the lock (a parallel consumer may have generated meanwhile).
  # -Regenerate forces the verified generation path, so it always repacks rather than
  # reusing a package a parallel operation produced (UPN-310 modified Option B).
  if ((Test-Path $nupkg) -and -not $Regenerate) {
    Write-Host "OK: Unphased.Core $version generated by a parallel operation; skipping."
    exit 0
  }
  Set-Content $provOut $provJson -Encoding utf8
  dotnet pack $coreCsproj -c Release "-p:UnphasedCorePackageVersion=$version" -o $FeedDir
  if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed for Unphased.Core $version" }
  # Make the generated packages byte-reproducible (fixed zip-entry timestamps) so the lock-file
  # contentHash is stable across regenerations of the same source (UPN-310 reproducibility).
  Set-ReproduciblePackageTimestamps $nupkg
  Set-ReproduciblePackageTimestamps (Join-Path $FeedDir "Unphased.Core.$version.snupkg")
  # Record the generated identity back into the pin (single declaration point) - only when
  # the coordinated -Version operation intentionally moved the identity to this checkout.
  # Plain-mode and build-invoked generation is governed by the pinned identity; moving the
  # pin to HEAD here would silently re-anchor the declared identity and break reproducibility.
  if ($identityMoved) {
    $raw = Get-Content $pinPath -Raw
    $raw = $raw -replace '<UnphasedCoreCommit>[^<]*</UnphasedCoreCommit>', "<UnphasedCoreCommit>$sha</UnphasedCoreCommit>"
    Set-Content $pinPath $raw -Encoding utf8 -NoNewline
  }
  Write-Host "PACKED Unphased.Core $version from commit $sha into $FeedDir"
} finally {
  $lock.Dispose()
}
exit 0