# Verify-CoreConsumption.ps1 - consumed-assembly integrity check (UPN-310).
# Owner-approved bounded release hardening (2026-12-26 section 1): verifies that the
# Unphased.Core assembly actually consumed by a build matches the lib payload embedded
# in the verified authoritative local package (.unphased-feed at the pinned identity).
# NuGet lock files and cache metadata do NOT cover modification of extracted cache
# contents; this check closes that gap (demonstrated by the B2 compatible-substitution
# test, UPN-304.6.3/UPN-304.9 cache-integrity evidence).
# Usage:
#   .\build\Verify-CoreConsumption.ps1 -AssemblyPath <built UnphasedCore.dll>
#   .\build\Verify-CoreConsumption.ps1 -AssemblyPath <dll> -RepositoryRoot <root> -Version <v>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AssemblyPath,
    [string]$RepositoryRoot,
    [string]$Version
)
$ErrorActionPreference = 'Stop'
if (-not $RepositoryRoot) { $RepositoryRoot = Split-Path $PSScriptRoot -Parent }
[xml]$pinXml = Get-Content (Join-Path $RepositoryRoot 'UnphasedCore.pin') -Raw
$pg = $pinXml.Project.PropertyGroup
if (-not $Version) { $Version = $pg.UnphasedCoreVersion }
if (-not $Version) { Write-Error 'UnphasedCore.pin declares no UnphasedCoreVersion.'; exit 1 }

$nupkg = Join-Path $RepositoryRoot ".unphased-feed\Unphased.Core.$Version.nupkg"
if (-not (Test-Path $nupkg)) { Write-Error "Verified local feed package not found: $nupkg (run tools/Get-UnphasedCorePackage.ps1 first)."; exit 1 }
if (-not (Test-Path $AssemblyPath)) { Write-Error "Consumed assembly not found: $AssemblyPath"; exit 1 }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $nupkg).Path)
try {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq 'lib/net8.0/UnphasedCore.dll' }
    if (-not $entry) { Write-Error "Package $nupkg has no lib/net8.0/UnphasedCore.dll payload."; exit 1 }
    $ms = New-Object IO.MemoryStream
    $s = $entry.Open(); $s.CopyTo($ms); $s.Dispose()
    $ms.Position = 0
    $payloadHash = (Get-FileHash -InputStream $ms -Algorithm SHA256).Hash
    $ms.Dispose()
} finally { $zip.Dispose() }

$consumedHash = (Get-FileHash -LiteralPath $AssemblyPath -Algorithm SHA256).Hash
if ($consumedHash -ne $payloadHash) {
    Write-Error (("CONSUMED ASSEMBLY MISMATCH: build consumed {0} (SHA256 {1}) but the verified local package payload is {2} (Unphased.Core {3}). " +
        'Possible extracted-cache tampering or wrong package source; this build must be rejected.') -f $AssemblyPath, $consumedHash, $payloadHash, $Version)
    exit 1
}
Write-Host "OK: consumed Unphased.Core assembly matches the verified local package payload (SHA256 $consumedHash, Unphased.Core $Version)."
exit 0