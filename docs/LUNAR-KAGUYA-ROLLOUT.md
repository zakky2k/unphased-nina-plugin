# Kaguya native-resolution photo rollout

The Copernicus pilot used NASA Moon Trek imagery at about 21 m per sample. This first
native batch uses the JAXA DARTS Terrain Camera Ortho Map v2.0 photo product at
4096 pixels per degree, about 7.4 m per sample at the equator. These are monochrome
images with source lighting. [Pilot results](LUNAR-MIDLATITUDE-PHOTO-PILOT.md) · [JAXA product archive](https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/)

## Download or continue a batch

Open the [archive viewer](../tools/ARCHIVE-DOWNLOADER.md) and choose
**Downloads → Kaguya originals** to manage Kaguya with the rest of the archive.
The viewer starts with Earth-facing mid-latitudes, both poles, then the far side.
For bounds or a fixed batch size, use the PowerShell command from the repository.

```powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1
```

The default batch covers **3–15°N, 27–15°W** around Copernicus. It requests 16 source
images, 288 MiB each, totaling **4.50 GiB**. It keeps the published `.img` and `.lbl`
files in `Documents\Lunar Atlas Source Archive\JAXA\Kaguya\TC-Ortho-v2.0` with the
original `lonNNN/data` hierarchy. SHA-256 files record the bytes received. Use
`-Archive 'D:\Lunar Sources\Kaguya'` to direct the download to another drive.

The command and viewer share the same transfer engine. Saved products remain
available when a download stops. A rerun of the command checks the recorded
SHA-256 of complete files. The engine requests the remainder of an interrupted
image using an HTTP byte range. JAXA returned `Accept-Ranges: none` for the tested
image, so an interrupted image can restart from byte zero. Missing JAXA tiles
have a separate count.

- Use `-ListOnly` to print the URLs and estimate the remaining size without a
  network transfer.
- Use `-CheckOnly` to fetch the small detached labels and verify the image lengths
  from HTTP headers.
- Use `-ShowProgress` in PowerShell to see the file name and bytes transferred.
- To queue another area, specify `-West -15 -East -3 -South -48 -North -36`, for
  example. That covers the Tycho region. Use east-positive longitude values and
  increased west-to-east bounds. The script rounds outward to the 3° source grid.

The whole 3° grid has up to 7,200 tile positions, or about **1.98 TiB** of raw
imagery before allowing for holes or generated caches. Use regional batches.

### View the download archive

