[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$NotesFile,
    [Parameter(Mandatory)][string]$CandidateRecord,
    [string]$Repository = 'zakky2k/unphased-nights-plugin-release',
    [string]$Directory = (Join-Path $PSScriptRoot '../artifacts/release'),
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
$settings = Get-ReleaseSettings -Tag $Tag -Repository $Repository -Channel $Channel
$root = Split-Path $PSScriptRoot
$sourceCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Could not determine the release source commit.' }
$tagCommit = git -C $root rev-parse --verify "refs/tags/$Tag^{commit}"
if ($LASTEXITCODE -or $tagCommit -cne $sourceCommit) { throw 'Check out the verified source tag before drafting.' }
& "$PSScriptRoot/Test-ReleaseEvidence.ps1" -CandidateRecord $CandidateRecord -Directory $Directory -Tag $Tag -Channel $Channel -Revision $sourceCommit
$notes = ([string](Get-Content -Raw -LiteralPath $NotesFile)).Trim()
if (!$notes) { throw 'Write short, user-facing release notes before creating a draft.' }

$verify = @{ Directory = $Directory; Tag = $Tag; Repository = $Repository; SourceCommit = $sourceCommit; Channel = $Channel }
& "$PSScriptRoot/Verify-ReleaseArtifacts.ps1" @verify
$versioned = "UnphasedNina.$($settings.Version)"
$installer = Join-Path $Directory "$versioned.zip"
$manifest = Join-Path $Directory "$versioned.manifest.json"
$source = Join-Path $Directory "$versioned-source.zip"
$notesAsset = Join-Path $Directory "$versioned-notes.md"
if ((Resolve-Path -LiteralPath $NotesFile).Path -eq [IO.Path]::GetFullPath($notesAsset)) {
    throw 'Choose an authored notes file outside the generated release assets.'
}
$publicNotes = @($notes, '', "[Download the matching source code (MPL-2.0)]($($settings.DownloadBase)/$versioned-source.zip)", '')
[IO.File]::WriteAllLines($notesAsset, $publicNotes)
$argsForRelease = @('release', 'create', $Tag, $installer, $manifest, $source, $notesAsset,
    '--repo', $Repository, '--draft', '--target', 'main', '--title', "Unphased Nights $Tag",
    '--notes-file', $notesAsset)
if ($Channel -eq 'Beta') { $argsForRelease += '--prerelease' }
& gh @argsForRelease
if ($LASTEXITCODE) { throw 'GitHub could not create the release draft.' }
