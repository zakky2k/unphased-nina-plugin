# Dot-source this helper to validate inputs without building or contacting GitHub.
$UnphasedPublicReleaseRepository = 'zakky2k/unphased-nights-plugin-release'

function Get-ReleaseSettings {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Tag, [string]$Repository = $UnphasedPublicReleaseRepository,
        [string]$DownloadBase,
        [ValidateSet('Release','Beta')][string]$Channel = 'Release')
    if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
        throw 'Release tag must be vMAJOR.MINOR.PATCH.BUILD, for example v1.2.3.4.'
    }
    $version = $Tag.Substring(1)
    foreach ($part in $version.Split('.')) {
        $number = 0
        if (![int]::TryParse($part, [ref]$number) -or $number -gt 65534) { throw 'Each assembly version component must be between 0 and 65534.' }
    }
    if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'Repository must be owner/repository.' }
    $homepage = "https://github.com/$Repository"
    if (!$DownloadBase) {
        $DownloadBase = "$homepage/releases/download/$Tag"
    }
    $releasePattern = '^' + [regex]::Escape("$homepage/releases/download/") + '[A-Za-z0-9][A-Za-z0-9._-]*$'
    if ($DownloadBase -cnotmatch $releasePattern) { throw 'DownloadBase must point to a GitHub release in Repository.' }
    [pscustomobject]@{
        Tag = $Tag
        Version = $version
        Repository = $Repository
        Channel = $Channel
        Homepage = $homepage
        DownloadBase = $DownloadBase
        FeaturedImage = "https://raw.githubusercontent.com/$Repository/main/assets/unphased-256.png"
    }
}

function Export-ReleaseSource([string]$Root, [string]$Commit, [string]$Prefix, [string]$OutputPath) {
    # Keep the source, dependencies, build inputs and public test inputs needed to build,
    # test and package the plugin and its native Orrery renderer. The working changelog,
    # catalogue history, benchmarks and the standalone viewer are separate. The authoritative
    # renderer, scene and bridge sources live under src/UnphasedCore/Orrery (covered by 'src');
    # tools/Orrery* holds only the private verification harness and is deliberately excluded.
    # NuGet.config is the repository's own source definition (<clear/> + nuget.org + the
    # repository-relative local feed), so an independent builder restores deterministically
    # and never falls back to machine-global feed state. The UnphasedCore.pin identity file
    # and tools/Get-UnphasedCorePackage.ps1 generator are intentionally NOT exported: the
    # source archive carries no Git history, and release-mode Core generation is guarded by
    # the immutable-identity check that requires a resolvable pinned commit - that capability
    # belongs to the curated public Git repository, not the source snapshot.
    # UnphasedNina.slnx is the solution: a build input (the README builds and tests it) and
    # the checkout marker the public tests use to find the source tree - they walk up from
    # the test binary for this file plus src/UnphasedCore/NightCalculator.cs. README.md is
    # the project's public front page; TheReadmeUsesTheSameFeatureNamesAndDrawings reads it
    # to confirm the documented feature names and pillar drawings match the code. Both
    # reference only public projects, so exporting them keeps the source snapshot
    # self-contained for the public test suite instead of leaning on the private checkout.
    $inputs = @('src', 'build', 'tests', 'assets', 'global.json', 'NuGet.config', 'UnphasedNina.slnx', 'README.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'docs/PLUGIN-VERIFICATION.md',
        'tools/orrery',
        'tools/saturn-views.json', 'tools/saturn-profile-v1.bin', 'tools/saturn-opal-2025.bin',
        'tools/callisto-products.json', 'tools/ganymede-products.json', 'tools/europa-products.json',
        'tools/titan-products.json', 'tools/2k_uranus.jpg', 'tools/2k_neptune.jpg',
        'tools/atlas-bodies.json', 'tools/planner-palettes.json', 'tools/viewer-display-settings.json')
    & git -C $Root archive --format=zip "--prefix=$Prefix/" "--output=$OutputPath" $Commit -- @inputs
    if ($LASTEXITCODE) { throw 'Could not archive the committed plugin source.' }
}
