# Download JAXA TC Ortho Map v2.0 data by region or in Earth-facing priority order.
[CmdletBinding(DefaultParameterSetName = 'Copernicus')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$West,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$East,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$South,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$North,
    [Parameter(Mandatory, ParameterSetName = 'NearSide')][switch]$NearSide,
    [Parameter(ParameterSetName = 'NearSide')][ValidateRange(0.001, 2)][double]$BudgetTB = 1,
    [Parameter(ParameterSetName = 'NearSide')][switch]$WaitForSpace,
    [Parameter(ParameterSetName = 'NearSide')][ValidateRange(0, 10000)][int]$ReserveGB = 0,
    [Parameter(ParameterSetName = 'NearSide')][string]$OverflowArchive,
    [string]$Archive = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'),
    [switch]$ShowProgress,
    [switch]$ListOnly,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$base = 'https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/'
$bytesPerImage = 2L * 12288 * 12288
$archive = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Archive)
$overflow = if ($OverflowArchive) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OverflowArchive) }
$reserve = $ReserveGB * 1000000000L
$destinations = @($archive)
if ($overflow) {
    if ([IO.Path]::GetPathRoot($overflow) -eq [IO.Path]::GetPathRoot($archive)) {
        throw 'The overflow archive must be on another drive.'
    }
    $destinations += $overflow
}

function Get-ArchiveRoom([string]$Destination) {
    $driveRoot = [IO.Path]::GetPathRoot($Destination)
    if ($driveRoot -like '\\*' -and !$reserve) { return [long]::MaxValue / 2 }
    return [Math]::Max(0L, [IO.DriveInfo]::new($driveRoot).AvailableFreeSpace - $reserve - 16MB)
}

function Get-SavedFolder($Tile) {
    foreach ($destination in $destinations) {
        $folder = Join-Path $destination $Tile.Volume
        $saved = Join-Path $folder ($Tile.Id + '.img')
        if ((Get-Item -LiteralPath $saved -ErrorAction SilentlyContinue).Length -eq $bytesPerImage) { return $folder }
    }
}
if ($ListOnly -and $CheckOnly) { throw 'Choose either -ListOnly or -CheckOnly.' }
if ($PSCmdlet.ParameterSetName -eq 'Copernicus') { $West = -27; $East = -15; $South = 3; $North = 15 }
if ($NearSide) { $West = -90; $East = 90; $South = -90; $North = 90 }
if (!([double]::IsFinite($West) -and [double]::IsFinite($East) -and [double]::IsFinite($South) -and [double]::IsFinite($North)) -or
    $West -lt -180 -or $East -gt 360 -or $East -le $West -or $East - $West -gt 360 -or
    $South -lt -90 -or $North -gt 90 -or $North -le $South) {
    throw 'Supply increasing east-positive longitude bounds within -180 to 360, spanning no more than 360 degrees, and latitude bounds within -90 to 90.'
}

function Format-Latitude([int]$Latitude) {
    if ($Latitude -lt 0) { return ('S{0:00}' -f -$Latitude) }
    return ('N{0:00}' -f $Latitude)
}

$firstColumn = [int](3 * [Math]::Floor($West / 3))
$lastLongitude = [Math]::Min($East, $firstColumn + 360)
$tiles = @(
    for ($x = $firstColumn; $x -lt $lastLongitude; $x += 3) {
        $lon = ($x + 360) % 360
        $volume = 'lon{0:000}/data' -f $lon
        for ($y = [int](3 * [Math]::Floor($South / 3)); $y -lt $North; $y += 3) {
            $id = 'TCO_MAP_02_{0}E{1:000}{2}E{3:000}SC' -f (Format-Latitude ($y + 3)), $lon, (Format-Latitude $y), ($lon + 3)
            $centreScore = [Math]::Cos(($x + 1.5) * [Math]::PI / 180) * [Math]::Cos(($y + 1.5) * [Math]::PI / 180)
            [pscustomobject]@{ Id = $id; Url = "$base$volume/$id"; Volume = $volume; Folder = Join-Path $archive $volume
                North = $y + 3; West = $lon; CentreScore = $centreScore }
        }
    }
)
if ($NearSide) { $tiles = @($tiles | Sort-Object -Property @{ Expression = 'CentreScore'; Descending = $true }, Id) }
$target = if ($NearSide) { [Math]::Min($tiles.Count, [int][Math]::Floor($BudgetTB * 1e12 / $bytesPerImage)) } else { $tiles.Count }

