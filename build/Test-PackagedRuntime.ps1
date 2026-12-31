# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Called after archive inventory and provenance verification. Never install to the host.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][ValidateSet('Medium','Base')][string]$CacheProfile
)
$ErrorActionPreference = 'Stop'
$releasePin = (Get-Content "$PSScriptRoot/../global.json" -Raw | ConvertFrom-Json).releaseSdkVersion
$selectedSdk = dotnet --version
if ($LASTEXITCODE -or !$releasePin -or $selectedSdk -ne $releasePin) {
    throw "Expected release SDK $releasePin, selected $selectedSdk. Use an isolated SDK installation."
}
Write-Verbose "Release SDK $selectedSdk" -Verbose
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
$plugin = Split-Path $PSScriptRoot
$work = "$plugin/artifacts/qualification"
$payload = "$work/extracted"
$results = "$work/results"
$oldBridge = $env:UNPHASED_TERRAIN_TEST_DIRECTORY
$oldCache = $env:UNPHASED_ATLAS_CACHE_FIXTURES
$oldRecipe = $env:UNPHASED_BUNDLED_RECIPE
function Test-PackagedCase($Project, $Case, $Name) {
    $out = "$results/$Name"
    if (Test-Path $out) { throw "Stale package test results for $Name." }
    dotnet test $Project -c Release --no-build --no-restore --filter "FullyQualifiedName=$Case" -- "NUnit.TestOutputXml=$out"
    $files = @(Get-ChildItem -LiteralPath $out -Filter '*.xml')
    if ($files.Count -ne 1) { throw "Expected one test report for $Name." }
    $xml = [xml](Get-Content -LiteralPath $files[0].FullName -Raw)
    $cases = $xml.SelectNodes('//test-case')
    if ($cases.Count -ne 1 -or $cases[0].fullname -cne $Case -or $cases[0].result -cne 'Passed') {
        throw "$Case did not run and pass."
    }
}
if (Test-Path $payload) { throw 'Use a fresh extraction directory.' }
[IO.Compression.ZipFile]::ExtractToDirectory($Installer, $payload)
Push-Location "$plugin/../unphased-core"
try {
    $env:UNPHASED_TERRAIN_TEST_DIRECTORY = $payload
    Test-PackagedCase 'tests/UnphasedCore.Tests' 'UnphasedCore.Tests.VulkanTerrainTests.BuiltBridgeExportsTheExpectedAbi' 'Bridge'
    Set-Location $plugin
    if ($CacheProfile -eq 'Medium') {
        $env:UNPHASED_ATLAS_CACHE_FIXTURES = "$payload/atlas-cache"
        $env:UNPHASED_BUNDLED_RECIPE = "$payload/atlas-cache"
        Test-PackagedCase 'tests/UnphasedNina.Tests' 'Zakfo.Unphased.Tests.Features.planner.LunarAtlasRenderSmoke.InstalledJpegPhotoCacheDecodes' 'Medium'
    }
    Set-Content -LiteralPath "$results/package-profile.txt" -Value $CacheProfile
} finally {
    $env:UNPHASED_TERRAIN_TEST_DIRECTORY = $oldBridge
    $env:UNPHASED_ATLAS_CACHE_FIXTURES = $oldCache
    $env:UNPHASED_BUNDLED_RECIPE = $oldRecipe
    Pop-Location
}
