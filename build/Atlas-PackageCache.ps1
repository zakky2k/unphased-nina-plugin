$AtlasPackagePrefix = 'atlas-cache/'
$AtlasCacheManifestName = 'atlas-cache-set.json'

function Get-AtlasPackageMembers($record) {
    if ($record.version -ne 1 -or !$record.files) { throw 'Expected an Atlas Inventory set manifest.' }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($member in $record.files) {
        $path = $member.path
        $plain = $path -cmatch '^[A-Za-z0-9._-]+\.(jpg|zlib|gz|tiles)$'
        $native = $path -cmatch '^kaguya-native/[A-Za-z0-9._-]+\.tiles$'
        $support = $path -cin @('atlas-layer-recipe.json','atlas-cache-encoding.json','atlas-overlays.json','photo-tone-27k.bin',
            'wac-emp-north-152.json','photo-selected.txt','elevation-selected.txt','polar-selected.txt',
            'regional-photo-selected.txt','wac-photo.enabled','wac-emp-north-152-installed.tiles.enabled')
        if ($path -isnot [string] -or !($plain -or $native -or $support) -or !$seen.Add($path) -or
            ($member.bytes -isnot [int] -and $member.bytes -isnot [long]) -or $member.bytes -lt 0 -or
            $member.sha256 -notmatch '^[0-9a-f]{64}$') {
            throw "Invalid packaged Atlas cache member: $path"
        }
        $member
    }
}

function Add-AtlasPackageCache($Archive, [string]$CacheSet) {
    $folder = (Resolve-Path -LiteralPath $CacheSet).Path
    if ((Get-Item -LiteralPath $folder).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Atlas Inventory inputs must be regular files and directories.'
    }
    $manifestPath = Join-Path $folder $AtlasCacheManifestName
    if ((Get-Item -LiteralPath $manifestPath).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The Atlas cache manifest must be a regular file.'
    }
    $record = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
    $members = @(Get-AtlasPackageMembers $record)
    foreach ($member in $members) {
        $path = Join-Path $folder $member.path
        $file = Get-Item -LiteralPath $path
        if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            ($file.Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $file.Length -ne $member.bytes -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $member.sha256) {
            throw "Atlas cache file failed verification: $($member.path)"
        }
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($Archive, $path,
            "$AtlasPackagePrefix$($member.path)", [IO.Compression.CompressionLevel]::NoCompression) | Out-Null
    }
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($Archive, $manifestPath,
        "$AtlasPackagePrefix$AtlasCacheManifestName") | Out-Null
}

function Test-AtlasPackageCache($Archive) {
    $prefix = "$AtlasPackagePrefix$AtlasCacheManifestName"
    $entries = @($Archive.Entries | Where-Object { $_.FullName.StartsWith($AtlasPackagePrefix, [StringComparison]::Ordinal) })
    if (!$entries.Count) { return }
    $manifest = $Archive.GetEntry($prefix)
    if (!$manifest) { throw 'Missing packaged Atlas cache manifest.' }
    $reader = [IO.StreamReader]::new($manifest.Open())
    try { $record = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    $members = @(Get-AtlasPackageMembers $record)
    $expected = @($prefix) + @($members | ForEach-Object { "$AtlasPackagePrefix$($_.path)" })
    if ($entries.Count -ne $expected.Count -or
        (Compare-Object -ReferenceObject $expected -DifferenceObject @($entries.FullName) -CaseSensitive)) {
        throw 'Unexpected files in the packaged Atlas cache.'
    }
    foreach ($member in $members) {
        $entry = $Archive.GetEntry("$AtlasPackagePrefix$($member.path)")
        $stream = $entry.Open()
        try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
        if ($entry.Length -ne $member.bytes -or $hash -ne $member.sha256) {
            throw "Packaged Atlas cache file failed verification: $($member.path)"
        }
    }
}

$MarsPackagePrefix = 'mars-atlas/'

function Get-VerifiedMarsCacheEntries($Archive) {
    $manifestName = "${MarsPackagePrefix}mars-cache-set.json"
    $entries = @($Archive.Entries | Where-Object { $_.FullName.StartsWith($MarsPackagePrefix, [StringComparison]::Ordinal) })
    $manifest = $Archive.GetEntry($manifestName)
    if (!$manifest -or $manifest.Length -le 0 -or $manifest.Length -gt (32MB)) {
        throw 'Missing or invalid packaged Mars cache manifest.'
    }
    $reader = [IO.StreamReader]::new($manifest.Open())
    try { $index = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($index.body -cne 'mars' -or $index.format -cne 'unphased-mars-cache-v1' -or !$index.layers -or !$index.files) {
        throw 'Expected an exported Mars cache.'
    }
    $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    [void]$expected.Add($manifestName)
    foreach ($member in $index.files) {
        if ($member.path -cnotmatch '^[A-Za-z0-9._-]+\.(json|png|tiles)$' -or
            ($member.bytes -isnot [int] -and $member.bytes -isnot [long]) -or $member.bytes -lt 0 -or
            $member.sha256 -notmatch '^[0-9a-f]{64}$') {
            throw "Invalid packaged Mars cache member: $($member.path)"
        }
        $name = "$MarsPackagePrefix$($member.path)"
        if (!$expected.Add($name)) { throw "Duplicate Mars cache member: $name" }
        $entry = $Archive.GetEntry($name)
        if (!$entry -or $entry.Length -ne $member.bytes) { throw "Missing or truncated Mars cache file: $name" }
        $stream = $entry.Open()
        try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
        if ($hash -ne $member.sha256) { throw "Mars cache file failed verification: $name" }
    }
    if ($entries.Count -ne $expected.Count -or !$expected.SetEquals([string[]]$entries.FullName)) {
        throw 'Unexpected files in the packaged Mars cache.'
    }
    $entries
}

function Add-MarsPackageCache($Archive, [string]$CacheZip) {
    $source = [IO.Compression.ZipFile]::OpenRead($CacheZip)
    try {
        $entries = @(Get-VerifiedMarsCacheEntries $source)
        if ($source.Entries.Count -ne $entries.Count) { throw 'Unexpected files in the Mars cache export.' }
        foreach ($entry in $entries) {
            $inputStream = $entry.Open()
            try {
                $outputStream = $Archive.CreateEntry($entry.FullName, [IO.Compression.CompressionLevel]::Optimal).Open()
                try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
            } finally { $inputStream.Dispose() }
        }
    } finally { $source.Dispose() }
}
