# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Hosted gate only. Local builds can qualify commits before they are pushed.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Revision)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Release-Settings.ps1"
$sources = Get-ReleaseSources $Revision
foreach ($url in $sources.Plugin, $sources.Core) {
    $response = Invoke-WebRequest -Method Head -Uri $url -MaximumRedirection 0 -TimeoutSec 30
    if ($response.StatusCode -ne 200) { throw "Public source unavailable at $url" }
}
$pin = Invoke-RestMethod -Uri "https://raw.githubusercontent.com/zakky2k/unphased-nina-plugin/$Revision/UnphasedCore.pin" -MaximumRedirection 0 -TimeoutSec 30
if (([xml]$pin).Project.PropertyGroup.UnphasedCoreCommit -cne $sources.CoreCommit) {
    throw 'Public Core pin differs from the committed pin.'
}
Write-Host "Verified anonymous source access for $Revision and $($sources.CoreCommit)."
