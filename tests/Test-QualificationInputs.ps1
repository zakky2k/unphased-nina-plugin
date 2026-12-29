# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Use synthetic compiler output. Never execute a restored binary in this test.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))
$oldEnv = $env:GITHUB_ENV
$oldOutput = $env:GITHUB_OUTPUT
try {
    $env:GITHUB_ENV = "$work/env"
    $env:GITHUB_OUTPUT = "$work/result"
    $cache = "$work/input"
    $checker = "$root/build/Native-Inputs.ps1"
    & $checker -Mode Restore -Directory $cache
    if (Test-Path $env:GITHUB_ENV) { throw 'Missing cache accepted' }
    $null = New-Item -ItemType Directory -Path $cache
    foreach ($name in 'wgpu_native-release.dll','Vulkan-Headers-1.3.296.zip',
            'wgpu-0.33.0-py3-none-win_amd64.whl','ziglang-0.14.1-py3-none-win_amd64.whl') {
        Set-Content "$cache/$name" 'invalid'
    }
    & $checker -Mode Restore -Directory $cache
    if ((Test-Path $env:GITHUB_ENV) -or (Test-Path $env:GITHUB_OUTPUT)) { throw 'Bad digest accepted' }

    $null = New-Item -ItemType Directory -Path "$work/build"
    $null = New-Item -ItemType Directory -Path "$work/native"
    Set-Content "$work/build/Build-VulkanTerrain.ps1" 'param($Output,[switch]$Rebuild)
        if (!$Rebuild) { throw "Independent build required" }
        Add-Content "$Output/calls" "build"
        Set-Content "$Output/test.dll" "fixture"'
    Import-Module "$root/build/TerrainReference.psm1" -Scope Local -Force
    $argsForTest = @{ Core = $work.FullName; Revision = 'rev'; Directory = "$work/native"; Names = @('test.dll') }
    Confirm-TerrainReference @argsForTest
    & {
        Import-Module "$root/build/TerrainReference.psm1" -Scope Local
        Confirm-TerrainReference @argsForTest
    }
    if (@(Get-Content "$work/native/calls").Count -ne 1) { throw 'Repeated terrain build' }
    Set-Content "$work/native/test.dll" 'changed'
    try {
        Confirm-TerrainReference @argsForTest
        throw 'Corrupt reference accepted'
    } catch {
        if ($_.Exception.Message -notlike 'Independent terrain reference changed*') { throw }
    }
    Reset-TerrainReference
    Confirm-TerrainReference @argsForTest
    if (@(Get-Content "$work/native/calls").Count -ne 2) { throw 'Missing fresh terrain build' }
} finally {
    $env:GITHUB_ENV = $oldEnv
    $env:GITHUB_OUTPUT = $oldOutput
    if ($work.Parent.FullName -eq (Get-Item ([IO.Path]::GetTempPath())).FullName.TrimEnd('\','/') -and
            $work.Name -match '^[0-9a-f-]{36}$') {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
