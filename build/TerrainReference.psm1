# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Reset at the start of each Assets stage. Never read a
# reference digest from the checkout, an installer, or a previous job.
$script:reference = $null
function Reset-TerrainReference { $script:reference = $null }
function Confirm-TerrainReference {
    [CmdletBinding()]
    param([string]$Core, [string]$Revision, [string]$Directory, [string[]]$Names)
    $ErrorActionPreference = 'Stop'
    $identity = @((Resolve-Path -LiteralPath $Core).Path, $Revision, $Directory) + $Names
    $identity = $identity -join '|'
    if (!$script:reference) {
        Write-Host 'Building independent terrain reference from the pinned Core checkout.'
        & "$Core/build/Build-VulkanTerrain.ps1" -Output $Directory -Rebuild
    } elseif ($script:reference.Identity -cne $identity) {
        throw 'Independent terrain reference belongs to different inputs.'
    }
    $hashes = foreach ($name in $Names) {
        (Get-FileHash -LiteralPath (Join-Path $Directory $name) -Algorithm SHA256).Hash
    }
    if (!$script:reference) {
        $script:reference = @{ Identity = $identity; Digests = $hashes -join ',' }
    } elseif ($script:reference.Digests -cne ($hashes -join ',')) {
        throw 'Independent terrain reference changed during verification.'
    } else {
        Write-Host 'Rechecked the independent terrain reference for this stage.'
    }
}
Export-ModuleMember -Function Confirm-TerrainReference,Reset-TerrainReference
