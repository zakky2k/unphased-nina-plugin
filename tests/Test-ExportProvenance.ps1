# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# Check a Base PackagePlugin build of two Git-free source exports.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Checkout)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $Checkout).Path
if ((Test-Path "$root/.git") -or (Test-Path "$root/../unphased-core/.git")) {
    throw 'Expected two source exports.'
}
$stage = "$root/artifacts/stage/Release"
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo("$stage/UnphasedNina.dll").FileVersion
$zip = [IO.Compression.ZipFile]::OpenRead("$root/artifacts/release/UnphasedNina.$version.zip")
try {
    if ($zip.GetEntry('SOURCE.txt')) { throw 'An export cannot attest a release revision.' }
    foreach ($name in 'UnphasedNina.dll','UnphasedCore.dll','renderer/Unphased.Orrery.dll','UnphasedNina.pdb') {
        $path = "$stage/$name"
        $stream = $zip.GetEntry($name).Open()
        try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath $path).Hash) { throw "Stage mismatch for $name." }
        if ($name.EndsWith('.dll') -and [Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion -match '\+[a-f0-9]{40}') {
            throw "Unexpected source revision for $name."
        }
        Write-Output "$name $hash"
    }
} finally { $zip.Dispose() }

foreach ($path in "$stage/UnphasedNina.pdb",
                  "$root/../unphased-core/src/UnphasedCore/bin/Release/net8.0/UnphasedCore.pdb",
                  "$root/artifacts/native-orrery/renderer/Unphased.Orrery.pdb") {
    $symbols = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream([IO.File]::OpenRead($path))
    try {
        $reader = $symbols.GetMetadataReader()
        foreach ($handle in $reader.CustomDebugInformation) {
            $entry = $reader.GetCustomDebugInformation($handle)
            if ($reader.GetGuid($entry.Kind) -eq 'CC110556-A091-4D38-9FEC-25AB9A351A6A') {
                throw "SourceLink from an unverified checkout in $path."
            }
        }
        foreach ($handle in $reader.Documents) {
            $document = $reader.GetString($reader.GetDocument($handle).Name)
            # The SDK numbers additional mapped roots in archive builds.
            if ($document -notmatch '^/_(core|[0-9]+)?/' -or $document -match '[:\\]|\.\./') {
                throw "Nonportable document $document."
            }
        }
    } finally { $symbols.Dispose() }
}
