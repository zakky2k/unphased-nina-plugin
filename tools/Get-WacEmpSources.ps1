[CmdletBinding(DefaultParameterSetName = 'OneSector')]
param(
    [Parameter(Mandatory, ParameterSetName = 'OneSector')]
    [ValidateSet('E300N3150','E300N0450','E300S3150','E300S0450','E300N1350',
                 'E300N2250','E300S1350','E300S2250','P900S0000')]
    [string]$Sector,
    [Parameter(Mandatory, ParameterSetName = 'Remaining')]
    [switch]$Remaining,
    [Parameter(Mandatory, ParameterSetName = 'All')]
    [switch]$All,
    [Parameter(ParameterSetName = 'All')]
    [switch]$ColourOnly,
    [string]$Archive = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'),
    [switch]$CheckOnly,
    [switch]$ListOnly,
    [switch]$LayoutOnly
)

$ErrorActionPreference = 'Stop'
$directory = 'https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/'
if (@($CheckOnly, $ListOnly, $LayoutOnly).Where({ $_ }).Count -gt 1) {
    throw 'Choose at most one of -CheckOnly, -ListOnly and -LayoutOnly.'
}
$Archive = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Archive)
$recipesPath = Join-Path $PSScriptRoot '../src/UnphasedNina/Features/atlas/LunarWacRecipes.json'
$recipes = Get-Content -LiteralPath $recipesPath -Raw | ConvertFrom-Json -AsHashtable
$sectors = if ($All -or $Remaining) {
    'E300N3150','E300N0450','E300S3150','E300S0450','E300N1350',
    'E300N2250','E300S1350','E300S2250','P900S0000'
    if ($All) { 'P900N0000' }
} else { $Sector.ToUpperInvariant() }

function Get-SectorFiles([string]$Code) {
    $polar = $Code.StartsWith('P')
    $hemisphere = if ($Code -eq 'P900N0000') { 'north' } else { 'south' }
    $wavelengths = 643, 566, 415, 643
    $indices = if ($ColourOnly) { 0..2 } elseif ($Code -eq 'P900S0000' -and !$All) { 3 } else { 0..3 }
    foreach ($index in $indices) {
        $pitch = if ($index -eq 3) { 304 } else { 152 }
        $folder = if ($polar) { "$hemisphere-$pitch" } else { "equatorial/$Code" }
        $size = if ($polar) {
            if ($pitch -eq 304) { 18669 } else { 9312 }
        } else { 90 * $pitch }
        $rows = if ($polar) { $size } else { 60 * $pitch }
        @{
            Id = 'WAC_EMP_{0}NM_{1}_{2}P' -f $wavelengths[$index], $Code, $pitch
            Bytes = [long]$size * ($rows + 1) * 4
            Folder = $folder
            Hash = $recipes[$Code].hashes[$index]
        }
    }
}

function Assert-PdsProduct([string]$Path, [string]$Id, [long]$ExpectedBytes) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try { $header = $reader.ReadBytes(8192) }
    finally { $reader.Dispose() }
    if ($header.Length -ne 8192) { throw "Incomplete PDS header for $Id." }
    $label = [Text.Encoding]::ASCII.GetString($header)
    $actualId = [regex]::Match($label, '(?m)^PRODUCT_ID\s*=\s*"?([A-Z0-9_]+)').Groups[1].Value
    $record = [regex]::Match($label, '(?m)^RECORD_BYTES\s*=\s*(\d+)').Groups[1].Value
    $rows = [regex]::Match($label, '(?m)^FILE_RECORDS\s*=\s*(\d+)').Groups[1].Value
    if ($actualId -cne $Id -or [long]$record * [long]$rows -ne $ExpectedBytes) {
        throw "Unexpected PDS label for $Id. Inspect '$Path' before retrying."
    }
}

function Assert-PdsFile([string]$Path, $File) {
    if ((Get-Item -LiteralPath $Path).Length -ne $File.Bytes) {
        throw "Unexpected byte count for '$Path'. Check the file before retrying."
    }
    Assert-PdsProduct $Path $File.Id $File.Bytes
}

