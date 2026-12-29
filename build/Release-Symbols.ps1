# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
function Test-Symbols($Dll, $Pdb, $Root, $Repo, $Commit) {
    $assembly = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($Dll))
    try {
        $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream([IO.File]::OpenRead($Pdb))
        try {
            $reader = $provider.GetMetadataReader()
            $id = [System.Reflection.Metadata.BlobContentId]::new($reader.DebugMetadataHeader.Id)
            $entries = @($assembly.ReadDebugDirectory() | Where-Object Type -eq CodeView)
            if ($entries.Count -ne 1) { throw "Missing unique CodeView for $Dll." }
            $cv = $assembly.ReadCodeViewDebugDirectoryData($entries[0])
            if ($cv.Guid -ne $id.Guid -or $entries[0].Stamp -ne $id.Stamp -or !$cv.Path.StartsWith('/_/src/')) {
                throw "Mismatched or nonportable debug identity for $Dll."
            }
            $links = @(foreach ($handle in $reader.CustomDebugInformation) {
                $item = $reader.GetCustomDebugInformation($handle)
                if ($reader.GetGuid($item.Kind) -eq 'CC110556-A091-4D38-9FEC-25AB9A351A6A') {
                    [Text.Encoding]::UTF8.GetString($reader.GetBlobBytes($item.Value)) | ConvertFrom-Json -AsHashtable
                }
            })
            $url = "https://raw.githubusercontent.com/zakky2k/$Repo/$Commit/*"
            $hasShared = $Repo -ceq 'unphased-nina-plugin'
            if ($links.Count -ne 1 -or $links[0].documents.Count -ne (1 + [int]$hasShared) -or
                $links[0].documents['/_/*'] -cne $url) {
                throw "Unexpected SourceLink mapping for $Dll."
            }
            if ($hasShared) { $prefix = Get-SharedSourcePrefix $links[0].documents $pin.UnphasedCoreCommit }
            $count = $sharedCount = 0
            foreach ($handle in $reader.Documents) {
                $doc = $reader.GetDocument($handle)
                $path = $reader.GetString($doc.Name)
                $shared = $hasShared -and $path.StartsWith(($prefix + "src/AtlasShared/"), [StringComparison]::Ordinal)
                if ((!$shared -and !$path.StartsWith('/_/')) -or $path -match '[:\\]|/\.\./') { throw "Nonportable document in $Dll." }
                if (!$shared -and $path -match '/obj/') { continue }
                if ($shared) {
                    $document = Join-Path $core $path.Substring($prefix.Length)
                    $sharedCount++
                } else {
                    $document = Join-Path $Root $path.Substring(3)
                }
                $hash = [Convert]::ToHexString($reader.GetBlobBytes($doc.Hash))
                if ((Get-FileHash -LiteralPath $document).Hash -ne $hash) {
                    throw "Source checksum mismatch for $path."
                }
                $count++
            }
            if ($count -eq $sharedCount -or ($hasShared -and !$sharedCount)) { throw "Missing authored documents for $Dll." }
            [ordered]@{ Assembly = (Split-Path $Dll -Leaf); PdbSHA256 = (Get-FileHash $Pdb).Hash
                SourceLink = $url; VerifiedDocuments = $count; SharedCoreDocuments = $sharedCount }
        } finally { $provider.Dispose() }
    } finally { $assembly.Dispose() }
}
