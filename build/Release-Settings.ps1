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
    # Keep the source, dependencies, and build inputs needed for the plugin. The working
    # changelog, catalogue history, benchmarks, and the standalone viewer are separate.
    $inputs = @('src', 'build', 'assets', 'global.json', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'docs/PLUGIN-VERIFICATION.md',
        'tools/orrery', 'tools/OrreryNative', 'tools/OrreryComparison/*.cs', 'tools/OrreryComparison/adapter.js',
        'tools/OrreryD2/Build-Bridge.ps1', 'tools/OrreryD2/D2.targets', 'tools/OrreryD2/bridge.c',
        'tools/OrreryD2/WebGpu.cs', 'tools/OrreryD2/globe.wgsl', 'tools/OrreryD2/ship.wgsl',
        'tools/saturn-views.json', 'tools/saturn-profile-v1.bin', 'tools/saturn-opal-2025.bin',
        'tools/callisto-products.json', 'tools/ganymede-products.json', 'tools/europa-products.json',
        'tools/titan-products.json', 'tools/2k_uranus.jpg', 'tools/2k_neptune.jpg',
        'tools/atlas-bodies.json', 'tools/planner-palettes.json', 'tools/viewer-display-settings.json')
    & git -C $Root archive --format=zip "--prefix=$Prefix/" "--output=$OutputPath" $Commit -- @inputs
    if ($LASTEXITCODE) { throw 'Could not archive the committed plugin source.' }
}
