# Qualify-ReleaseDependencies.ps1 - bounded release dependency-integrity qualification.
# Owner-approved hardening (2026-12-26 section 1): standard NuGet lock file + locked-mode restore,
# isolated package cache, and consumed-assembly verification against the verified authoritative
# local Unphased.Core package. Routine ProjectReference development is UNAFFECTED: this script is
# opt-in release-qualification tooling; default builds never see a lock file.
#
# Lock-file placement: NuGet enforces use of any packages.lock.json next to a project (NU1005
# when RestorePackagesWithLockFile=false with an existing file), and a Development-mode restore
# rewrites the file whenever the resolved graph differs (no Unphased.Core PackageReference).
# Committing the file at the canonical project location therefore breaks Development builds
# (dirty tree; release clean-tree checks fail). The committed record lives at
# build/qualification/packages.lock.json instead; this flow stages it next to the project only
# for the locked restore and removes it afterwards, so no build mode is affected outside
# qualification.
#
# Layers (each addresses a distinct failure mode; the lock file alone does NOT detect
# modification of extracted cache contents):
#   1. packages.lock.json + RestoreLockedMode  -> third-party source/feed drift and version
#      substitution against the COMMITTED baseline, and local Core verification against the
#      TRUSTED per-build generated package (per-build verification: the committed record is
#      the third-party baseline only; the Unphased.Core contentHash is established per-build by
#      the verified generation, never from a committed historical value).
#   2. Isolated qualification cache            -> pre-existing persistent-cache contamination
#                                                 cannot leak into release qualification.
#   3. Verify-CoreConsumption.ps1              -> extracted-content substitution that survived
#                                                 layers 1-2 (the B2 compatible-substitution gap).
#
# Usage:
#   .\build\Qualify-ReleaseDependencies.ps1                 # locked-mode qualification (restore+build+verify)
#   .\build\Qualify-ReleaseDependencies.ps1 -SyncLockFile   # regenerate the committed THIRD-PARTY
#                                                           # baseline (Unphased.Core excluded; its
#                                                           # contentHash is per-build) after a
#                                                           # coordinated dependency move
#                                                           # (machine-generated; never hand-edited)
#   .\build\Qualify-ReleaseDependencies.ps1 -CachePath <dir>
[CmdletBinding()]
param(
    [string]$RepositoryRoot,
    [string]$CachePath,
    [switch]$SyncLockFile
)
$ErrorActionPreference = 'Stop'
$releasePin = (Get-Content "$PSScriptRoot/../global.json" -Raw | ConvertFrom-Json).releaseSdkVersion
$selectedSdk = dotnet --version
if ($LASTEXITCODE -or !$releasePin -or $selectedSdk -ne $releasePin) {
    throw "Expected release SDK $releasePin, selected $selectedSdk. Use an isolated SDK installation."
}
Write-Verbose "Release SDK $selectedSdk" -Verbose
if (-not $RepositoryRoot) { $RepositoryRoot = Split-Path $PSScriptRoot -Parent }
if (-not $CachePath) { $CachePath = Join-Path $RepositoryRoot 'artifacts\release-qualification-cache' }
$project = Join-Path $RepositoryRoot 'src\UnphasedNina\UnphasedNina.csproj'
$feedDir = Join-Path $RepositoryRoot '.unphased-feed'
$lockRecord = Join-Path $RepositoryRoot 'build\qualification\packages.lock.json'
$lockInPlace = Join-Path $RepositoryRoot 'src\UnphasedNina\packages.lock.json'

# 1. Feed package: VERIFIED generation (per-build verification). -Regenerate forces the
#    verified generation path (immutable-identity guards + pack + timestamp normalisation), so the
#    trusted package hash is established through verified generation from validated pinned source -
#    never by accepting a cached package's self-declared identity.
& (Join-Path $RepositoryRoot 'tools\Get-UnphasedCorePackage.ps1') -FeedDir $feedDir -Regenerate
if ($LASTEXITCODE) { throw 'Core feed package verification/generation failed.' }

