# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
[CmdletBinding()]
param(
    [ValidateSet('Medium','Base')][string]$CacheProfile = 'Medium',
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision,
    [Parameter(Mandatory)][ValidateSet('Beta','Release')][string]$Channel,
    [string]$Tag,
    [ValidateSet('All','Core','Dependencies','Provenance','Build','Tests','Assets')]
    [string]$Stage = 'All',
    [string]$Checkout = (Split-Path $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
$plugin = (Resolve-Path -LiteralPath $Checkout).Path
$core = (Resolve-Path -LiteralPath "$plugin/../unphased-core").Path
$work = "$plugin/artifacts/qualification"
$output = "$plugin/artifacts/release"
$pin = ([xml](Get-Content "$plugin/UnphasedCore.pin" -Raw)).Project.PropertyGroup
$version = ([xml](Get-Content "$plugin/build/Plugin.props" -Raw)).SelectSingleNode('//Version').InnerText
$expectedTag = "v$version"
. "$plugin/build/Release-Settings.ps1"
Get-ReleaseSettings -Tag $expectedTag -Channel $Channel | Out-Null
if ($Channel -cnotin 'Beta','Release') { throw 'Use the canonical channel spelling.' }
function Assert-Checkout([string]$Path, [string]$Name, [string]$Commit) {
    if ($Commit -cnotmatch '^[0-9a-f]{40}$' -or (git -C $Path rev-parse HEAD) -cne $Commit) {
        throw "Unexpected revision for $Name."
    }
    if ((git -C $Path remote get-url origin) -cnotin "https://github.com/zakky2k/$Name.git","https://github.com/zakky2k/$Name") {
        throw "Unexpected source origin for $Name."
    }
    if (git -C $Path status --porcelain --untracked-files=all) { throw "Dirty checkout for $Name." }
}
function Assert-Inputs {
    Assert-Checkout $plugin 'unphased-nina-plugin' $Revision
    Assert-Checkout $core 'unphased-core' $pin.UnphasedCoreCommit
    if ($Tag) {
        if ($Tag -cne $expectedTag) { throw 'Tag differs from Plugin.props.' }
        if ((git -C $plugin rev-parse --verify "refs/tags/$Tag^{commit}") -cne $Revision) {
            throw 'Tag differs from the approved revision.'
        }
    }
}
$stages = 'Core','Dependencies','Provenance','Build','Tests','Assets'
$receipt = "$work/completed-stage"
$identity = "$Revision/$($pin.UnphasedCoreCommit)/$Channel/$CacheProfile/$Tag"
$previous = $env:NUGET_PACKAGES
Push-Location $plugin
try {
    $env:NUGET_PACKAGES = "$work/packages"
    foreach ($step in $stages) {
        if ($Stage -ne 'All' -and $Stage -ne $step) { continue }
        Write-Host "Release checks - $step"
        Assert-Inputs
        if ($step -ne 'Core') {
            $prior = $stages[$stages.IndexOf($step) - 1]
            if ((Get-Content -LiteralPath $receipt -Raw).Trim() -cne "$identity/$prior") {
                throw "Expected successful $prior for the same release inputs."
            }
        }
        switch ($step) {
            Core {
                python -B "$plugin/build/verify_compatibility.py"
                foreach ($path in $work,$output,"$plugin/local.props","$core/local.props","$plugin/.unphased-feed") {
                    if (Test-Path -LiteralPath $path) { throw "Use fresh release checkouts. Found $path" }
                }
                if ($env:UNPHASED_ATLAS_CACHE_SET -or $env:UNPHASED_CACHE_HELPER) { throw 'Release checks reject custom cache overrides.' }
                New-Item -ItemType Directory -Path $work | Out-Null
                Push-Location $core
                try {
                    dotnet test tests/UnphasedCore.Tests -c Release -- "NUnit.TestOutputXml=$work/results/Core"
                    foreach ($mode in 'Build','Verify') {
                        pwsh -NoProfile -File tools/Verify-UnphasedResourceBundle.ps1 -Mode $mode -PinPath "$plugin/UnphasedCore.pin" -ManifestPath "$work/resources.json"
                    }
                } finally { Pop-Location }
            }
            Dependencies {
                pwsh -NoProfile -File build/Qualify-ReleaseDependencies.ps1 -CachePath "$work/locked"
            }
            Provenance {
                # Retain the standalone guard and verify both sides before solution restore.
                $cached = "$work/locked/unphased.core/$($pin.UnphasedCoreVersion)/lib/net8.0/UnphasedCore.dll"
                $consumed = "$plugin/src/UnphasedNina/bin/Release/net8.0-windows/UnphasedCore.dll"
                foreach ($dll in $cached,$consumed) {
                    pwsh -NoProfile -File build/Verify-CoreConsumption.ps1 -AssemblyPath $dll
                }
            }
            default {
                if ($step -ne 'Assets') {
                    pwsh -NoProfile -File build/Build-Release.ps1 -CacheProfile $CacheProfile -Tag $expectedTag -Channel $Channel -Stage $step
                } else {
                    # Keep both independent verification passes in the same process.
                    Import-Module "$plugin/build/TerrainReference.psm1" -Scope Local
                    Reset-TerrainReference
                    & "$plugin/build/Build-Release.ps1" -CacheProfile $CacheProfile -Tag $expectedTag -Channel $Channel -Stage Assets
                    Assert-Inputs
                    & "$PSScriptRoot/Test-ReleaseProvenance.ps1" -CacheProfile $CacheProfile -Checkout $plugin -Directory $output -Tag $expectedTag -Channel $Channel -Revision $Revision
                    $installer = @(Get-ChildItem -LiteralPath $output -Filter "*.$version.zip")
                    if ($installer.Count -ne 1) { throw 'Expected one verified installer.' }
                    & "$PSScriptRoot/Test-PackagedRuntime.ps1" -Installer $installer[0].FullName -CacheProfile $CacheProfile
                }
            }
        }
        Set-Content -LiteralPath $receipt -Value "$identity/$step"
    }
} finally {
    $env:NUGET_PACKAGES = $previous
    Pop-Location
}
