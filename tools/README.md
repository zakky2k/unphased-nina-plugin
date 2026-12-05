# Repository tools

Run the PowerShell examples from the repository root. The [archive](../docs/LUNAR-ATLAS-SOURCE-ARCHIVE.md) holds the original downloads. The Atlas cache holds the prepared files that the plugin reads. Use `artifacts/` for local experiments and benchmark output.

| Task | Guide |
| --- | --- |
| See which maps and overlays are on disk | [Archive viewer](#archive-viewer) |
| Acquire or check original map products | [Source downloads](#source-downloads) |
| Prepare imagery and update the viewer cache | [Photo cache preparation](#photo-cache-preparation) |
| Measure WAC_EMP registration | [WAC_EMP registration checks](#wac_emp-registration-checks) |
| Compare blends, shadow costs, or machines | [Blend harness](#blend-harness) and [render benchmark](#render-benchmark) |
| Rebuild bundled assets or inspect the plugin | [Bundled assets](#bundled-assets) and [developer diagnostics](#developer-diagnostics) |

## Setup

- Use Python 3.11 or later for the Python commands and Python 3.12 or later for the compact bundle builder. The viewer, benchmark runner, and vector map tool use the Python standard library. The Python image tools use Pillow, and the cache builders and registration tools also use NumPy. Install the image dependencies with `python -m pip install numpy Pillow`.
- Use PowerShell 7 and `curl.exe` on Windows for archive downloads.
- Use the SDK pinned by [global.json](../global.json) for the .NET tools. The render benchmark also needs the .NET 8 Desktop Runtime and an interactive Windows session for the WPF presentation workload.

These variables are used in the examples. Change them if the archive or cache is on another drive.

~~~powershell
$archive = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive'
$kaguya = Join-Path $archive 'JAXA/Kaguya/TC-Ortho-v2.0'
$wac = Join-Path $archive 'LROC/WAC_EMP'
$atlas = Join-Path $env:LOCALAPPDATA 'Unphased/lunar-atlas'
~~~

## Archive viewer

Double-click [open-lunar-atlas-archive.cmd](open-lunar-atlas-archive.cmd) on Windows or run [view-lunar-archive.py](view-lunar-archive.py). The launcher opens the local viewer at `http://127.0.0.1:43721/`. Keep it running while using **Refresh**.

~~~powershell
python tools/view-lunar-archive.py
python tools/view-lunar-archive.py --archive $archive --archive 'D:/Lunar Atlas Source Archive'
~~~

- **Archive folder** shows the scan path. Enter a different root and click **Apply** to save it. The default is `Documents/Lunar Atlas Source Archive` and includes the D: overflow archive when present. Repeat `--archive` to specify several roots for a launch.
- **Refresh** rescans the archive. Toggle the coverage for each map or overlay, rotate the NASA 2025 photographic globe, and click a region to inspect its products. **Include installed Atlas caches** adds the plugin's prepared tiles to the inventory.
- Use `--no-browser` to print the local address or `--port 0` to select an available loopback port. Viewer preferences are kept in `%LOCALAPPDATA%/Unphased/lunar-archive-viewer.json`.

[view-kaguya-archive.py](view-kaguya-archive.py) is the compatibility launcher and accepts the same options. [kaguya-archive.html](kaguya-archive.html) supplies the page, [lunar-archive.js](lunar-archive.js) supplies the globe controls, and [lunar-archive-basemap.js](lunar-archive-basemap.js) carries the bundled NASA texture. Opening the HTML directly shows the globe and a link to the live viewer. Use the launcher for local archive scanning.

[lunar_archive.py](lunar_archive.py) maps recognized archive and cache files to their display footprints. [kaguya_archive.py](kaguya_archive.py) is the inventory helper shared with the Kaguya converter. It recognizes 3° product IDs and counts an original once it has the expected image size, label, and recorded hash. [Archive viewer runbook](../docs/LUNAR-ATLAS-SOURCE-ARCHIVE.md#open-the-archive-viewer)

## Source downloads

### Kaguya TC Ortho Map v2.0

[Get-KaguyaSources.ps1](Get-KaguyaSources.ps1) downloads to `$kaguya` by default. It records the PDS label and SHA-256 alongside each 302 MB image in `lonNNN/data/`. The default selection is the 16 Copernicus products.

~~~powershell
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1 -ListOnly
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1 -Archive $kaguya -West -27 -East -15 -South 3 -North 15 -ShowProgress
pwsh -NoProfile -File tools/Get-KaguyaSources.ps1 -NearSide -BudgetTB 1 -ListOnly
~~~

- Use all four bounds for a region. Use increasing east-positive longitude bounds within −180° to 360° and latitude bounds within ±90°. The script picks the 3° products intersecting the requested window.
- `-NearSide` queues the Earth-facing products closest to the centre first. `-BudgetTB` defaults to 1 decimal TB. `-OverflowArchive` takes a second Kaguya product folder on a different drive. `-ReserveGB` sets the free space to retain on each drive, and `-WaitForSpace` waits for enough room for the planned batch.
- `-ListOnly` checks local inventory and lists URLs offline. `-CheckOnly` contacts JAXA for product labels and image lengths. `-ShowProgress` displays the active transfer. Rerunning the same selection validates completed files and retries pending images from the start of each incomplete product.

See the [download and cache runbook](../docs/LUNAR-KAGUYA-ROLLOUT.md#download-or-continue-a-batch) before starting a large batch.

### LROC WAC_EMP

[Get-WacEmpSources.ps1](Get-WacEmpSources.ps1) downloads to `$wac` by default and checks PDS IDs, file sizes, and the hashes in [LunarWacRecipes.json](../src/UnphasedNina/Features/atlas/LunarWacRecipes.json). Original `.IMG` files land in `equatorial/<sector>/` or the appropriate `north-152`, `north-304`, `south-152`, and `south-304` folder. Transfers can resume a partial file.

~~~powershell
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Sector E300N3150 -ListOnly
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -All -Archive $wac
~~~

- `-Sector` takes one of `E300N3150`, `E300N0450`, `E300N1350`, `E300N2250`, `E300S3150`, `E300S0450`, `E300S1350`, `E300S2250`, or `P900S0000`. Each equatorial sector has three 152 pixels-per-degree colour bands and one 304 ppd red detail band. The single-sector south-polar selection fetches the 304 ppd red band.
- `-All` selects all eight sectors and both caps. Add `-ColourOnly` to select the three 152 ppd bands for each. `-Remaining` selects the eight equatorial sectors and the south 304 ppd red band.
- `-ListOnly` checks existing local headers and sizes and lists pending URLs. `-CheckOnly` verifies a small range of each remote PDS header. `-LayoutOnly` creates the selected product folders.

[WAC_EMP full-coverage workflow](../docs/LUNAR-WAC-EMP-FULL-COVERAGE.md#download-checklist)

## Photo cache preparation

### Native Kaguya tiles

[prepare-kaguya-copernicus.py](prepare-kaguya-copernicus.py) checks hashes and label geometry and converts registered JAXA products to Atlas packages. It carries validity masks through the native 4,096 ppd tiles and the 512 and 128 ppd levels. `--workers` accepts 1–16 and defaults to 8. Repeat `--archive` for another Kaguya archive drive.

~~~powershell
python tools/prepare-kaguya-copernicus.py --archive $kaguya --out artifacts/kaguya-pilot/copernicus-kaguya-native.tiles
python tools/prepare-kaguya-copernicus.py --archive $kaguya --out (Join-Path $atlas 'kaguya-native') --all-downloaded
~~~

The first command builds the 16-product Copernicus package and a matching JSON report. Use a fresh output name and import the package as described in the [Copernicus workflow](../docs/LUNAR-KAGUYA-ROLLOUT.md#copernicus-native-cache). The bulk command takes a snapshot of complete originals, skips installed product packages, and writes the remaining products outside Copernicus to `kaguya-native/<product>.tiles`. It reserves 300 GB of free space on the output drive. Rerun after more downloads finish, check the final error count, and refresh the brightness profile. [Bulk cache workflow](../docs/LUNAR-KAGUYA-ROLLOUT.md#cache-all-downloaded-products)

### Brightness calibration

[prepare-lunar-photometry.py](prepare-lunar-photometry.py) uses the NASA 2025 27k `color-2025-full.tiles` package as the brightness master. It fits brightness offsets for installed WAC and native Kaguya using matched coordinates on a 3° grid. The summary reports error on separate validation samples.

~~~powershell
python tools/prepare-lunar-photometry.py --cache $atlas
~~~

`--cache` defaults to the installed Atlas cache. `--out` defaults to `photo-tone-27k.bin` in that folder. Regenerate it when the NASA reference or either overlay collection changes. The renderer reads the grid when using that reference and applies it to broad brightness before the live blend controls. [Normalization and current Atlas blending](../docs/LUNAR-KAGUYA-ROLLOUT.md#normalize-brightness-to-nasa-27k)

### WAC_EMP sector caches

[prepare-wac-emp-sector.py](prepare-wac-emp-sector.py) reads original WAC products in the archive layout and writes a `wac-emp-<sector>-<ppd>.tiles` package and its embedded manifest to `--out`. At 152 ppd it uses the three colour bands. At 304 ppd it adds registered red detail. Supply a matching survey from [check-wac-emp-sector-registration.py](check-wac-emp-sector-registration.py) for an equatorial 304 ppd build. The converter estimates the polar 304 ppd registration from the supplied cap bands.

~~~powershell
python tools/prepare-wac-emp-sector.py --archive $wac --sector E300N3150 --ppd 152 --out artifacts/wac-packages
python tools/check-wac-emp-sector-registration.py --archive $wac --sector E300N3150 --out artifacts/wac-packages/E300N3150.json
python tools/prepare-wac-emp-sector.py --archive $wac --sector E300N3150 --ppd 304 --registration artifacts/wac-packages/E300N3150.json --out artifacts/wac-packages
~~~

All eight equatorial codes and `P900N0000` or `P900S0000` are valid converter inputs. The [sector runbook](../docs/LUNAR-WAC-EMP-FULL-COVERAGE.md#prepare-and-test-local-sector-packages) covers testing the results. For routine installation use Atlas **Base photo → WAC_EMP sector photos** and the [first-time installation workflow](../docs/LUNAR-WAC-EMP-FULL-COVERAGE.md#first-time-installation).

### North polar WAC_EMP colour pilot

[prepare-wac-emp-polar.py](prepare-wac-emp-polar.py) reproduces the original north-polar 152 ppd pilot from the 643, 566, and 415 nm originals. The stages are `inspect,register,match,convert`. A shared `--state` JSON carries measured geometry and colour coefficients between stage runs. `--report` is required. `--out` is required for conversion, which produces a `.tiles` package and sidecar JSON. `--previews` requests diagnostic PNGs.

~~~powershell
python tools/prepare-wac-emp-polar.py --sources (Join-Path $wac 'north-152') --stages inspect --report artifacts/wac-polar/inspect.json
~~~

For a full replay use the NASA photo cache with `--photo` and the north LOLA DEM with `--lola`. Override their geometry with `--photo-size`, `--lola-size`, and `--lola-scale-m` as needed. `--overlap` selects the colour-match annulus, `--key` names the package, and `--use-label-geometry` selects the north pilot's verified label geometry. [Staged replay commands](../docs/LUNAR-WAC-EMP-PILOT-HANDOFF.md)

### Copernicus benchmark crops

[prepare-copernicus-photo-pilot.py](prepare-copernicus-photo-pilot.py) requests WAC_EMP label and pixel ranges and NASA Moon Trek Kaguya tiles for a fixed Copernicus crop. It stores those inputs in `source/` under the output folder and reuses them on reruns. It writes matched `copernicus-wac-152`, `copernicus-wac-304` and `copernicus-kaguya` packages in `overlays/` and a `registration.json` cross-source report.

~~~powershell
python tools/prepare-copernicus-photo-pilot.py --out artifacts/copernicus-photo-pilot
~~~

Pass the `overlays/` folder to the render benchmark alongside the [pilot plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-midlatitude-pilot-plan.json). [Copernicus pilot workflow](../docs/LUNAR-MIDLATITUDE-PHOTO-PILOT.md#reproduce-the-comparison)

### Compact transfer bundle

[build-lunar-compact-bundle.py](build-lunar-compact-bundle.py) packages already installed caches. It takes the NASA 27k photo, high-resolution global elevation, both polar elevation caches and all ten WAC_EMP 304 ppd caches. It also includes `copernicus-kaguya-installed.tiles` when present. It repacks eligible WAC PNG tiles and keeps source tiles that exceed the compression error limits.

~~~powershell
python tools/build-lunar-compact-bundle.py $atlas artifacts/lunar-compact/Atlas-Compact-WAC-304
~~~

Choose a fresh output name. The tool writes a bundle folder with `atlas-cache-bundle.json`, a ZIP, and a JSON report containing byte counts, error statistics, and the ZIP hash. `--workers` defaults to 8 with a range of 1–16. Import the result through **Lunar Atlas Caches** on the plugin's Options page. [Output and validation](../docs/LUNAR-ATLAS-COMPACT-BUNDLE.md#build-and-validate)

## WAC_EMP registration checks

- [check-wac-emp-sector-registration.py](check-wac-emp-sector-registration.py) surveys nine windows in an equatorial sector. It compares all three 152 ppd bands and measures the 304-to-152 ppd red shift. Pass the JSON from `--out` to the 304 ppd sector converter. The [sector cache example](#wac_emp-sector-caches) gives the full command.
- [check-wac-emp-polar-red-registration.py](check-wac-emp-polar-red-registration.py) compares the 152 and 304 ppd red originals for one polar cap using the local `--archive`. Choose `--hemisphere north` or `south`. Its JSON report records the measured offsets and correlation scores.
- [verify-wac-emp-registration.py](verify-wac-emp-registration.py) independently compares an original northern WAC red `.IMG` with an external Moon Trek reference at eight polar sites. It caches the downloaded WMTS inputs under `--out` and saves `registration-<layer>-<level>.json`. The default is LRO NAC `LRO_NAC_AvgMosaic_NPole855_1mp` at level 7. Select `--layer CE2_OrthoMosaic_7m_NP` for Chang'e-2 or `--level 8` for finer reference tiles.

~~~powershell
python tools/check-wac-emp-polar-red-registration.py --archive $wac --hemisphere north --out artifacts/wac-registration/north-red.json
$northRed = Join-Path $wac 'north-152/WAC_EMP_643NM_P900N0000_152P.IMG'
python tools/verify-wac-emp-registration.py --wac $northRed --out artifacts/wac-registration/moon-trek
~~~

[Sector alignment and seams](../docs/LUNAR-WAC-EMP-FULL-COVERAGE.md#registration-and-seams) · [North polar cross-source results](../docs/LUNAR-WAC-EMP-PILOT.md#independent-registration)

## Blend harness

[build-lunar-layer-blend.py](build-lunar-layer-blend.py) samples the Atlas NASA 27k base and WAC_EMP 304 ppd caches for Copernicus, the lunar north pole, and Mare Tranquillitatis. It includes available native and original Kaguya coverage and uses the north 120 m LOLA DEM for the sample polar shadows. Use `--cache` to choose the Atlas cache, repeat `--kaguya-archive` for more source drives, and use `--polar-dem` to override the LOLA path.

~~~powershell
python tools/build-lunar-layer-blend.py --cache $atlas --kaguya-archive $kaguya
Start-Process artifacts/lunar-layer-blend/index.html
~~~

Open the generated `artifacts/lunar-layer-blend/index.html` or the path supplied through `--out`. The builder embeds image samples into the [lunar-layer-blend.html](lunar-layer-blend.html) template, so the resulting page works offline. The three passthrough sliders update the merged image as you drag. Use **Show slider changes (16×)** for subtle differences. Choose a scene, footprint and normalization routine to compare source tone, scene-wide and geographic matching, or matching from 16-bit originals where available. [Live Atlas blend settings](../docs/LUNAR-KAGUYA-ROLLOUT.md#photo-blend-in-atlas)

## Render benchmark

[lunar-atlas-benchmark.py](lunar-atlas-benchmark.py) builds and runs the same workloads on each machine. It records the machine, software, workload, inputs and timings so saved runs can be compared later.

~~~powershell
python tools/lunar-atlas-benchmark.py run --output artifacts/atlas-baseline
python tools/lunar-atlas-benchmark.py run --output artifacts/atlas-candidate
python tools/lunar-atlas-benchmark.py compare artifacts/atlas-baseline artifacts/atlas-candidate --output artifacts/atlas-comparison
~~~

- The default `portable` profile uses bundled Moon data for `render`, `globe-motion`, `globe-shadows`, and `elevation`. Use `--only globe-shadows` to time the fixed-view shadow stages after a change. `--only` accepts multiple occurrences.
- `--profile installed` also runs `display-modes`, `zoom-photo`, `daylight-detail`, `gpu-photo`, `gpu-relief`, and `gpu-residency` against the installed Atlas cache. `--cache` overrides that location. `--wac-source` supplies the original WAC archive for `wac-build`.
- Use `--profile installed --only display-modes` for a 32-case sweep of all four display modes, full disk and maximum zoom, both shadow settings, and CPU-only or GPU-enabled rendering. The output includes a paired HTML report and per-sample timing and GPU data. [Display-mode sweep](../docs/LUNAR-RENDER-BENCHMARK.md#full-display-mode-sweep)
- Use `--only display-modes --display-cpu-only` for a 16-case software CPU sweep. Run it with the portable profile on both machines to use the same bundled imagery and terrain. Add `--update-report` to the comparison command to refresh the desktop and mini PC table in an existing release report. [Desktop and MeLE comparison](../docs/LUNAR-RENDER-BENCHMARK.md#desktop-and-mele-comparison)
- `--plan` accepts a custom render matrix, `--overlays` supplies its photo packages, and `--shadow-candidate` supplies a folder containing a candidate Hermite A mask and timings for the `globe-motion` comparison.
- A run writes `report.html`, `benchmark.json`, workload logs, and applicable image outputs. `compare` accepts two run folders or JSON reports and writes `report.html` and `comparison.json`. It compares timings for matching inputs. Use an empty `--output` folder for each attempt. Without `--output`, the tool chooses a local timestamped folder under `artifacts/`.

[Benchmark controls and results](../docs/LUNAR-RENDER-BENCHMARK.md#standalone-runner)

## Bundled assets

| Tool | Inputs and output |
| --- | --- |
| [prepare-lunar-atlas.py](prepare-lunar-atlas.py) | Builds `assets/lunar-map.tsv.gz` from the pinned USGS lunar catalogue KMZ, the LROC maria ZIP, and `assets/landing-sites.tsv`. Pass the two original files as positional arguments. A third overrides the output. `--sites` overrides the curated TSV. `--check` compares regenerated content with the bundled file, and `--validate` checks the existing archive and landing sites without fetching the originals. |
| [prepare-lunar-photo.py](prepare-lunar-photo.py) | Rebuilds the bundled `assets/lroc_color_4k.jpg` from the pinned NASA SVS 4720 `lroc_color_poles_8k.tif`. The default is a 4,096-pixel-wide, quality-85 JPEG. `--width` takes an even width from 1,024 to 8,192. Use `--quality` and `--output` for a separate experiment. |
| [prepare-glyph-sheet.py](prepare-glyph-sheet.py) | Converts the RGBA `assets/photorealistic-glyphs.png` into `assets/photorealistic-glyphs.jpg` and `assets/photorealistic-glyphs-alpha.zlib`. Defaults to JPEG quality 90. Override paths with `--source`, `--jpeg` and `--alpha`, or quality with `--quality`. Keep the two outputs together. |

~~~powershell
python tools/prepare-lunar-atlas.py --validate
python tools/prepare-lunar-atlas.py moon.kmz mares.zip assets/lunar-map.tsv.gz --check
python tools/prepare-lunar-photo.py 'path/to/lroc_color_poles_8k.tif'
python tools/prepare-glyph-sheet.py
~~~

The pinned vector and photo source details are in the [Atlas validation runbook](../docs/LUNAR-ATLAS-VALIDATION.md#package-and-windows-rendering). The [contributor guide](../CONTRIBUTING.md) covers the master glyph artwork and build.

## Developer diagnostics

### Inspect a plugin assembly

[reflect.csproj](reflect/reflect.csproj) runs [Program.cs](reflect/Program.cs) with .NET 10 and Mono.Cecil. With no arguments it inspects the installed `UnphasedNina.dll` in `%LOCALAPPDATA%/NINA/Plugins/3.0.0/Unphased Nights/`. An assembly path selects another copy, and a second argument filters method, property and field names with a .NET regular expression. It prints the assembly version, matching signatures, and any target framework or minimum application version attributes found on the main module.

~~~powershell
dotnet run --project tools/reflect
dotnet run --project tools/reflect -- 'path/to/UnphasedNina.dll' '^(Name|Version)$'
~~~

### Compare night calculations with reference data

[Probe.csproj](probe/Probe.csproj) runs [Program.cs](probe/Program.cs) on Windows with .NET 10 and `UnphasedCore`. It reads the three checked-in Astropy reference payloads from its working directory. They cover [Prague](probe/night-prague.json), [Prague in summer](probe/night-summer.json), and [Sydney](probe/night-sydney.json). The console reports differences in Sun altitude and Moon altitude and azimuth, twilight and rise/set timing, midnight illumination, and the dark-time summary. This is a diagnostic comparison for manual review. [Probe.csx](probe/Probe.csx) is the original scratch note. Run the project from `tools/probe` so it can find the fixtures.

~~~powershell
Push-Location tools/probe
try {
    dotnet run --project Probe.csproj
} finally {
    Pop-Location
}
~~~
