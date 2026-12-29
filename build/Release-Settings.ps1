# Dot-source this helper to validate inputs without building or contacting GitHub.
$UnphasedPublicReleaseRepository = 'zakky2k/unphased-nina-plugin'

function Get-ReleaseAssetNames([string]$Version) {
    $base = "UnphasedNina.$Version"
    "$base.zip", "$base.manifest.json", "$base-notes.md"
}

function Get-ReleaseSources([string]$Commit) {
    if ($Commit -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Expected a full plugin commit.' }
    $repo = Split-Path $PSScriptRoot
    if ((git -C $repo rev-parse --verify HEAD) -cne $Commit) { throw 'Unexpected plugin source commit.' }
    [xml]$pin = git -C $repo show "${Commit}:UnphasedCore.pin" | Out-String
    if ($LASTEXITCODE) { throw 'Cannot read committed pin.' }
    $core = $pin.Project.PropertyGroup.UnphasedCoreCommit
    if ($core -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Expected a full Core commit.' }
    [pscustomobject]@{
        Plugin = "https://github.com/zakky2k/unphased-nina-plugin/tree/$Commit"
        Core = "https://github.com/zakky2k/unphased-core/tree/$core"
        CoreCommit = $core
    }
}

function Get-SourceNotice($Sources) {
    "Unphased Nights source code (MPL-2.0)`nPlugin $($Sources.Plugin)`nCore $($Sources.Core)`n"
}

function Get-ReleaseNotes($Settings, [string]$Commit) {
    $version = $Settings.Version
    $path = "$PSScriptRoot/../docs/releases/$version.md"
    $text = ([IO.File]::ReadAllText($path)).Replace("`r`n", "`n").Trim()
    if (!$text.StartsWith("# Unphased Nights $version`n`n", [StringComparison]::Ordinal) -or
        $text -match '(?im)\b(TODO|TBD|FIXME|private|internal only)\b|[A-Z]:[\\/]|file:|<!--|\r') {
        throw 'Write reviewed public notes for the exact release version.'
    }
    $sources = Get-ReleaseSources $Commit
    return "$text`n`nSource code (MPL-2.0) · [Plugin]($($sources.Plugin)) · [Core]($($sources.Core))`n"
}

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
        SourceRepositoryUrl = ([xml](Get-Content -LiteralPath "$PSScriptRoot/Plugin.props" -Raw)).SelectSingleNode("/Project/PropertyGroup/RepositoryUrl").InnerText
        Channel = $Channel
        Homepage = $homepage
        DownloadBase = $DownloadBase
        FeaturedImage = "https://raw.githubusercontent.com/$Repository/main/assets/unphased-256.png"
    }
}

# Require the fixed shared root and reject aliases for the same revision.
function Get-SharedSourcePrefix($Documents, [string]$Revision) {
    $expected = "https://raw.githubusercontent.com/zakky2k/unphased-core/$Revision/*"
    $keys = @($Documents.Keys | Where-Object { $Documents[$_] -ceq $expected })
    if ($keys.Count -ne 1 -or $keys[0] -cne '/_core/*') { throw 'Expected one pinned shared Core SourceLink root.' }
    return '/_core/'
}
