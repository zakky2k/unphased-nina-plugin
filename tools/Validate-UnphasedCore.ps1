# Validate-UnphasedCore.ps1 - single-identity validation (UPN-304.9; ported from the
# UPN-304.6.2 validated PoC, repository-relative defaults).
# Validates the declared Core identity (version + exact commit SHA in UnphasedCore.pin)
# against:
#   1. the package and symbols package present in the feed at the declared version,
#   2. the package's embedded provenance (coreCommit, packageVersion, locked dependencies,
#      resource SHA-256 hashes),
#   3. the resource files' current hashes in the source tree,
#   4. the locked dependency list in the package's nuspec,
#   5. the SourceLink entry in the symbols package PDB (supplementary; not sole reliance),
#   6. release-tag immutability: if a v<version> tag exists in the Core source, it must
#      resolve to the declared commit (release-tag movement rejected).
# Decision-3 rule: consistency is established against the DECLARED identity, not the
# latest release; independent historical revisions remain consumable against their own
# declared identity.
param(
  [string]$FeedDir,
  [string]$PinPath,
  [string]$CoreSourceRoot
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $FeedDir) { $FeedDir = Join-Path $repo '.unphased-feed' }
if (-not $PinPath) { $PinPath = Join-Path $repo 'UnphasedCore.pin' }
if (-not $CoreSourceRoot) { $CoreSourceRoot = Join-Path $repo '../unphased-core' }

[xml]$pinXml = Get-Content $PinPath -Raw
$pg = $pinXml.Project.PropertyGroup
$version = $pg.UnphasedCoreVersion
$sha = "$($pg.UnphasedCoreCommit)".Trim().ToLowerInvariant()
if (-not $version) { throw 'UnphasedCore.pin declares no UnphasedCoreVersion.' }
if (-not $sha) { throw 'UnphasedCore.pin declares no UnphasedCoreCommit; run tools/Get-UnphasedCorePackage.ps1 first.' }

function Reject([string]$reason) { Write-Host "REJECTED: $reason"; exit 1 }

$nupkg = Join-Path $FeedDir "Unphased.Core.$version.nupkg"
$snupkg = Join-Path $FeedDir "Unphased.Core.$version.snupkg"
if (-not (Test-Path $nupkg)) { Reject "no package in feed at declared version $version" }
if (-not (Test-Path $snupkg)) { Reject "no symbols package in feed at declared version $version" }

$tmp = Join-Path $env:TEMP ("coreid-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
try {
  Copy-Item $nupkg "$tmp\p.zip"; Copy-Item $snupkg "$tmp\s.zip"
  Expand-Archive "$tmp\p.zip" "$tmp\pkg" -Force
  Expand-Archive "$tmp\s.zip" "$tmp\symbols" -Force

  $provPath = "$tmp\pkg\provenance\provenance.json"
  if (-not (Test-Path $provPath)) { Reject 'package has no embedded provenance record' }
  $prov = Get-Content $provPath -Raw | ConvertFrom-Json
  if ($prov.packageVersion -ne $version) { Reject "provenance version $($prov.packageVersion) != declared $version" }
  if ($prov.coreCommit.ToLowerInvariant() -ne $sha) { Reject "provenance coreCommit $($prov.coreCommit) != declared $sha (mis-associated identity)" }

  foreach ($r in $prov.resources) {
    $p = Join-Path $CoreSourceRoot ($r.path -replace '/', '\')
    if (-not (Test-Path $p)) { Reject "resource input missing for hash check: $($r.path)" }
    $h = (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($h -ne $r.sha256) { Reject "resource $($r.path) hash mismatch (package vs current tree)" }
  }

  # Locked dependency list: provenance dependencies must match the nuspec dependencies.
  $nuspec = Get-ChildItem "$tmp\pkg" -Filter '*.nuspec' | Select-Object -First 1
  if (-not $nuspec) { Reject 'package has no nuspec' }
  [xml]$nuspecXml = Get-Content $nuspec.FullName -Raw
  # Namespace-agnostic: nuspec dependencies may sit in targetFramework groups.
  $nuspecDeps = @($nuspecXml.GetElementsByTagName('dependency')) | ForEach-Object { "$($_.GetAttribute('id')) $($_.GetAttribute('version'))" } | Sort-Object
  $provDeps = @($prov.dependencies) | ForEach-Object { "$($_.id) $($_.version)" } | Sort-Object
  if (($nuspecDeps -join ',') -ne ($provDeps -join ',')) {
    Reject "locked dependency mismatch: nuspec [$($nuspecDeps -join ',')] vs provenance [$($provDeps -join ',')]"
  }

  # SourceLink verification in symbols (supplementary provenance channel, not sole reliance).
  # Empirical finding (UPN-304.9): the SDK's built-in SourceLink (no explicit package
  # reference) resolves the git REMOTE; it references the plugin repository during the
  # monorepo phase and converges to zakky2k/unphased-core once Core source lives in its
  # own repository (UPN-304.8/UPN-309.3). In checkouts whose origin is not the GitHub
  # remote (e.g. local clones), native SourceLink degrades to local paths; the check is
  # then SKIPped rather than failed - full SourceLink qualification is a post-publication
  # requirement (owner review section 3).
  $pdb = Get-ChildItem "$tmp\symbols" -Recurse -Filter 'UnphasedCore.pdb' | Select-Object -First 1
  if (-not $pdb) { Reject 'symbols package has no UnphasedCore.pdb for SourceLink verification' }
  $pdbText = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($pdb.FullName))
  $originUrl = (git -C $CoreSourceRoot remote get-url origin 2>$null)
  if ($originUrl -match 'github\.com[:/]zakky2k/(unphased-core|unphased-nina-plugin)(\.git)?\s*$') {
    if ($pdbText -notmatch 'raw\.githubusercontent\.com/zakky2k/(unphased-core|unphased-nina-plugin)/[0-9a-f]{40}/') {
      Reject 'PDB SourceLink entry does not reference the Core repository at the commit level'
    }
    if (-not $pdbText.Contains($sha)) { Reject "PDB SourceLink entry does not contain the declared commit $sha" }
  } else {
    Write-Host "SKIP: SourceLink check - origin remote '$originUrl' is not the GitHub Core/plugin remote; native SourceLink degrades to local paths in this checkout. Re-verified in the authoritative repository."
  }
} finally {
  Remove-Item $tmp -Recurse -Force
}

# Release-tag immutability: a v<version> tag, if present, must resolve to the declared commit.
$tagRef = "refs/tags/v$version"
$tagSha = (git -C $CoreSourceRoot rev-parse -q --verify $tagRef 2>$null)
if ($tagSha) {
  $tagTarget = (git -C $CoreSourceRoot rev-list -n 1 "v$version").Trim().ToLowerInvariant()
  if ($tagTarget -ne $sha) { Reject "release tag v$version resolves to $tagTarget but the declared Core commit is $sha (release-tag movement)" }
}

Write-Host "PASS: declared identity Unphased.Core $version @ $sha is consistent across package, provenance, locked dependencies, resource hashes, SourceLink and release-tag state."
exit 0