# 1a. Read the pinned Core identity and compute the trusted package contentHash: base64 of the
#     SHA-512 over the raw generated .nupkg bytes - exactly NuGet's lock-file contentHash format.
#     This PER-BUILD hash (not a committed historical value) is the trusted reference the locked
#     restore and the consumed-assembly verification validate the locally generated Core against.
[xml]$pinXml = Get-Content (Join-Path $RepositoryRoot 'UnphasedCore.pin') -Raw
$pinProps = $pinXml.Project.PropertyGroup
$coreVersion = $pinProps.UnphasedCoreVersion
$coreAeVersion = $pinProps.UnphasedCoreAstronomyEngineVersion
if (-not $coreVersion) { throw 'UnphasedCore.pin declares no UnphasedCoreVersion.' }
$nupkgPath = Join-Path $feedDir "Unphased.Core.$coreVersion.nupkg"
if (-not (Test-Path -LiteralPath $nupkgPath)) { throw "Generated Core package not found in feed: $nupkgPath" }
$sha512 = [System.Security.Cryptography.SHA512]::Create()
$coreContentHash = [System.Convert]::ToBase64String($sha512.ComputeHash([System.IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $nupkgPath).Path)))

# 2. Seed the isolated qualification cache from the existing verified local cache
#    (third-party packages only; Unphased.Core always resolves from the repository-local
#    feed). This is the preferred acquisition order: existing verified dependency caches
#    first, configured sources (including nuget.org) as fallback.
$globalCache = Join-Path $env:USERPROFILE '.nuget\packages'
if ((Test-Path $globalCache) -and -not (Test-Path (Join-Path $CachePath 'cosinekitty.astronomyengine'))) {
    New-Item -ItemType Directory -Force -Path $CachePath | Out-Null
    $names = @('cosinekitty.astronomyengine')
    $names += Get-ChildItem $globalCache -Directory | Where-Object { $_.Name -like 'nina.*' } | ForEach-Object { $_.Name }
    foreach ($name in $names) {
        $src = Join-Path $globalCache $name
        if (Test-Path $src) {
            & robocopy $src (Join-Path $CachePath $name) /E /NFL /NDL /NJH /NJS | Out-Null
        }
    }
    Write-Host "Seeded isolated qualification cache from the verified local cache: $CachePath"
}

# 2a. Reconcile the isolated cache's Unphased.Core with the freshly generated feed package.
#     The verified generation repacks Core on every qualification run, so a Unphased.Core entry
#     left in the isolated cache by an earlier run is STALE: its contentHash no longer matches the
#     trusted per-build package, and NuGet's global-packages-folder check would otherwise resolve
#     the cached copy instead of the local feed (NU1403). Removing it forces Unphased.Core to
#     resolve from the repository-local feed (local-feed-only distribution), so the
#     locked restore validates the trusted generated package. Third-party entries are untouched.
$cachedCore = Join-Path $CachePath 'unphased.core'
if (Test-Path $cachedCore) {
    Remove-Item $cachedCore -Recurse -Force
    Write-Host 'Removed stale Unphased.Core from the isolated qualification cache; it resolves from the local feed.'
}