function Test-Label([string]$Text, $Tile) {
    $north = $Tile.North.ToString([Globalization.CultureInfo]::InvariantCulture)
    $west = $Tile.West.ToString([Globalization.CultureInfo]::InvariantCulture)
    $name = [regex]::Escape($Tile.Id + '.img')
    if ($Text -notmatch "(?m)^\^IMAGE\s*=\s*\(`"$name`",\s*1\s*<BYTES>\)" -or
        $Text -notmatch '(?m)^\s*MAP_PROJECTION_TYPE\s*=\s*"SIMPLE CYLINDRICAL"' -or
        $Text -notmatch '(?m)^\s*MAP_RESOLUTION\s*=\s*4096\.0+\s+<pixel/deg>' -or
        $Text -notmatch '(?m)^\s*LINES\s*=\s*12288\s*$' -or
        $Text -notmatch '(?m)^\s*LINE_SAMPLES\s*=\s*12288\s*$' -or
        $Text -notmatch '(?m)^\s*SAMPLE_BITS\s*=\s*16\s*$' -or
        $Text -notmatch '(?m)^\s*SAMPLE_TYPE\s*=\s*MSB_UNSIGNED_INTEGER\s*$' -or
        $Text -notmatch "(?m)^UPPER_LEFT_LATITUDE\s*=\s*$north\.0+\s+<deg>" -or
        $Text -notmatch "(?m)^UPPER_LEFT_LONGITUDE\s*=\s*$west\.0+\s+<deg>") {
        throw "Unexpected PDS label for $($Tile.Id)."
    }
}

$curlOptions = @('--silent', '--show-error', '--location', '--proto', '=https', '--proto-redir', '=https',
    '--connect-timeout', '20', '--speed-limit', '1024', '--speed-time', '90', '--retry', '3', '--retry-delay', '5')
$imageCurlOptions = if ($ShowProgress) { $curlOptions | Where-Object { $_ -ne '--silent' } } else { $curlOptions }
$pending = @($tiles.Where({ !(Get-SavedFolder $_) }))
$newSlots = [Math]::Max(0, $target - ($tiles.Count - $pending.Count))
$required = $newSlots * $bytesPerImage
if ($NearSide) {
    Write-Output ("Earth-facing archive target {0} images ({1:N3} TB total), ordered closest to the centre first." -f
        $target, ($target * $bytesPerImage / 1e12))
    if ($overflow) { Write-Output "Overflow archive $overflow, with a $ReserveGB GB reserve on each drive." }
    if ($ShowProgress) {
        Write-Output ("{0:N0}/{1:N0} images are already on disk. Existing files are checked against their recorded hashes." -f
            ($tiles.Count - $pending.Count), $target)
    }
}
Write-Output ("{0} tiles considered, {1} images to fetch at full size ({2:N2} GiB). Archive {3}" -f
    $tiles.Count, $newSlots, ($required / 1GB), $archive)
if ($ListOnly) {
    $listed = if ($NearSide) { $pending | Select-Object -First $newSlots } else { $tiles }
    $listed | ForEach-Object { Write-Output ($_.Url + '.img') }
    return
}
if (!$CheckOnly -and $newSlots -gt 0) {
    $reportedSpace = $false
    while (($destinations | ForEach-Object { [Math]::Floor((Get-ArchiveRoom $_) / $bytesPerImage) } | Measure-Object -Sum).Sum -lt $newSlots) {
        if (!$WaitForSpace) {
            throw 'There is insufficient free space for this batch. Use a smaller region or another archive drive.'
        }
        if (!$reportedSpace) {
            Write-Output ("Waiting for {0:N2} GiB available above the reserve before starting." -f ($required / 1GB))
            $reportedSpace = $true
        }
        Start-Sleep -Seconds 30
    }
}

$completed = 0
$missing = 0
$failed = 0
foreach ($tile in $tiles) {
    if ($CheckOnly -and $completed -ge $target) { break }
    $folder = $tile.Folder
    if (!$CheckOnly) {
        $saved = Get-SavedFolder $tile
        if ($saved) { $folder = $saved }
        elseif ($newSlots -eq 0) { continue }
        else {
            $destination = $destinations | Where-Object { (Get-ArchiveRoom $_) -ge $bytesPerImage } | Select-Object -First 1
            if (!$destination) { throw 'No archive drive has room for another image above the reserve. Rerun after freeing space.' }
            $folder = Join-Path $destination $tile.Volume
        }
    }
    $image = Join-Path $folder ($tile.Id + '.img')
    $label = Join-Path $folder ($tile.Id + '.lbl')
    $digestFile = Join-Path $folder ($tile.Id + '.sha256')
    try {
        if ($CheckOnly -or !(Test-Path -LiteralPath $label -PathType Leaf)) {
            $response = @(& curl.exe @curlOptions --max-time 40 --max-filesize 65536 --write-out "`n%{http_code}" ($tile.Url + '.lbl'))
            if ($LASTEXITCODE -ne 0) { throw 'Could not retrieve the label.' }
            if ($response[-1] -eq '404') {
                Write-Warning "$($tile.Id) is absent from the source archive."
                $missing++
                continue
            }
            if ($response[-1] -ne '200') { throw "Label request returned HTTP $($response[-1])." }
            $text = $response[0..($response.Count - 2)] -join "`r`n"
            Test-Label $text $tile
            if (!$CheckOnly) {
                [IO.Directory]::CreateDirectory($folder) | Out-Null
                # Preserve the exact published label byte for byte.
                $labelPartial = $label + '.part'
                & curl.exe @curlOptions --fail --max-time 40 --max-filesize 65536 --output $labelPartial ($tile.Url + '.lbl')
                if ($LASTEXITCODE -ne 0) { throw 'Could not save the label.' }
                Test-Label ([IO.File]::ReadAllText($labelPartial)) $tile
                Move-Item -LiteralPath $labelPartial -Destination $label
            }
        } else {
            Test-Label ([IO.File]::ReadAllText($label)) $tile
        }

        if ($CheckOnly) {
            $stat = & curl.exe @curlOptions --fail --head --max-time 40 --output NUL --write-out '%header{content-length}' ($tile.Url + '.img')
            if ($LASTEXITCODE -ne 0 -or $stat -ne "$bytesPerImage") { throw 'Unexpected published IMG size.' }
            Write-Output "Verified $($tile.Id) ($bytesPerImage bytes)"
        } else {
            if (!(Test-Path -LiteralPath $image -PathType Leaf)) {
                $partial = $image + '.part'
                if ((Get-Item -LiteralPath $partial -ErrorAction SilentlyContinue).Length -ne $bytesPerImage) {
                    Write-Output "Downloading $($tile.Id) ($bytesPerImage bytes) to $folder"
                    if ($ShowProgress -and $NearSide) {
                        $onDisk = $target - $newSlots
                        Write-Output ("Archive: {0:N0}/{1:N0} images ({2:P1}), {3:N2}/{4:N2} GB on disk." -f
                            $onDisk, $target, ($onDisk / $target), ($onDisk * $bytesPerImage / 1e9),
                            ($target * $bytesPerImage / 1e9))
                    }
                    # The archive advertises Accept-Ranges: none. Resume at the next complete IMG.
                    if ($NearSide) { Start-Sleep -Seconds 1 }
                    & curl.exe @imageCurlOptions --fail --max-time 1800 --max-filesize $bytesPerImage --output $partial ($tile.Url + '.img')
                    if ($LASTEXITCODE -ne 0) { throw 'Image transfer failed. Rerun the same batch to retry this IMG.' }
                }
                if ((Get-Item -LiteralPath $partial).Length -ne $bytesPerImage) { throw 'Unexpected downloaded IMG size.' }
                Move-Item -LiteralPath $partial -Destination $image
                $newSlots--
            } else {
                if ((Get-Item -LiteralPath $image).Length -ne $bytesPerImage) { throw "Unexpected size for '$image'. Move it aside before retrying." }
                if (!$ShowProgress) { Write-Output "Already downloaded, checking $($tile.Id)" }
            }
            $hash = (Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash
            if (Test-Path -LiteralPath $digestFile) {
                if (([IO.File]::ReadAllText($digestFile)).Trim() -ne $hash) { throw "SHA-256 mismatch for '$image'." }
            } else {
                [IO.File]::WriteAllText($digestFile + '.part', "$hash`r`n")
                Move-Item -LiteralPath ($digestFile + '.part') -Destination $digestFile
            }
            if (!$ShowProgress -or !$saved) { Write-Output "$($tile.Id) $hash" }
        }
        $completed++
    } catch {
        $failed++
        Write-Warning "$($tile.Id) - $($_.Exception.Message)"
    }
}
Write-Output "$completed verified, $missing absent from source, $failed failed."
if ($NearSide -and !$CheckOnly) {
    Write-Output ("Earth-facing archive target {0}/{1} full-size images." -f ($target - $newSlots), $target)
    if ($newSlots -gt 0 -and $failed -eq 0) { Write-Warning 'The Earth-facing source was exhausted before reaching the target.' }
}
if ($failed) { throw 'Rerun the same command to retry failed files.' }
