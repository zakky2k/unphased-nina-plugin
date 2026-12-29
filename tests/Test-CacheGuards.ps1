# This Source Code Form is subject to the Mozilla Public License, v. 2.0.
# Use the qualified archive in memory. Never edit a release asset.
param([string]$Installer, [string[]]$BaseFiles, [string]$Profile)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../build/Release-Cache.ps1"
$zip = [IO.Compression.ZipFile]::OpenRead($Installer)
try {
    $null = Test-ReleaseInventory $zip $BaseFiles $Profile
} finally { $zip.Dispose() }

function Test-Mutation([scriptblock]$Change, [string]$Reason, [string]$Expected = $Profile) {
    $stream = [IO.MemoryStream]::new()
    try {
        $source = [IO.File]::OpenRead($Installer)
        try { $source.CopyTo($stream) } finally { $source.Dispose() }
        $stream.Position = 0
        $copy = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Update, $true)
        try { & $Change $copy } finally { $copy.Dispose() }
        $stream.Position = 0
        $copy = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        try {
            if ($Reason) {
                Expect-Failure { Test-ReleaseInventory $copy $BaseFiles $Expected } $Reason
            } else {
                $null = Test-ReleaseInventory $copy $BaseFiles $Expected
            }
        } finally { $copy.Dispose() }
    } finally { $stream.Dispose() }
}

foreach ($extra in 'atlas-cache/unlisted.dll','mars-atlas/unlisted.tiles','UnphasedCore.dll','../outside') {
    Test-Mutation { param($zip) $null = $zip.CreateEntry($extra) } 'package inventory'
}
if ($Profile -eq 'Medium') {
    Test-Mutation { param($zip) $zip.GetEntry('atlas-cache/atlas-cache-set.json').Delete() } 'package inventory'
    Test-Mutation { param($zip) $null = $zip.CreateEntry('atlas-cache/color-16k.jpg') } 'package inventory'
    Test-Mutation { param($zip) $zip.GetEntry('atlas-cache/color-16k.jpg').Delete()
        $null = $zip.CreateEntry('atlas-cache/COLOR-16K.jpg') } 'package inventory'
    foreach ($member in 'color-16k.jpg','elevation-16.zlib','atlas-cache-set.json') {
        Test-Mutation {
            param($zip)
            $file = $zip.GetEntry("atlas-cache/$member").Open()
            try {
                $value = $file.ReadByte()
                $file.Position = 0
                $file.WriteByte($value -bxor 1)
            } finally { $file.Dispose() }
        } 'Medium cache checksum mismatch'
    }
    Test-Mutation { } 'package inventory' 'Base'
    Test-Mutation {
        param($zip)
        foreach ($entry in @($zip.Entries)) {
            if ($entry.FullName.StartsWith('atlas-cache/')) { $entry.Delete() }
        }
    } '' 'Base'
} else {
    Test-Mutation { } 'package inventory' 'Medium'
}