if ($LayoutOnly) {
    $folders = $sectors | ForEach-Object { Get-SectorFiles $_ } | ForEach-Object { $_.Folder } | Sort-Object -Unique
    foreach ($folder in $folders) {
        [IO.Directory]::CreateDirectory((Join-Path $Archive $folder)) | Out-Null
    }
    Write-Output "Created $($folders.Count) product folders under $Archive"
    return
}

function Test-PdsDownload([string]$Url, $File) {
    $probe = [IO.Path]::GetTempFileName()
    try {
        $size = & curl.exe -fLsS --max-time 25 --max-filesize 8192 --range 0-8191 --write-out '%header{content-range}' --output $probe $Url
        if ($LASTEXITCODE -ne 0 -or $size -ne "bytes 0-8191/$($File.Bytes)") {
            throw "Could not verify the PDS header range for $($File.Id)."
        }
        Assert-PdsProduct $probe $File.Id $File.Bytes
    } finally {
        [IO.File]::Delete($probe)
    }
}

$already = 0
$finished = 0
$queued = 0
$failed = 0
[long]$bytesRemaining = 0
foreach ($code in $sectors) {
    foreach ($file in (Get-SectorFiles $code)) {
        $name = $file.Id + '.IMG'
        $url = $directory + $name
        $folder = Join-Path $Archive $file.Folder
        $destination = Join-Path $folder $name
        try {
            if ($CheckOnly) {
                Test-PdsDownload $url $file
                Write-Output "Verified $name ($($file.Bytes) bytes)"
                $finished++
                continue
            }
            if (Test-Path -LiteralPath $destination) {
                Assert-PdsFile $destination $file
                if (!$ListOnly -and (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $file.Hash) {
                    throw "SHA-256 mismatch for '$destination'. Move that file aside before retrying."
                }
                Write-Output "Already downloaded, skipping $name"
                $already++
                if (!$ListOnly) { Write-Output "$name  $($file.Hash)" }
                continue
            }
            $partial = $destination + '.part'
            [long]$length = if (Test-Path -LiteralPath $partial) { (Get-Item -LiteralPath $partial).Length } else { 0 }
            if ($length -gt $file.Bytes) { throw "Partial file is larger than expected: '$partial'." }
            if ($ListOnly) {
                $queued++
                $bytesRemaining += $file.Bytes - $length
                if ($length -eq 0) { Write-Output "Pending $name ($($file.Bytes) bytes)" }
                else { Write-Output "Partial $name ($length of $($file.Bytes) bytes)" }
                continue
            }
            if ($length -lt $file.Bytes) {
                [IO.Directory]::CreateDirectory($folder) | Out-Null
                if ($length -gt 0) { Write-Host "Resuming $name at byte $length" }
                else { Write-Host "Downloading $name" }
                & curl.exe -fL --retry 2 --connect-timeout 30 --continue-at - --output $partial $url
                if ($LASTEXITCODE -ne 0) { throw "Transfer paused. Rerun the same command to resume." }
            }
            Assert-PdsFile $partial $file
            if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $file.Hash) {
                throw "SHA-256 mismatch for '$partial'. Move that partial file aside before retrying."
            }
            Move-Item -LiteralPath $partial -Destination $destination
            Write-Output "Downloaded and verified $name"
            Write-Output "$name  $($file.Hash)"
            $finished++
        } catch {
            if (!$Remaining -and !$All) { throw }
            $failed++
            Write-Warning "$name - $($_.Exception.Message)"
        }
    }
}

if ($ListOnly) {
    Write-Output ("{0} already downloaded, {1} pending, {2:N2} GiB remaining." -f $already, $queued, ($bytesRemaining / 1GB))
} elseif ($CheckOnly) {
    Write-Output "$finished source headers verified."
} else {
    Write-Output "$already already downloaded, $finished completed."
    if ($All -and !$failed) { Write-Output "In N.I.N.A., choose Build full set from downloaded files and select $Archive" }
}
if ($failed) { throw "$failed file checks or transfers failed. See the warnings above." }
