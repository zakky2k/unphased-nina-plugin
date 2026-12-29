# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# The separate renderer/ runtime belongs to the Orrery and remains isolated.
$TerrainPackageFiles = @('UnphasedTerrain.dll', 'Unphased.Wgpu.2553D71226C96F97.dll', 'Terrain-NOTICES.txt')

function Assert-PackageInput([IO.Compression.ZipArchive]$Archive, [string]$Name, [string]$Root) {
    $original = Get-Item -LiteralPath (Join-Path $Root $Name) -ErrorAction Stop
    $item = $Archive.GetEntry($Name)
    if (!$item -or !$original.Length -or $item.Length -ne $original.Length) {
        throw "Missing or mismatched plugin file: $Name"
    }
    $stream = $item.Open()
    try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
    if ($hash -ne (Get-FileHash -LiteralPath $original.FullName -Algorithm SHA256).Hash) {
        throw "Plugin archive hash differs from input: $Name"
    }
}
