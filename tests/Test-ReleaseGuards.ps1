# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Run after Invoke-ReleaseChecks. All mutations are confined to disposable test fixtures.
[CmdletBinding()]
param([string]$Checkout = (Split-Path $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
& python -B "$PSScriptRoot/test_graphics.py"
if ($LASTEXITCODE) { throw 'Graphics guard tests failed' }
& python -B "$PSScriptRoot/test_compatibility.py"
if ($LASTEXITCODE) { throw 'Host compatibility guard tests failed' }
& python -B "$PSScriptRoot/test_promotion.py"
if ($LASTEXITCODE) { throw 'Catalogue promotion guard tests failed' }
$assets = "$Checkout/artifacts/release"
$record = Get-Item "$assets/*.provenance.json"
$work = New-Item -ItemType Directory "$Checkout/artifacts/qualification/$([guid]::NewGuid())"
$check = "$root/build/Test-ReleaseEvidence.ps1"
function Expect-Failure([scriptblock]$Command, [string]$Reason) {
    try { & $Command } catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        Write-Host "Rejected as expected ($Reason)"
        return
    }
    throw "Expected rejection ($Reason)."
}
try {
    if (@(Get-ChildItem "$assets/*-source.zip").Count) { throw 'Unexpected source ZIP.' }
    $candidate = Get-Content $record.FullName -Raw | ConvertFrom-Json -AsHashtable
    $tagged = Get-Content $record.FullName -Raw | ConvertFrom-Json -AsHashtable
    $argsForCheck = @{
        Directory = $work.FullName
        Tag = $candidate.Tag
        Revision = $candidate.PluginCommit
        Channel = $candidate.Channel
        CandidateRecord = "$work/candidate.json"
    }
    if ($candidate.AssetsSHA256.Count -ne 3) { throw 'Expected three release assets.' }
    foreach ($asset in $candidate.AssetsSHA256.Keys) {
        if ($asset -cnotmatch '^UnphasedNina\.\d+\.\d+\.\d+\.\d+(-notes\.md|\.zip|\.manifest\.json)$') {
            throw 'Unexpected release asset name.'
        }
        Copy-Item -LiteralPath "$assets/$asset" -Destination $work.FullName
    }
    $baseFiles = @(Get-Content "$Checkout/artifacts/package-files.txt" | ForEach-Object { $_.Split('|')[1] }) + 'SOURCE.txt'
    $installer = "$assets/UnphasedNina.$($candidate.Tag.Substring(1)).zip"
    & "$PSScriptRoot/Test-CacheGuards.ps1" -Installer $installer -BaseFiles $baseFiles -Profile $candidate.CacheProfile
    . "$root/build/Release-Symbols.ps1"
    Expect-Failure {
        Test-Symbols "$Checkout/artifacts/stage/Release/UnphasedCore.dll" "$assets/symbols/Unphased.Orrery.pdb" $Checkout 'unphased-core' $candidate.CoreCommit
    } 'Mismatched or nonportable debug identity'
    # Check the emitted assembly metadata independently of the release settings.
    $manifestFile = Get-Item "$work/*.manifest.json"
    $manifest = Get-Content $manifestFile.FullName -Raw | ConvertFrom-Json
    $source = 'https://github.com/zakky2k/unphased-nina-plugin'
    . "$root/build/Release-Settings.ps1"
    $sources = Get-ReleaseSources $candidate.PluginCommit
    if ($sources.CoreCommit -cne $candidate.CoreCommit) { throw 'Mismatched Core source revision.' }
    Expect-Failure { Get-ReleaseSources 'main' } 'full plugin commit'
    Expect-Failure { Get-ReleaseSources ('0' * 40) } 'Unexpected plugin source commit'
    $coreUrl = "https://raw.githubusercontent.com/zakky2k/unphased-core/$($candidate.CoreCommit)/*"
    Expect-Failure { Get-SharedSourcePrefix @{ '/_2/*' = $coreUrl } $candidate.CoreCommit } 'pinned shared Core'
    $roots = @{ '/_core/*' = $coreUrl }
    if ((Get-SharedSourcePrefix $roots $candidate.CoreCommit) -cne '/_core/') { throw 'Incorrect mapped source prefix.' }
    Expect-Failure { Get-SharedSourcePrefix $roots ('0' * 40) } 'pinned shared Core'
    $roots['/_1/*'] = $coreUrl
    Expect-Failure { Get-SharedSourcePrefix $roots $candidate.CoreCommit } 'pinned shared Core'
    $alternate = Get-ReleaseSettings -Tag $candidate.Tag -Repository 'example/releases'
    if ($manifest.Repository -cne $source -or $alternate.SourceRepositoryUrl -cne $source -or
        $alternate.Homepage -cne 'https://github.com/example/releases') {
        throw 'Plugin source must remain independent of distribution.'
    }
    $manifest.Repository = $alternate.Homepage
    $manifest | ConvertTo-Json -Depth 20 | Set-Content $manifestFile.FullName
    Expect-Failure {
        & "$root/build/Verify-ReleaseArtifacts.ps1" -Directory $work.FullName -Tag $candidate.Tag `
            -Channel $candidate.Channel -CacheProfile $candidate.CacheProfile -SourceCommit $candidate.PluginCommit
    } 'Unexpected plugin source repository'
    Copy-Item -LiteralPath "$assets/$($manifestFile.Name)" -Destination $work.FullName -Force

    # A replaced bridge must fail even when the installer checksum is recomputed.
    $installer = Get-Item "$work/UnphasedNina.$($candidate.Tag.Substring(1)).zip"
    $zip = [IO.Compression.ZipFile]::Open($installer.FullName, [IO.Compression.ZipArchiveMode]::Update)
    try {
        $stream = $zip.GetEntry('UnphasedTerrain.dll').Open()
        try {
            # Keep the MZ signature so the independent binary identity check
            # runs after the archive's graphics dependency scan.
            $stream.Position = 2
            $value = $stream.ReadByte()
            $stream.Position = 2
            $stream.WriteByte($value -bxor 1)
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    $manifest = Get-Content $manifestFile.FullName -Raw | ConvertFrom-Json
    $manifest.Installer.Checksum = (Get-FileHash $installer.FullName).Hash
    $manifest | ConvertTo-Json -Depth 20 | Set-Content $manifestFile.FullName
    Expect-Failure {
        & "$Checkout/build/Verify-ReleaseArtifacts.ps1" -Directory $work.FullName -Tag $candidate.Tag `
            -Channel $candidate.Channel -CacheProfile $candidate.CacheProfile -SourceCommit $candidate.PluginCommit
    } 'Plugin archive hash differs from input: UnphasedTerrain.dll'
    foreach ($asset in $installer, $manifestFile) {
        Copy-Item -LiteralPath "$assets/$($asset.Name)" -Destination $work.FullName -Force
    }

    $candidate.Event = 'workflow_dispatch'
    $candidate.Ref = 'refs/heads/main'
    $candidate.Attempt = '2'
    $tagged.Attempt = '3'
    $candidate.Run = '1'
    $tagged.Event = 'push'
    $tagged.Ref = "refs/tags/$($candidate.Tag)"
    $tagged.Run = '2'
    $candidate | ConvertTo-Json -Depth 6 | Set-Content $argsForCheck.CandidateRecord
    $tagged | ConvertTo-Json -Depth 6 | Set-Content "$work/$($record.Name)"
    & $check @argsForCheck
    foreach ($field in 'Ref','Attempt') {
        $old = $candidate[$field]
        $candidate[$field] = if ($field -eq 'Ref') { 'refs/heads/another' } else { '0' }
        $candidate | ConvertTo-Json -Depth 6 | Set-Content $argsForCheck.CandidateRecord
        Expect-Failure { & $check @argsForCheck } 'separate candidate'
        $candidate[$field] = $old
    }
    $candidate | ConvertTo-Json -Depth 6 | Set-Content $argsForCheck.CandidateRecord
    $tagged.Run = '1'
    $tagged | ConvertTo-Json -Depth 6 | Set-Content "$work/$($record.Name)"
    Expect-Failure { & $check @argsForCheck } 'separate candidate'
    $tagged.Run = '2'
    $tagged | ConvertTo-Json -Depth 6 | Set-Content "$work/$($record.Name)"
    foreach ($field in 'PluginCommit','CoreCommit','CoreVersion','CorePackageSHA512','Tag','Channel','CacheProfile','CacheSourceSHA256') {
        $old = $candidate[$field]
        $candidate[$field] = 'incorrect'
        $candidate | ConvertTo-Json -Depth 6 | Set-Content $argsForCheck.CandidateRecord
        Expect-Failure { & $check @argsForCheck } 'identity differs'
        $candidate[$field] = $old
    }
    $candidate | ConvertTo-Json -Depth 6 | Set-Content $argsForCheck.CandidateRecord
    foreach ($asset in $candidate.AssetsSHA256.Keys) {
        Add-Content -LiteralPath "$work/$asset" -Value 'corrupted'
        Expect-Failure { & $check @argsForCheck } "digest mismatch for $asset"
        Copy-Item -LiteralPath "$assets/$asset" -Destination $work.FullName -Force
    }
    & $check @argsForCheck
} finally {
    # Delete only the flat files created for this invocation.
    Get-ChildItem -LiteralPath $work.FullName -File | Remove-Item
    [IO.Directory]::Delete($work.FullName)
}