# 3. Restore into the ISOLATED cache. Locked mode by default against the committed record;
#    -SyncLockFile regenerates the record for the current resolved graph (coordinated moves).
$prevNugetPackages = $env:NUGET_PACKAGES
$env:NUGET_PACKAGES = $CachePath
try {
    if ($SyncLockFile) {
        if (Test-Path $lockInPlace) { throw "An in-place packages.lock.json already exists at $lockInPlace; resolve it before synchronizing." }
        & dotnet restore $project -p:UnphasedCoreMode=Release -p:RestorePackagesWithLockFile=true -p:RestoreLockedMode=false
        if ($LASTEXITCODE) { throw 'Lock-file synchronization restore failed.' }
        if (-not (Test-Path $lockInPlace)) { throw 'Restore did not produce packages.lock.json.' }
        if (-not (Select-String -Path $lockInPlace -Pattern '"Unphased.Core"' -Quiet)) {
            Remove-Item $lockInPlace -Force
            throw 'Synchronized lock file does not contain the Unphased.Core entry; the Release-mode graph was not resolved. Refusing to record it.'
        }
        # per-build verification: the committed record is the THIRD-PARTY dependency baseline
        # only. Strip the Unphased.Core entry - the local Core contentHash is established per-build
        # by the verified generation (never committed), so a coordinated Core identity move does not
        # change this record. Review and commit the third-party baseline diff.
        $syncRecord = Get-Content $lockInPlace -Raw | ConvertFrom-Json
        $syncTfm = $syncRecord.dependencies.PSObject.Properties.Name | Select-Object -First 1
        if (-not $syncTfm) { Remove-Item $lockInPlace -Force; throw 'Synchronized lock file declares no dependency target framework.' }
        $syncRecord.dependencies.$syncTfm.PSObject.Properties.Remove('Unphased.Core')
        New-Item -ItemType Directory -Force -Path (Split-Path $lockRecord) | Out-Null
        $syncRecord | ConvertTo-Json -Depth 100 | Set-Content $lockRecord -Encoding utf8
        Remove-Item $lockInPlace -Force
        Write-Host "Third-party baseline synchronized: build/qualification/packages.lock.json (Unphased.Core excluded; its contentHash is per-build) - review and commit."
        return
    }

    if (-not (Test-Path $lockRecord)) {
        throw "No committed third-party baseline at build/qualification/packages.lock.json. Run -SyncLockFile first and commit the record."
    }
    if (Test-Path $lockInPlace) { throw "An in-place packages.lock.json already exists at $lockInPlace; the qualification flow stages the record itself." }
    # per-build verification: assemble a controlled PER-BUILD lock record = committed third-party
    # baseline + an Unphased.Core entry whose contentHash is the freshly generated trusted package
    # hash (computed above through the verified generation). Third-party entries are NOT regenerated
    # here - the committed baseline is enforced as-is, so any unexpected third-party drift fails the
    # locked restore. The local Core contentHash is never taken from a committed historical value,
    # and locked mode is never disabled, NU1403 never bypassed, and no arbitrary hash auto-approved.
    $baseline = Get-Content $lockRecord -Raw | ConvertFrom-Json
    $tfm = $baseline.dependencies.PSObject.Properties.Name | Select-Object -First 1
    if (-not $tfm) { throw 'Committed third-party baseline declares no dependency target framework.' }
    $coreEntry = [pscustomobject]@{
        type         = 'Direct'
        requested    = "[$coreVersion, )"
        resolved     = $coreVersion
        contentHash  = $coreContentHash
        dependencies = [pscustomobject]@{ 'CosineKitty.AstronomyEngine' = $coreAeVersion }
    }
    $baseline.dependencies.$tfm | Add-Member -NotePropertyName 'Unphased.Core' -NotePropertyValue $coreEntry -Force
    $baseline | ConvertTo-Json -Depth 100 | Set-Content $lockInPlace -Encoding utf8
    try {
        # Fresh-build guarantee for the consumed-assembly check: remove any prior UnphasedNina build
        # output so the Release build re-copies the trusted per-build Core package's assembly. The
        # generator's normalised archive timestamps can make an incremental MSBuild copy treat a
        # stale UnphasedCore.dll (left over from an earlier package generation) as up-to-date and
        # skip re-copying it, which would let the verification observe a leftover assembly. bin/obj
        # are gitignored, so this never dirties the tree.
        $projectDir = Split-Path $project -Parent
        foreach ($staleDir in @((Join-Path $projectDir 'bin'), (Join-Path $projectDir 'obj'))) {
            if (Test-Path $staleDir) { Remove-Item $staleDir -Recurse -Force }
        }
        $restoreArgs = @('restore', $project, '-p:UnphasedCoreMode=Release', '-p:RestorePackagesWithLockFile=true', '-p:RestoreLockedMode=true')
        & dotnet @restoreArgs
        if ($LASTEXITCODE) {
            throw 'Dependency restore failed in LOCKED mode: the resolved dependency graph does not match the committed third-party baseline or the trusted per-build generated Core package. Unexpected third-party drift or Core substitution - reject the build.'
        }

        # 4. Build in Release consumption mode (PackageReference path).
        & dotnet build $project -c Release --no-restore -p:UnphasedCoreMode=Release
        if ($LASTEXITCODE) { throw 'Release-mode build failed.' }

        # 5. Consumed-assembly verification (the layer lock files cannot provide).
        $binDir = Join-Path $RepositoryRoot 'src\UnphasedNina\bin\Release\net8.0-windows'
        & (Join-Path $PSScriptRoot 'Verify-CoreConsumption.ps1') -RepositoryRoot $RepositoryRoot -AssemblyPath (Join-Path $binDir 'UnphasedCore.dll')
        if ($LASTEXITCODE) { throw 'Consumed Unphased.Core assembly does not match the verified local package payload - release qualification REJECTED before any packaging.' }

        Write-Host 'Release dependency qualification PASSED (locked restore + isolated cache + consumed-assembly verification).'
    } finally {
        # Never leave a lock file next to the project: Development-mode restores would rewrite
        # it and dirty the tree (NU1005 prevents opting out while it exists).
        if (Test-Path $lockInPlace) { Remove-Item $lockInPlace -Force }
    }
} finally {
    if ($null -eq $prevNugetPackages) { Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue }
    else { $env:NUGET_PACKAGES = $prevNugetPackages }
}