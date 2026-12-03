# Kaguya native-resolution photo rollout

The Copernicus pilot used NASA Moon Trek imagery at about 21 m per sample. This first
native batch uses the JAXA DARTS Terrain Camera Ortho Map v2.0 photo product at
4096 pixels per degree, about 7.4 m per sample at the equator. These are monochrome
images with source lighting. [Pilot results](LUNAR-MIDLATITUDE-PHOTO-PILOT.md) · [JAXA product archive](https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/)

## Download or continue a batch

From the repository in PowerShell, run:

```powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1
```

The default batch covers **3–15°N, 27–15°W** around Copernicus. It requests 16 source
images, 288 MiB each, totaling **4.50 GiB**. It keeps the published `.img` and `.lbl`
files in `Documents\Lunar Atlas Source Archive\JAXA\Kaguya\TC-Ortho-v2.0` with the
original `lonNNN/data` hierarchy. SHA-256 files record the bytes received. Use
`-Archive 'D:\Lunar Sources\Kaguya'` to direct the download to another drive.

The process skips complete, validated images and checks their recorded SHA-256
on a rerun. JAXA’s endpoint returned `Accept-Ranges: none` for the tested IMG.
An interrupted image restarts from byte zero. Keep the computer awake and run
one download process per archive. Missing JAXA tiles are reported separately
from transfer errors.

- Use `-ListOnly` to print the URLs and estimate the remaining size without a
  network transfer.
- Use `-CheckOnly` to fetch the small detached labels and verify the image lengths
  from HTTP headers.
- Use `-ShowProgress` in an open PowerShell window to see each image's transfer
  speed, percentage and ETA. The Earth-facing queue also prints its total
  completed images and downloaded GB before each transfer.
- To queue another area, specify `-West -15 -East -3 -South -48 -North -36`, for
  example. That covers the Tycho region. Use east-positive longitude values and
  increased west-to-east bounds. The script rounds outward to the 3° source grid.

The whole 3° grid has up to 7,200 tile positions, or about **1.98 TiB** of raw
imagery before allowing for holes or generated caches. Use regional batches.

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

The 0.11.24.0 Beta extends **Base photo → Regional photos → Kaguya native ·
7.4 m/pixel** to the prepared archive tiles. It reuses the Copernicus cache
for those 16 products and opens additional files in the detailed viewport.
The photo blends to the existing WAC or NASA layer where the cache ends.
The atlas keeps the selected photo and uses the downloaded coverage on the next
detail render. At Fit it uses the standard overview and the original Copernicus
overview. Product files carry their own 128, 512 and 4,096 ppd levels and use
the same grayscale curve as Copernicus.

```powershell
$source = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
$overflow = 'D:/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'
$cache = Join-Path $env:LOCALAPPDATA 'Unphased/lunar-atlas/kaguya-native'
python tools/prepare-kaguya-copernicus.py --archive $source --archive $overflow --out $cache --all-downloaded
```

The batch takes a snapshot of complete IMG/LBL/SHA-256 sets at launch, verifies
the hashes for newly processed inputs and skips completed cache packages.
Rerun the same command after more originals finish. File names and geometry
follow the JAXA labels, including the zero-meridian wrap. The batch keeps a
300 GB free-space reserve. The per-product files live in the `kaguya-native`
subfolder of the Atlas cache root. To transfer these particular files, copy that
subfolder to the same location on a machine with 0.11.24.0 or later.
[JAXA original data](https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/) · [ISAS data policy](https://www.isas.jaxa.jp/en/researchers/data-policy/)