The [Lunar Atlas archive viewer](LUNAR-ATLAS-SOURCE-ARCHIVE.md#open-the-archive-viewer)
includes the Kaguya download globe. Select a Kaguya footprint to see its product
ID, coordinates, and a sample from the original IMG. A source product appears
once its full-size image, detached label, and recorded SHA-256 are on disk. The
viewer shows existing PowerShell transfers as active until they exit.

### Earth-facing bulk queue

```powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1 -NearSide -BudgetTB 1 -WaitForSpace -ReserveGB 300 -OverflowArchive 'D:/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
```

This queues the nominal Earth-facing hemisphere from 90°W through 90°E. It orders
the 3° tiles by angular distance from the centre of that hemisphere and stays
within it if a source tile is missing. The 1 TB budget is decimal and targets
3,311 complete images (999,888,519,168 bytes), including images already in the
archive. The full nominal Earth-facing grid would contain up to 3,600 images.
Use `-ListOnly` to preview the queue without transfers.

`-WaitForSpace` rechecks available room every 30 seconds. The bulk job uses the
primary archive first and switches to the overflow archive when the primary
can no longer fit the next tile above the specified reserve. `-ReserveGB 300`
reserves 300 decimal GB on each drive. Validated images already on either drive
count toward the same budget.

The local PowerShell queue waits for the Copernicus batch to exit before
starting the bulk job. Track it in
`artifacts/kaguya-download/near-side-reserve-20261203-012903.log`. After the
Copernicus batch verified all 16 images, the bulk queue was moved to a visible
PowerShell window with `-ShowProgress`. Its status transcript is
`artifacts/kaguya-download/near-side-visible-20261203-080523.log`. The process
uses the local internet connection and can run while Codex is closed.

## From originals to offline Atlas tiles

### Copernicus native cache

The local 0.11.23.0 Beta adds **Copernicus Kaguya native · 7.4 m/pixel** under
**Base photo → Copernicus regional photos (test)**. Choose **Import local cache…**
and select the prepared `.tiles` if another installation needs the cache. Use
**Centre on Copernicus** and set the Atlas to **2026-01-29 10:00 UTC** for the
comparison. Set **Shadow intensity** to **0%** to inspect the source photo.
The source keeps residual lighting. WAC or NASA covers ground outside the
regional photo. The existing 21 m Moon Trek pilot is another selectable photo.

The 16 PDS originals cover 3–15°N, 27–15°W, joined into a 49,152 × 49,152
grid at 4,096 ppd. The source post is at the reported upper-left coordinate.
The decoder checks both edges at 1/4,096° spacing, reads big-endian unsigned
16-bit data, compares byte-addressed sample reads, and verifies every original
against its archived SHA-256. A single grayscale curve uses black and white
points of 204 and 1,482 DN and a logarithmic shoulder to retain bright crater
detail. Values 1 and 32767 represent saturation
and preserve their dark and bright appearance. Dummy samples fall back through
the Atlas's normal photo layers. All 2,415,919,104 samples in this region were valid.

There are 9,216 native tiles, 144 tiles at 512 ppd, and a 128 ppd overview.
The lower levels average valid samples and keep a mask. They reduce image decode
work as the viewport widens. The native package is 1,112,361,124 bytes and retains
the product IDs, source URLs, label and image hashes, tone and geometry in
`manifest.json`. The plugin verifies file, ZIP directory and PNG geometry limits
for this product and checks the package before it replaces an installed cache.

Six Moon Trek comparison windows had signed gradient correlations of 0.85–0.90
after a relative shift. The best native sample positions were 0.75–0.79 columns
and 1.20–1.25 rows earlier on the 21 m reference grid. This compares two
derivatives of the same imagery. WAC was an independent but weaker control
with peak correlations of 0.30–0.35. The cache keeps JAXA's published geometry.
Across the 24 internal boundaries, the median and maximum one-post brightness
jump were 0.99× and 1.07× the jumps immediately beside the boundary.
The local measurements are in `artifacts/kaguya-copernicus-native/registration-and-seams.json`.
The fixed-view Atlas replay uses both wider levels and the native level. The
comparison image at 19,200% is
`artifacts/kaguya-copernicus-native/copernicus-19200-comparison.png`.

### Rebuild and replay

With Python, NumPy and Pillow, run from the repository. Add another `--archive`
argument if any of the original tiles are on the overflow drive.

```powershell
$source = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
python tools/prepare-kaguya-copernicus.py --archive $source --out artifacts/kaguya-copernicus-native/prepare-example/copernicus-kaguya-native.tiles
```

Choose a fresh output folder for a rebuild. The output folder also receives a
JSON record with the cache digest. For the replay, place the 21 m Moon Trek
`.tiles` and `.json` from the existing pilot alongside the native pair, plus
the installed `wac-emp-e300n3150-304-installed.tiles`.

```powershell
$env:UNPHASED_LUNAR_BENCH_OVERLAYS = (Resolve-Path 'artifacts/kaguya-copernicus-native/prepared').Path
$env:UNPHASED_LUNAR_BENCH_PLAN = (Resolve-Path 'tests/UnphasedNina.Tests/Features/atlas/lunar-kaguya-native-copernicus-plan.json').Path
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $PWD ('artifacts/kaguya-copernicus-native/run-' + (Get-Date -Format yyyyMMdd-HHmmss))
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark|FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarPolarPhotoTests.ImportsNativeKaguyaWithOverviewAndNativeSamples'
```

### Cache all downloaded products

Run the converter from the repository after a batch of downloads completes.
It can run while the download queue continues. The batch takes a snapshot of
complete `.img`, `.lbl` and `.sha256` sets at launch and reuses the 16-product
Copernicus cache. Build and import that cache first on a new installation.
Each other product is written to its own `.tiles` package in the Atlas cache.
Rerunning the command picks up products that finished after the snapshot and
skips packages already present.

```powershell
$source = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
$overflow = 'D:/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
$atlas = Join-Path $env:LOCALAPPDATA 'Unphased/lunar-atlas'
$cache = Join-Path $atlas 'kaguya-native'
python tools/prepare-kaguya-copernicus.py --archive $source --archive $overflow --out $cache --all-downloaded
```

1. **Verify and register.** The converter validates the downloaded image's
   SHA-256, byte length, PDS product ID and sample encoding. It checks all four
   corners at the published 1/4,096° post spacing and uses JAXA's east-positive,
   planetocentric coordinates and zero rotation. The first pixel centre is at
   the upper-left coordinate in the label. Atlas wraps longitude when locating
   neighboring products across 0°.
2. **Convert and build the pyramid.** The converter reads the big-endian
   16-bit samples and applies the same grayscale curve to every product,
   with black at 204 DN, white at 1,482 DN and a logarithmic shoulder. The
   native 4,096 ppd level uses 512 × 512 PNG tiles. The 512 ppd and 128 ppd
   levels average valid samples and carry coverage masks. Dummy pixels are
   masked so the renderer can use imagery underneath them.
3. **Publish the cache.** Each package records its geometry, tone curve,
   source URLs and source hashes in `manifest.json`. The converter writes a
   `.part` file first, then renames it to `.tiles` after the archive closes and
   passes the size check. It keeps a 300 GB free-space reserve. Check the
   final `Cached … products; 0 errors` line. The separate product count
   excludes the 16 originals packed into the Copernicus cache.

### Normalize brightness to NASA 27k

After the converter succeeds, refresh the brightness profile from the installed
NASA 2025 27k, WAC_EMP and Kaguya caches. Run this again after adding or replacing
any of those sources. The 0.11.26.3 Atlas uses this calibration with the NASA
2025 27k base photo.

```powershell
python tools/prepare-lunar-photometry.py --cache $atlas
```

The script uses the NASA preview with the Atlas exposure curve as the master.
On a 3° grid it compares matching lunar coordinates in the two incoming layers,
using the highest-resolution installed WAC sector available at each sample and
Kaguya's masked 128 ppd overviews. Each grid point takes the median difference
from up to 25 samples with at least nine valid pairs. It reports the median
absolute brightness error on up to 16 separate check positions per grid point before
and after correction. The signed offsets are written to `photo-tone-27k.bin`
in the Atlas cache root, tied to the reference file's size and modification time.
The renderer interpolates valid offsets across grid cells and applies them to
the broad brightness band, preserving fine terrain contrast and source shadows.

### Photo blend in Atlas

Select **Display mode → Photo** and the **NASA 2025 27k** base photo. Enable
**Base photo → WAC_EMP sector photos → Use installed WAC sectors** and select
**Base photo → Regional photos → Kaguya native · 7.4 m/pixel**.
The next detail render discovers the installed products. CPU and
GPU rendering use the same blend and select the Kaguya resolution for the
projected size of the viewport pixels. Valid adjacent Kaguya products meet at
their shared boundary. At the edge of coverage, the last 0.02° of Kaguya fades
into WAC and NASA. Masked gaps also fall through to those layers.

| Zoom | Blend in valid coverage |
| --- | --- |
| Up to 550% | The NASA base supplies the image. |
| 550–1200% | The Detail slider brings in Kaguya local contrast. WAC fades in from 865% to 1200%. |
| 1200–2000% | Kaguya progressively takes over fine detail, with calibrated WAC and NASA supplying broad brightness. |
| 2000–3000% | Kaguya's calibrated brightness fades in as it takes over the fine detail. |
| 3000% and deeper | Fully covered pixels use Kaguya brightness and detail. NASA supplies broad colour at the selected Colour setting. |

The sliders work on the next redraw. Atlas saves the chosen values in the
plugin settings. The table shows the initial defaults.

| Slider | Default | Effect |
| --- | ---: | --- |
| Colour passthrough | 100% | Carries NASA colour through WAC, using broad NASA colour as Kaguya takes over. |
| Luminosity passthrough | 35% | Trims the calibrated WAC broad brightness toward NASA. Fully covered Kaguya uses its own calibrated brightness at 3000% and deeper. |
| Detail passthrough | 45% | Sets the strength of the early Kaguya texture at wider zooms. The automatic detail transition still reaches full strength by 3000% at every slider position. |

The blend happens at render time. The prepared packages and the brightness
profile supply the inputs for both the live viewer and print rendering.

[JAXA original data](https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/) · [ISAS data policy](https://www.isas.jaxa.jp/en/researchers/data-policy/)
