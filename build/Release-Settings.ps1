# Dot-source this helper to validate inputs without building or contacting GitHub.
$UnphasedPublicReleaseRepository = 'zakky2k/unphased-nina-plugin'

function Get-ReleaseAssetNames([string]$Version) {
    $base = "UnphasedNina.$Version"
    "$base.zip", "$base-source.zip", "$base.manifest.json", "$base-notes.md"
}

function Get-ReleaseNotes($Settings) {
    $version = $Settings.Version
    $path = "$PSScriptRoot/../docs/releases/$version.md"
    $text = ([IO.File]::ReadAllText($path)).Replace("`r`n", "`n").Trim()
    if (!$text.StartsWith("# Unphased Nights $version`n`n", [StringComparison]::Ordinal) -or
        $text -match '(?im)\b(TODO|TBD|FIXME|private|internal only)\b|[A-Z]:[\\/]|file:|<!--|\r') {
        throw 'Write reviewed public notes for the exact release version.'
    }
    $link = "$($Settings.DownloadBase)/UnphasedNina.$version-source.zip"
    return "$text`n`n[Download the matching source code (MPL-2.0)]($link)`n"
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

function Export-ReleaseSource([string]$Root, [string]$Commit, [string]$Prefix, [string]$OutputPath) {
    # Two sibling source trees allow an offline source snapshot to use Development mode.
    # Only committed content from the plugin revision and its exact Core pin is exported.
    $core = Join-Path $Root '../unphased-core'
    [xml]$pin = git -C $Root show "${Commit}:UnphasedCore.pin" | Out-String
    if ($LASTEXITCODE) { throw 'Cannot read committed pin.' }
    $sha = $pin.Project.PropertyGroup.UnphasedCoreCommit
    if ($sha -notmatch '^[0-9a-f]{40}$') { throw 'Invalid Core revision.' }
    $trees = @(
        @{ Repo=$Root; Revision=$Commit; Name='unphased-nina-plugin' },
        @{ Repo=$core; Revision=$sha; Name='unphased-core' }
    )
    $out = [IO.Compression.ZipFile]::Open($OutputPath, 'Create')
    try {
        foreach ($tree in $trees) {
            $tmp = [IO.Path]::GetTempFileName()
            try {
                git -C $tree.Repo -c core.autocrlf=false archive --format=zip "--output=$tmp" $tree.Revision
                if ($LASTEXITCODE) { throw "Cannot export $($tree.Name)." }
                $inputZip = [IO.Compression.ZipFile]::OpenRead($tmp)
                try {
                    foreach ($entry in $inputZip.Entries) {
                        if (!$entry.Name) { continue }
                        # Source snapshots must not depend on host time zone or deflater version.
                        $copy = $out.CreateEntry("$Prefix/$($tree.Name)/$($entry.FullName)", [IO.Compression.CompressionLevel]::NoCompression)
                        $copy.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
                        $source = $entry.Open()
                        $target = $copy.Open()
                        try { $source.CopyTo($target) } finally { $target.Dispose(); $source.Dispose() }
                    }
                } finally { $inputZip.Dispose() }
            } finally { [IO.File]::Delete($tmp) }
        }
    } finally { $out.Dispose() }
}

# Require the fixed shared root and reject aliases for the same revision.
function Get-SharedSourcePrefix($Documents, [string]$Revision) {
    $expected = "https://raw.githubusercontent.com/zakky2k/unphased-core/$Revision/*"
    $keys = @($Documents.Keys | Where-Object { $Documents[$_] -ceq $expected })
    if ($keys.Count -ne 1 -or $keys[0] -cne '/_core/*') { throw 'Expected one pinned shared Core SourceLink root.' }
    return '/_core/'
}
