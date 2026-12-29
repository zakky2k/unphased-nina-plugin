# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Compare records obtained from independently reviewed, successful workflow runs.
# The files themselves are not authenticated proof of a successful run.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CandidateRecord,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][ValidateSet('Beta','Release')][string]$Channel,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Release-Settings.ps1"
. "$PSScriptRoot/Release-Cache.ps1"
$version = (Get-ReleaseSettings -Tag $Tag -Channel $Channel).Version
$base = "UnphasedNina.$version"
$candidate = Get-Content -LiteralPath $CandidateRecord -Raw | ConvertFrom-Json -AsHashtable
$tagged = Get-Content -LiteralPath "$Directory/$base.provenance.json" -Raw | ConvertFrom-Json -AsHashtable
if ($candidate.Event -cne 'workflow_dispatch' -or $candidate.Ref -cne 'refs/heads/main' -or
    $tagged.Event -cne 'push' -or $tagged.Ref -cne "refs/tags/$Tag" -or
    $candidate.Run -notmatch '^[1-9][0-9]*$' -or $tagged.Run -notmatch '^[1-9][0-9]*$' -or
    $candidate.Attempt -cnotmatch '\A[1-9][0-9]*\z' -or $tagged.Attempt -cnotmatch '\A[1-9][0-9]*\z' -or
    $candidate.Run -eq $tagged.Run) { throw 'Expected separate candidate and release tag runs.' }
$pin = ([xml](Get-Content "$PSScriptRoot/../UnphasedCore.pin" -Raw)).Project.PropertyGroup
foreach ($record in $candidate,$tagged) {
    if ($record.CacheProfile -cnotin 'Base','Medium' -or $record.CacheProfile -cne $tagged.CacheProfile -or
        $record.CacheSourceSHA256 -cne $tagged.CacheSourceSHA256 -or
        ($record.CacheProfile -ceq 'Medium' -and $record.CacheSourceSHA256 -cne (Get-MediumManifest).sha256) -or
        ($record.CacheProfile -ceq 'Base' -and $null -ne $record.CacheSourceSHA256) -or
        $record.AssetsSHA256.Count -ne 4 -or !$record.CorePackageSHA512 -or
        $record.CorePackageSHA512 -cne $tagged.CorePackageSHA512 -or
        $record.PluginCommit -cne $Revision -or $record.CoreCommit -cne $pin.UnphasedCoreCommit -or
        $record.CoreVersion -cne $pin.UnphasedCoreVersion -or $record.Channel -cne $Channel -or $record.Tag -cne $Tag) {
        throw 'Release identity differs from the reviewed build.'
    }
    foreach ($asset in Get-ReleaseAssetNames $version) {
        if ($record.AssetsSHA256[$asset] -ne (Get-FileHash -LiteralPath "$Directory/$asset").Hash) {
            throw "Release digest mismatch for $asset."
        }
    }
}
