# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# The reviewed inventory lives outside the input ZIP. Never trust a ZIP's own file list.
function Get-MediumManifest {
    $spec = Get-Content -Raw -LiteralPath "$PSScriptRoot/Lunar-Medium.json" | ConvertFrom-Json -AsHashtable
    if ($spec.version -ne 1 -or $spec.profile -cne 'Medium' -or
        $spec.source -cnotmatch '^https://github\.com/zakky2k/unphased-plugin-caches/releases/download/[\w.-]+/[\w.-]+\.zip$' -or
        $spec.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $spec.files.Count -ne 9) {
        throw 'Invalid Medium source or inventory.'
    }
    foreach ($name in $spec.files.Keys) {
        $file = $spec.files[$name]
        if ($name -cnotmatch '^[a-z0-9-]+\.(json|txt|jpg|zlib)$' -or
            $file.bytes -le 0 -or $file.sha256 -cnotmatch '^[a-f0-9]{64}$') {
            throw "Invalid Medium member $name."
        }
    }
    return $spec
}

function Add-MediumCache($Archive) {
    $spec = Get-MediumManifest
    $path = $env:UNPHASED_MEDIUM_ARCHIVE
    if (!$path) {
        $folder = New-Item -ItemType Directory -Force -Path "$PSScriptRoot/../artifacts/inputs"
        $path = Join-Path $folder.FullName "$($spec.sha256).zip"
        if (!(Test-Path -LiteralPath $path)) {
            $tmp = "$path.$([guid]::NewGuid()).tmp"
            try {
                Invoke-WebRequest -Uri $spec.source -OutFile $tmp
                if ((Get-FileHash -LiteralPath $tmp).Hash -ne $spec.sha256) { throw 'Medium download checksum mismatch.' }
                [IO.File]::Move($tmp, $path)
            } finally { [IO.File]::Delete($tmp) }
        }
    }
    $stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $path).Path)
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne $spec.sha256) { throw 'Medium archive checksum mismatch.' }
        $stream.Position = 0
        $source = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        try {
            foreach ($name in $spec.files.Keys) {
                $member = $source.GetEntry("lunar-atlas/$name")
                if (!$member -or $member.Length -ne $spec.files[$name].bytes) { throw "Invalid Medium input $name." }
                $entry = $Archive.CreateEntry("atlas-cache/$name", [IO.Compression.CompressionLevel]::NoCompression)
                $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
                $src = $member.Open()
                try {
                    $dest = $entry.Open()
                    try { $src.CopyTo($dest) } finally { $dest.Dispose() }
                } finally { $src.Dispose() }
            }
        } finally { $source.Dispose() }
    } finally { $stream.Dispose() }
}

# Check the complete, case-sensitive inventory before looking up any entry by name.
function Test-ReleaseInventory($Archive, [string[]]$BaseFiles, [ValidateSet('Base','Medium')]$Profile) {
    $expected = @($BaseFiles)
    $hashes = [ordered]@{}
    if ($Profile -eq 'Medium') {
        $spec = Get-MediumManifest
        $expected += @($spec.files.Keys | ForEach-Object { "atlas-cache/$_" })
    }
    $actual = @($Archive.Entries | ForEach-Object { $_.FullName })
    if ($actual.Count -ne $expected.Count -or (Compare-Object $expected $actual -CaseSensitive)) {
        throw "Unexpected $Profile package inventory."
    }
    if ($Profile -eq 'Medium') {
        foreach ($name in $spec.files.Keys) {
            $entry = $Archive.GetEntry("atlas-cache/$name")
            $file = $spec.files[$name]
            if (!$entry -or $entry.Length -ne $file.bytes) { throw "Medium cache length mismatch for $name." }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
            if ($hash -ne $file.sha256) { throw "Medium cache checksum mismatch for $name." }
            $hashes.Add($entry.FullName, $hash)
        }
    }
    return $hashes
}
