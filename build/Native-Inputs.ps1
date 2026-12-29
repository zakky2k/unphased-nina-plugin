# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Treat the Actions cache as untrusted. Only these four pinned downloads may
# reach Core's offline path. Core checks each again before using it.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Restore','Collect')][string]$Mode,
    [Parameter(Mandatory)][string]$Directory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$files = [ordered]@{
    'wgpu_native-release.dll' = '2553D71226C96F97AED09D899FE9D530FFAB726187C5D2C0BA87228901968BD6'
    'Vulkan-Headers-1.3.296.zip' = '45A8C99F867A686B85BBB6FA460DAD41840ECFA1CA111A29F044387F47308DCE'
    'wgpu-0.33.0-py3-none-win_amd64.whl' = '8F17BD24115D74657234EACD5410D7CC1E6B6366EF9FF515E99D7463E17E8895'
    'ziglang-0.14.1-py3-none-win_amd64.whl' = 'E4F7E089A44D5CE34181853A90CDB8456E63C6640F5D44B844A117055326C375'
}
function Test-Inputs([string]$Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Container)) { return $false }
    if ((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
    if (@(Get-ChildItem -LiteralPath $Path -Force).Count -ne $files.Count) { return $false }
    foreach ($name in $files.Keys) {
        $file = Join-Path $Path $name
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { return $false }
        if ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
        if ((Get-FileHash -LiteralPath $file).Hash -cne $files[$name]) { return $false }
    }
    return $true
}
if ($Mode -eq 'Collect') {
    # Never write into a directory supplied by a cache restore.
    $null = New-Item -ItemType Directory -Path $Directory
    $terrain = "$PSScriptRoot/../src/UnphasedNina/obj/terrain/Release"
    foreach ($name in $files.Keys) {
        $source = if ($name -eq 'wgpu_native-release.dll') {
            "$terrain/Unphased.Wgpu.2553D71226C96F97.dll"
        } else { "$terrain.inputs/wheels/$name" }
        Copy-Item -LiteralPath $source -Destination (Join-Path $Directory $name)
    }
}
if (!(Test-Inputs $Directory)) {
    if ($Mode -eq 'Collect') { throw 'New native inputs differ from the approved digests.' }
    Write-Host 'No valid native cache. Use the clean Core build.'
    return
}
$path = (Resolve-Path -LiteralPath $Directory).Path
if ($env:GITHUB_ENV) { "ATLAS_ORRERY_WHEELS=$path" >> $env:GITHUB_ENV }
if ($env:GITHUB_OUTPUT) { 'verified=true' >> $env:GITHUB_OUTPUT }
Write-Host 'Verified the private Windows runtime, Vulkan headers and both compiler inputs.'
