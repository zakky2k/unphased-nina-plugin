# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Use a clean pair and a Base snapshot built by Development-Snapshot.ps1.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Checkout,
    [Parameter(Mandatory)][string]$SnapshotDirectory,
    [Parameter(Mandatory)][string]$WorkDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$scriptPath = "$PSScriptRoot/../build/Development-Snapshot.ps1"
. "$PSScriptRoot/../build/Release-Settings.ps1"
function Assert-Rejected([scriptblock]$Action, [string]$Pattern) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -notlike $Pattern) { throw }
        Write-Host "Rejected as expected ($Pattern)"
        return
    }
    throw "Expected rejection ($Pattern)"
}
$work = (New-Item -ItemType Directory -Path $WorkDirectory).FullName
$record = Join-Path $SnapshotDirectory 'snapshot.json'
$data = Get-Content -LiteralPath $record -Raw | ConvertFrom-Json
$params = @{
    Checkout = $Checkout
    Record = $record
    RecordSha256 = (Get-FileHash -LiteralPath $record).Hash
    Installer = Join-Path $SnapshotDirectory "UnphasedNina.$($data.Inputs.Version).zip"
    CacheProfile = 'Base'
}
& $scriptPath @params
Assert-Rejected { Get-CheckoutIdentity $work 'unphased-nina-plugin' } 'Missing Git checkout*'
Assert-Rejected { Get-CheckoutIdentity $Checkout 'unphased-core' } 'Unexpected source origin*'
Assert-Rejected { Assert-Checkout $Checkout 'unphased-nina-plugin' ('0'*40) } 'Unexpected revision*'
Assert-Rejected { Assert-StagedRevisions "$Checkout/artifacts/snapshot-build/stage/Release" $data.Inputs.Plugin.Commit ('0'*40) } 'Unexpected source revision in UnphasedCore.dll*'
$bad = $params.Clone()
$bad.RecordSha256 = '0'*64
Assert-Rejected { & $scriptPath @bad } 'Unexpected snapshot record digest*'
$bad = $params.Clone()
$bad.CacheProfile = 'Medium'
Assert-Rejected { & $scriptPath @bad } 'CacheProfile differs*'
$bad = $params.Clone()
$bad.Installer = "$work/changed.zip"
Set-Content -LiteralPath $bad.Installer -Value 'changed'
Copy-Item -LiteralPath ([IO.Path]::ChangeExtension($params.Installer,'manifest.json')) -Destination "$work/changed.manifest.json"
Assert-Rejected { & $scriptPath @bad } 'Installer differs*'

# Recompute the fixture digest so these exercise the identity checks.
foreach ($case in 'Plugin','Core','CorePin','CoreVersion','Version','Manifest') {
    $fixture = Get-Content -LiteralPath $record -Raw | ConvertFrom-Json -AsHashtable
    switch ($case) {
        'Plugin' { $fixture.Inputs.Plugin.Dirty = $true; $pattern = 'Plugin had local changes*' }
        'Core' { $fixture.Inputs.Core.LocalProps = $true; $pattern = 'Core had local changes*' }
        'Manifest' { $fixture.SHA256.Manifest = '0'*64; $pattern = 'Snapshot Manifest changed*' }
        default {
            $fixture.Inputs[$case] = '0.0.0.0'
            if ($case -eq 'Version') { $fixture.Id = '0.0.0.0_dev.001' }
            $pattern = "$case differs*"
        }
    }
    $bad = $params.Clone()
    $bad.Record = "$work/$case.json"
    $fixture | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $bad.Record
    $bad.RecordSha256 = (Get-FileHash -LiteralPath $bad.Record).Hash
    Assert-Rejected { & $scriptPath @bad } $pattern
}
