[CmdletBinding(DefaultParameterSetName = 'OneSector')]
param(
    [Parameter(Mandatory, ParameterSetName = 'OneSector')]
    [ValidateSet('E300N3150','E300N0450','E300S3150','E300S0450','E300N1350',
                 'E300N2250','E300S1350','E300S2250','P900S0000')]
    [string]$Sector,
    [Parameter(Mandatory, ParameterSetName = 'Remaining')]
    [switch]$Remaining,
    [string]$Archive = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'),
    [switch]$CheckOnly,
    [switch]$ListOnly
)

$ErrorActionPreference = 'Stop'
$directory = 'https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/'
if ($CheckOnly -and $ListOnly) { throw 'Choose either -CheckOnly or -ListOnly.' }
$sectors = if ($Remaining) {
    'E300N3150','E300N0450','E300S3150','E300S0450','E300N1350',
    'E300N2250','E300S1350','E300S2250','P900S0000'
} else { $Sector.ToUpperInvariant() }

function Get-SectorFiles([string]$Code) {
    if ($Code -eq 'P900S0000') {
        @{ Id = 'WAC_EMP_643NM_P900S0000_304P'; Bytes = 1394200920 }
    } else {
        @{ Id = "WAC_EMP_643NM_${Code}_152P"; Bytes = 499101120 }
        @{ Id = "WAC_EMP_566NM_${Code}_152P"; Bytes = 499101120 }
        @{ Id = "WAC_EMP_415NM_${Code}_152P"; Bytes = 499101120 }
        @{ Id = "WAC_EMP_643NM_${Code}_304P"; Bytes = 1996295040 }
    }
}

function Assert-PdsProduct([string]$Path, [string]$Id, [long]$ExpectedBytes) {
    $header = New-Object byte[] 8192
    $stream = [IO.File]::OpenRead($Path)
    try { $stream.ReadExactly($header) }
    finally { $stream.Dispose() }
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
    $folder = if ($code -eq 'P900S0000') { Join-Path $Archive 'south-304' }
              else { Join-Path $Archive "equatorial/$code" }
    if (!$CheckOnly -and !$ListOnly) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }

    foreach ($file in (Get-SectorFiles $code)) {
        $name = $file.Id + '.IMG'
        $url = $directory + $name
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
                Write-Output "Already downloaded, skipping $name"
                $already++
                if (!$ListOnly) {
                    Write-Output "$name  $((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash)"
                }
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
                if ($length -gt 0) { Write-Host "Resuming $name at byte $length" }
                else { Write-Host "Downloading $name" }
                & curl.exe -fL --retry 2 --connect-timeout 30 --continue-at - --output $partial $url
                if ($LASTEXITCODE -ne 0) { throw "Transfer paused. Rerun the same command to resume." }
            }
            Assert-PdsFile $partial $file
            Move-Item -LiteralPath $partial -Destination $destination
            Write-Output "Downloaded $name  $((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash)"
            $finished++
        } catch {
            if (!$Remaining) { throw }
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
}
if ($failed) { throw "$failed file checks or transfers failed. See the warnings above." }
