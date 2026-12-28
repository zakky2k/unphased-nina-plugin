# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Checkout,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][ValidateSet('Beta','Release')][string]$Channel,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-StrictMode -Version Latest
$plugin = (Resolve-Path -LiteralPath $Checkout).Path
$core = (Resolve-Path -LiteralPath "$plugin/../unphased-core").Path
$pin = ([xml](Get-Content "$plugin/UnphasedCore.pin" -Raw)).Project.PropertyGroup
if ((git -C $plugin rev-parse HEAD) -cne $Revision -or (git -C $core rev-parse HEAD) -cne $pin.UnphasedCoreCommit) {
    throw 'Source revisions do not match the release.'
}
& "$plugin/build/Verify-ReleaseArtifacts.ps1" -Directory $Directory -Tag $Tag -SourceCommit $Revision -Channel $Channel
$base = "UnphasedNina.$($Tag.Substring(1))"
$stage = "$plugin/artifacts/stage/Release"
$renderer = "$plugin/artifacts/native-orrery/renderer"
$symbols = "$core/src/UnphasedCore/bin/Release/net8.0/UnphasedCore.pdb"

# The production restore uses a different cache from locked qualification.
# Match its actual dependency graph against the same trusted inputs.
$lock = Get-Content "$plugin/build/qualification/packages.lock.json" -Raw | ConvertFrom-Json -AsHashtable
if ($lock.dependencies.Count -ne 1) { throw 'Review the dependency baseline for multiple target frameworks.' }
$expected = @{}
foreach ($group in $lock.dependencies.Values) {
    foreach ($pair in $group.GetEnumerator()) {
        $expected.Add("$($pair.Key)/$($pair.Value.resolved)", $pair.Value.contentHash)
    }
}
$feed = "$plugin/.unphased-feed/Unphased.Core.$($pin.UnphasedCoreVersion).nupkg"
$coreHash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($feed)))
$expected.Add("Unphased.Core/$($pin.UnphasedCoreVersion)", $coreHash)
$restore = Get-Content "$plugin/src/UnphasedNina/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
if ($restore.libraries.Count -ne $expected.Count) { throw 'Unexpected production dependency count.' }
foreach ($library in $restore.libraries.GetEnumerator()) {
    if (!$expected.ContainsKey($library.Key) -or $library.Value.sha512 -cne $expected[$library.Key]) {
        throw "Production dependency mismatch for $($library.Key)."
    }
}

# Bind every shipped file except the generated URL notice (checked above)
# to the actual build inputs, including the native bridge and licence texts.
$payload = [ordered]@{}
$zip = [IO.Compression.ZipFile]::OpenRead("$Directory/$base.zip")
try {
    foreach ($line in Get-Content "$plugin/artifacts/package-files.txt") {
        $path, $name = $line.Split('|')
        $entry = $zip.GetEntry($name)
        if (!$entry -or $payload.Contains($name)) { throw "Missing or duplicate package input $name." }
        $stream = $entry.Open()
        try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($hash -ne (Get-FileHash -LiteralPath $path).Hash) { throw "Package input mismatch for $name." }
        if ($hash -ne (Get-FileHash -LiteralPath "$stage/$name").Hash) { throw "Stage mismatch for $name." }
        $payload.Add($name, $hash)
    }
    if ($payload.Count + 1 -ne $zip.Entries.Count) { throw 'Unexpected base package contents.' }
} finally { $zip.Dispose() }
$notices = Get-Content "$renderer/NOTICES.txt" -Raw
foreach ($component in 'SkiaSharp','ClearScript','Newtonsoft.Json','V8','wgpu','MPL-2.0','MIT') {
    if (!$notices.Contains($component)) { throw "Missing renderer notice for $component." }
}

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
            $sharedUrl = "https://raw.githubusercontent.com/zakky2k/unphased-core/$($pin.UnphasedCoreCommit)/*"
            if ($links.Count -ne 1 -or $links[0].documents.Count -ne (1 + [int]$hasShared) -or
                $links[0].documents['/_/*'] -cne $url -or
                ($hasShared -and $links[0].documents['/_1/*'] -cne $sharedUrl)) {
                throw "Unexpected SourceLink mapping for $Dll."
            }
            $count = $sharedCount = 0
            foreach ($handle in $reader.Documents) {
                $doc = $reader.GetDocument($handle)
                $path = $reader.GetString($doc.Name)
                $shared = $hasShared -and $path.StartsWith('/_1/src/AtlasShared/', [StringComparison]::Ordinal)
                if ((!$shared -and !$path.StartsWith('/_/')) -or $path -match '[:\\]|/\.\./') { throw "Nonportable document in $Dll." }
                if (!$shared -and $path -match '/obj/') { continue }
                if ($shared) {
                    $document = Join-Path $core $path.Substring(4)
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

$identities = @(
    Test-Symbols "$stage/UnphasedNina.dll" "$stage/UnphasedNina.pdb" $plugin 'unphased-nina-plugin' $Revision
    Test-Symbols "$stage/UnphasedCore.dll" $symbols $core 'unphased-core' $pin.UnphasedCoreCommit
    Test-Symbols "$renderer/Unphased.Orrery.dll" "$renderer/Unphased.Orrery.pdb" $core 'unphased-core' $pin.UnphasedCoreCommit
)
# Preserve the two external PDBs alongside the record for independent review.
# The plugin PDB is already in the installer.
$symbolDir = New-Item -ItemType Directory -Force -Path "$Directory/symbols"
Copy-Item -LiteralPath $symbols,"$renderer/Unphased.Orrery.pdb" -Destination $symbolDir.FullName
$assets = [ordered]@{}
. "$PSScriptRoot/Release-Settings.ps1"
$settings = Get-ReleaseSettings -Tag $Tag -Channel $Channel
if ([IO.File]::ReadAllText("$Directory/$base-notes.md") -cne (Get-ReleaseNotes $settings)) {
    throw 'Release notes differ from the tagged source.'
}
foreach ($name in Get-ReleaseAssetNames $settings.Version) {
    $assets[$name] = (Get-FileHash -LiteralPath "$Directory/$name").Hash
}
[ordered]@{
    Tag = $Tag; Channel = $Channel; PluginCommit = $Revision
    CoreCommit = $pin.UnphasedCoreCommit; CoreVersion = $pin.UnphasedCoreVersion
    CorePackageSHA512 = $coreHash; DependencyCount = $expected.Count
    Attempt = $env:GITHUB_RUN_ATTEMPT
    Event = $env:GITHUB_EVENT_NAME; Run = $env:GITHUB_RUN_ID; Ref = $env:GITHUB_REF
    AssetsSHA256 = $assets; BuildInputsSHA256 = $payload; Symbols = $identities
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$Directory/$base.provenance.json" -Encoding utf8
Write-Host "Verified package inputs and debug identities for $Tag ($Channel) at $Revision."
