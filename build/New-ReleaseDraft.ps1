# Offline preview only. Never creates a remote draft or a tag.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$CandidateRecord,
    [string]$Directory = (Join-Path $PSScriptRoot '../artifacts/release'),
    [ValidateSet('Release','Beta')][string]$Channel = 'Release'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
$settings = Get-ReleaseSettings -Tag $Tag -Channel $Channel
$root = Split-Path $PSScriptRoot
$sourceCommit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'Could not determine the release source commit.' }
$tagCommit = git -C $root rev-parse --verify "refs/tags/$Tag^{commit}"
if ($LASTEXITCODE -or $tagCommit -cne $sourceCommit) { throw 'Check out the verified source tag before drafting.' }
& "$PSScriptRoot/Test-ReleaseEvidence.ps1" -CandidateRecord $CandidateRecord -Directory $Directory -Tag $Tag -Channel $Channel -Revision $sourceCommit
$verify = @{ Directory = $Directory; Tag = $Tag; Repository = $settings.Repository; SourceCommit = $sourceCommit; Channel = $Channel }
& "$PSScriptRoot/Verify-ReleaseArtifacts.ps1" @verify
$notesPath = Join-Path $Directory "UnphasedNina.$($settings.Version)-notes.md"
if ([IO.File]::ReadAllText($notesPath) -cne (Get-ReleaseNotes $settings $sourceCommit)) {
    throw 'Release notes differ from the reviewed source.'
}
[ordered]@{
    PreviewOnly = $true
    Repository = $settings.Repository
    Tag = $Tag
    Revision = $sourceCommit
    Prerelease = $Channel -eq 'Beta'
    Files = @(Get-ReleaseAssetNames $settings.Version)
    Body = Get-ReleaseNotes $settings $sourceCommit
} | ConvertTo-Json
