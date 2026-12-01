# Lunar Atlas validation

The atlas uses Astronomy Engine 2.1.19 and the NASA CGI Moon Kit maps. The renderer
projects a perspective sphere, with east longitude increasing to the right in Lunar
North Up. It lights the color map with the Sun direction in the Moon's body-fixed
frame at the light-time-adjusted instant. Horizon Up projects the observer's
geometric zenith onto the disk and eases toward lunar north within half a degree
of the zenith or nadir. It uses the profile elevation with the profile coordinates.
A plugin location override uses sea level because the override has no elevation field.

## JPL Horizons comparison

The reference is the Horizons observer table for target `301`, center `coord@399`,
DE441, lunar frame MOON_ME, airless apparent azimuth and elevation, and quantities
`4,10,14,15,16,17`. Coordinates are east longitude, latitude and elevation in km.

- Prague at 14.4378°, 50.0755°, 0.250 km.
- Sydney at 151.2093°, −33.8688°, 0.050 km.

All four instants were checked at both sites. The table gives the absolute maxima
across the two sites at each instant. Illumination is in percentage points. Each
position angle is east of true-of-date celestial north, and the zenith reference
was derived from the Horizons airless azimuth and elevation.

| UTC in January 2026 | View | Illumination | Sub-observer longitude / latitude | Sub-solar longitude / latitude | Bright-limb PA | Lunar pole PA | Zenith PA |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 19, 18:00 | Thin crescent | 0.0010 | 0.0012° / 0.0002° | 0.0044° / 0.0002° | 0.0056° | 0.0019° | 0.0036° |
| 26, 06:00 | First quarter | 0.0045 | 0.0012° / 0.0004° | 0.0062° / 0.0016° | 0.0027° | 0.0014° | 0.0010° |
| 27, 12:00 | Copernicus sunrise | 0.0044 | 0.0014° / 0.0009° | 0.0064° / 0.0020° | 0.0059° | 0.0021° | 0.0006° |
| 31, 18:00 | Near full | 0.0015 | 0.0011° / 0.0018° | 0.0068° / 0.0022° | 0.0124° | 0.0041° | 0.0023° |

The largest difference is the near-full bright-limb position angle at Sydney.
The Sun projection is shorter near full Moon, so the angle is more sensitive to
small vector differences. The reference illumination fraction uses smooth-sphere geometry.

Run `dotnet test UnphasedNina.slnx -c Release --filter FullyQualifiedName~LunarAtlasGeometryTests`
for the stored comparisons. The explicit WPF test
`RenderPhasesAndCopernicusAtSunrise` writes both hemispheres and a relief-off/relief-on
comparison at Copernicus. The maps use matching north-up, east-right grids. The
near-full renders show Mare Crisium and Tycho on the expected sides after applying
the different horizon rotations. At Copernicus, the reduced elevation map shows
terrain shadows near the geometric terminator. Both modes composite the same mask.
The terminator is antialiased over approximately one mask pixel. The surface relief
uses local slopes and marches toward the Sun over the curved surface for up to 210 km.
The model estimates partial terrain shadow using the apparent solar disc and uses
a reference sphere for the limb. Detail is limited by the elevation grid and the
mask's maximum resolution.

Photo computes slope reflectance relative to level terrain at the same location.
Sun-facing and opposing slopes change brightness while level terrain keeps its
original brightness. At 0%, the slider shows the unshaded Photo texture.
At 100%, the shared mask puts fully occluded terrain and the lunar night side at black.

- [JPL Horizons manual](https://ssd.jpl.nasa.gov/horizons/manual.html)
- [NASA CGI Moon Kit](https://svs.gsfc.nasa.gov/4720/)
- [NASA Artemis II observations of the lunar terminator](https://science.nasa.gov/feature/artemis-ii-preliminary-lunar-science-report/)
- [USGS Gazetteer of Planetary Nomenclature, Copernicus](https://planetarynames.wr.usgs.gov/Feature/1296)

## Package and Windows rendering

| Measurement | Bytes |
| --- | ---: |
| Verified v0.9.0.0 Beta baseline ZIP | 2,112,634 |
| Release ZIP with Atlas and Photo views | 3,703,932 |
| Release ZIP with the bundled 8K color texture | 11,033,518 |
| Compressed increase for the 8K color texture | 7,329,586 |
| 0.9.1.1 terminator candidate ZIP | 11,047,333 |
| Compressed increase since before Lunar Atlas | 8,934,699 |
| Embedded vector map as installed | 136,698 |
| Embedded color + elevation + vector assets as installed | 8,897,942 |
| Verified v0.11.7.3 Beta ZIP, the last with the 8K texture inside the assembly | 11,234,150 |
| Verified v0.11.8.0 Beta ZIP with the 4K texture and the split glyph sheet | 3,825,451 |
| `UnphasedNina.dll` at v0.11.7.3 | 11,386,880 |
| `UnphasedNina.dll` at v0.11.8.0 | 3,938,816 |
| Embedded payload at v0.11.8.0: 4K color, glyph JPEG + alpha plane, elevation, vector map | 3,436,417 |
| Decoded photo buffer at 4K, against 100,663,296 at 8K | 25,165,824 |

The Release archive passed schema, checksum, version, licence and file-list checks.
Packaging rejected a deliberately oversized test archive before it could be written
to the release output. The size gate now allows the atlas to add at most 10.5 MB,
which the 0.9.1.1 candidate meets with 1.57 MB of headroom. The ZIP compresses
the JPEG only slightly, so the archive grows by roughly the texture size.

The Windows WPF harness exercised the shared calendar and header, mode handoff,
a 260-DIP dock, viewport resize, zoom and fit, rapid time changes, the night
palette, and live profile and override updates. It checked Copernicus selection
and surface coordinates in both projections and verified the Photo viewport redraw.
At a 992 × 740 pixel viewport
on an AMD Ryzen 9 9950X3D, the explicit
`ProfileAtlasPanAndZoom` test made 120 software raster captures of pan and zoom
transforms using the cached bitmap with overlays displayed. Median time was
20.85 ms and p95 was 22.88 ms,
within the 33.3 ms frame budget in this harness. Warm 1,536-pixel phase renders
took 13–142 ms on the same CPU, with the first crescent taking 66 ms including
asset decode. The machine reports WPF tier 2, NVIDIA RTX 4090 and AMD Radeon
Graphics. End-to-end frame pacing inside N.I.N.A. on an integrated-GPU system
remains to be measured.

The 0.9.1.1 shadow tests check a one-pixel transition at two mask sizes on flat
terrain, a synthetic ridge on the Sun-facing side, and 0%, 50% and 100% opacity
without rebuilding the Photo surface. In the visual smoke run, four 768-pixel
terrain masks took 270–334 ms to generate on the worker thread. A strength change
reuses the completed mask.

Zoomed views use the disk mask during interaction and render a viewport-resolution
crop after input settles. The crop supersamples high-contrast edges and replaces
the preview within its bounds. `RenderHighZoomShadows` compares both masks over
the same Photo crop. With the installed 16K photo and 5,760 × 2,880 elevation
grid, the 1,130 × 697 refined mask took about 1.4 seconds on the worker thread.

Run the atlas smoke tests in a separate `dotnet test` invocation from
`RenderThePanelAtTwoWidths`, which creates its WPF application on a dedicated thread.

The original benchmark used 4,599 Gazetteer features. The current bundle contains 8,965 named natural features, 66 curated
human sites and 463 generalized mare polygons. From the repository root:

```powershell
python tools/prepare-lunar-atlas.py moon.kmz mares.zip assets/lunar-map.tsv.gz --check
python tools/prepare-lunar-atlas.py --validate
```

The first command reproduces the bundle's decompressed contents from the two
pinned archives and `assets/landing-sites.tsv`. Remove `--check` to write it.
The second checks the shipped archive without fetching data and runs in Windows CI.

- Moon center-point GIS export SHA-256
  `1e94aaa2aa7feeece73708609ced2460208eb58f051eecd52f359cdb75285ae5`.
  [IAU/USGS Moon GIS downloads](https://planetarynames.wr.usgs.gov/GIS_Downloads)
- LROC mare 180° shapefile ZIP SHA-256
  `a85073f6fe05a0b9b38db6cb1d2f667e51c134517debcd1f3b40fda9a58cde88`.
  [LROC mare data](https://data.lroc.im-ldi.com/lroc/view_rdr/SHAPEFILE_LROC_GLOBAL_MARE)
The Atlas view uses approximate crater rings and preserves phase and libration.

Photo works offline with the embedded texture. Optional NASA maps and the
Robbins overlay require confirmation before download. The bundled texture source is
the NASA SVS 4720 `lroc_color_poles_8k.tif`, 50,641,970 bytes with SHA-256
4AF8B0CD4D50C30851359D98E7E72040240DD8D03256B58B345B5B76E9EDB4EF. It is resampled to
4,096 × 2,048 with a Lanczos filter and encoded at JPEG quality 85 with 4:4:4 chroma to
`assets/lroc_color_4k.jpg`, 1,495,587 bytes with SHA-256
451E86BBE5725F12125F087518ACD0A024B6F69F4619500C36822E2C3B88693F, and embedded in the plugin.
`tools/prepare-lunar-photo.py` pins the source hash and regenerates the derivative; `--width 8192`
writes the unresampled 8K map earlier releases embedded (`assets/lroc_color_8k.jpg`, 7,790,543 bytes
with SHA-256 2DEC6A93B89F55FD3C6CB457BAB80CC8A4D1012B1015359B0D00C3DB99FA2C05), and that map is now an
entry in the Base photo menu next to 16K and the tiled mosaics, fetched and converted on request.
The explicit smoke test `VerifyAndRenderBundledPhotoTexture` checks the embedded copy's hash and
4,096 × 2,048 size and exports a Copernicus crop to `photo-crop-4k.png`. Decoded, the texture is one
25.2 MB RGB buffer held by the renderer's cache for the process lifetime, against 100.7 MB for the 8K
map. The panel caps its relief raster at 1,536 px and a whole-disc print samples about 2.2k, so the
smaller map already carries more than those paths read; deep zoom on paper is where the larger
downloads pay off. Both views use the bundled elevation grid by default
and refresh their shared shadow mask after a detail map is installed or removed.

The explicit test `RenderDeepZoomPrintCropFromBothPhotoMaps` puts the bundled map and the 8K
derivative through real print geometry rather than a toy crop: an A4 landscape page at zoom 3.45, a
2,172 × 1,532 raster over a crop 0.580 map units wide, which is 1,188 lunar pixels across the sheet
from 4K against 2,376 from 8K. Over the sheet the two renders differ by 2.28 levels on average,
1.9 % of pixels beyond 8 and none beyond 24, so the tones and structure are the same; what separates
them is resolution - mean absolute Laplacian 1.13 against 1.62 over the sheet, and 1.28 against 2.58
in the busiest 400 × 300 patch, a doubling of edge detail that resolves craterlets the 4K map smears.
That is why the 8K remains in the Base photo menu: the bundled map is already at or beyond what the
screen and a whole-disc print sample, and deep zoom on paper is what the download is for.

## 0.10.0.0 render measurements

On the Ryzen 9 9950X3D with the 2025 photo and 64 ppd elevation cache, the
2,260 × 1,394 Photo viewport benchmark took **1.41 s** with the balanced
763 × 471 crop and **9.13 s** at full resolution. The 768 × 768 preview took
0.27 s. Loading the elevation grid allocated about **64 MiB**, down from
**286 MiB** in the prior implementation. These are individual render stages.
The benchmark process also loads test fixtures and multiple modes, so its peak
working set does not represent a live N.I.N.A. session.

At **All** overlay detail, the 900 × 700 Robbins software capture benchmark
measured **49.4 ms median and 64.0 ms p95** over 25 nearby pans with cached
crater coverage, compared with **88.7 ms median and 125.8 ms p95** before caching.
The first capture that builds the cache took 180 ms. The cache regenerates when
zoom, geometry, overlay options, or viewport coverage change. Named labels and
selection markers remain live.

Run `ProfileRenderStages` and `RenderRobbinsCraterOverlay` with the fixtures
described in [CONTRIBUTING.md](../CONTRIBUTING.md). Measuring live frame pacing
and memory use on a representative mini PC is still open.

## Dock resize assessment

During a resize, Night Planner scales the last chart drawing and Lunar Atlas scales a
bounded snapshot of the last map drawing. Lunar Atlas keeps the existing photo preview
and defers photo and shadow crop work. Both modes redraw at the final size after 120 ms
without a size change. This avoids repeatedly building labels, crater outlines and
chart layers during a window drag.

The Release WPF harness resized an off-screen panel over 32 steps from a 1,160 × 850 DIP
host window. It measured layout and bitmap capture time, comparing a forced full redraw
at each step with the interactive preview. Times are medians of three runs.

| Mode | Full redraws | Resize previews |
| --- | ---: | ---: |
| Night Planner | 153 ms | 137 ms |
| Atlas with Overlay Details set to All | 1,085 ms | 300 ms |
| Photo with the bundled image | 952 ms | 398 ms |

A 639 × 399 DIP dock with the groups collapsed left a 623 × 284 DIP lunar viewport.
The benchmark uses bundled assets and software bitmap capture. Process CPU, focus
behavior in the N.I.N.A. host and focuser connectivity still need live verification.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~ProfileInteractiveDockResize" --logger "console;verbosity=normal"
```

## Source and cache sizes

The free-space check in `LunarAtlasAssets` is built from measured figures rather than estimates. Every cache
column below is a conversion this repository produced from the published NASA source: four are copies
installed on a machine that still holds them, and the 8K and 16K rows came from `ConvertsPublishedNasaSource`
and `InstallsAHandFetchedMapWithoutDownloading`, whose sources are kept in `assets/nasa` and
`artifacts/atlas-sources`.

| Map | NASA source | Converted cache | Converted to |
| --- | ---: | ---: | --- |
| NASA 2019 8K | 50,641,970 B | 7,612,126 B | one JPEG at quality 90 |
| NASA 2019 16K | 187,004,094 B | 27,083,230 B | one JPEG at quality 90 |
| NASA 2019 RGB 8-bit | 518,090,428 B | 78,812,781 B | tiles |
| NASA 2025 RGB 16-bit | 2,618,490,100 B | 62,738,936 B | tiles |
| NASA LOLA 16 ppd | 33,201,026 B | 29,586,733 B | zlib raw rows |
| NASA LOLA 64 ppd | 530,934,146 B | 460,742,653 B | tiles |

A download keeps the fetched source and the converted cache on the drive at the same time, so it asks for
`source + cache` plus a quarter again, with a 64 MiB floor for the scratch files. A map the user fetched
by hand is already on that drive, so it asks for `cache` plus the same margin only. The 2025 mosaic is the
case that shows the difference: 3.1 GiB free to download, 124 MiB free to install from a file already
placed in the folder.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~InstallsAHandFetchedMapWithoutDownloading" --logger "console;verbosity=detailed"
```

`ConvertsPublishedNasaSource` prints the same pairing for every source held in `UNPHASED_NASA_FIXTURES`.

## What the two full-size colour maps actually carry

Both 27,360 × 13,680 maps are the same source rendered twice. [NASA SVS 4720](https://svs.gsfc.nasa.gov/4720)
states they are adapted from the Hapke normalized LROC WAC mosaic using R = 643, G = 566 and B = 415 nm, the
2025 one rebuilt "using commercial image processing software", and that the WAC source stops at ±70° with the
missing latitudes filled from a low-resolution LOLA albedo map. 27,360 pixels over 360° is 76 pixels per
degree, which is **399 m per pixel at the equator**; the [LROC WAC_HAPKE product page](https://data.lroc.im-ldi.com/lroc/view_rdr/WAC_HAPKE)
states 400 m/pixel, so neither map is a resample of something finer. The albedo fill is
[LDAM at 3032 m/pixel](https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/cylindrical/float_img/ldam_10_float.lbl),
so past ±70° neither file holds WAC data at all.

`ComparesTheTwoFullSizeColourMosaics` samples every sixteenth scanline of each file and reports, per
ten-degree latitude band, the mean channel spread (chroma), mean level, mean adjacent-pixel level step
(gradient) and the fraction of pure white pixels. Selected rows, all values on a 0-255 scale:

| Latitude | Map | Chroma | Level | Gradient | White |
| --- | --- | ---: | ---: | ---: | ---: |
| 60 to 70 | 2019 8-bit | 8.17 | 167.9 | 1.918 | 0.1 % |
| 60 to 70 | 2025 16-bit | 9.13 | 202.3 | 0.917 | 0.1 % |
| 70 to 80 | 2019 8-bit | 8.97 | 171.0 | 1.021 | 0.0 % |
| 70 to 80 | 2025 16-bit | 8.59 | 204.7 | **0.047** | 0.1 % |
| 80 to 90 | 2019 8-bit | 8.96 | 170.1 | 0.597 | 0.0 % |
| 80 to 90 | 2025 16-bit | 8.03 | 208.6 | **0.032** | 0.0 % |
| −70 to −80 | 2019 8-bit | 9.01 | 169.2 | 1.055 | 0.0 % |
| −70 to −80 | 2025 16-bit | 12.10 | 190.4 | **0.049** | 0.0 % |
| −30 to −40 | 2019 8-bit | 7.87 | 144.3 | 3.081 | 0.0 % |
| −30 to −40 | 2025 16-bit | 9.36 | 183.0 | 2.585 | 0.0 % |

What that says, against how the two look side by side in PixInsight:

- Above ±70° the 2025 map carries almost no local detail: adjacent pixels differ by 0.03-0.05 levels, a
  near-constant bright field, against 0.6-1.1 in the 2019 map - twenty times more. This is not clipping
  (white pixels stay under 0.2 %) and it is not the plugin: it is in the source file.
- The 2019 map does show texture in the same bands, but both maps are filled there from a 3 km albedo map
  upsampled about seven times, so that texture is resampling and inpainting, not surface resolution.
  Neither file is a polar-enhanced mosaic.
- In the region where the WAC data exists the 2019 map is 15-20 % higher in gradient energy, which is the
  sharpness the observer sees away from the poles too.
- Colour is not what separates them. Both sit at 6-12 levels of channel spread; the 2025 map is more
  chromatic at mid and high latitudes (9-12 against 8-9) and less so near the equator. Its real advantage
  is 16-bit depth, which survives the stretch that makes the colour obvious.
- The SVS page says the 2025 map "adds greater detail in the polar regions", which the measurements above
  contradict at the pixel level. The two LROC blog posts SVS cite could not be reached from this machine,
  so the reason for the difference is unconfirmed; different resampling and inpainting in the 2025 build is
  the plausible explanation rather than different data.

```powershell
$env:UNPHASED_NASA_FIXTURES = "C:\path\to\the\published\TIFFs"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~ComparesTheTwoFullSizeColourMosaics" --logger "console;verbosity=detailed"
```

## Polar terrain with and without the caps

The elevation grid is equirectangular, so a sample near a pole is about 474 m from the next one along a
meridian but tens of kilometres from the next one along a parallel: the poles are soft at any zoom, and no
amount of colour fixes it. The LOLA polar grids cover 75 to 90° at both poles at 120 m or 60 m per pixel in
polar stereographic, where sample spacing is the same in every direction. The plan and the archive
inventory are in [LUNAR-POLAR-ELEVATION-PLAN.md](LUNAR-POLAR-ELEVATION-PLAN.md).

`RenderPolarHillshadeWithAndWithoutTheCaps` converts both published 120 m caps, selects the tier, and
hillshades the same crop twice - 72 to 90° north, 0 to 60° east, 720 × 540 - once with the tier on and
once with it off, both times over the same bundled 1024 × 512 grid, so the only difference is the caps.
The slopes are the shading pass's own readings:

| Measure | Caps off | Caps on |
| --- | ---: | ---: |
| Mean slope | 0.057 | 0.116 |
| Median slope | 0.039 | 0.076 |
| 95th percentile | 0.173 | 0.365 |
| Pixels steeper than 0.05 | 41 % | 63 % |

Mean slope per band of latitude, which is where a bad blend would show up as a step rather than in the
average:

| Latitude | Caps off | Caps on |
| --- | ---: | ---: |
| 72 to 74 | 0.046 | 0.046 |
| 74 to 76 | 0.042 | 0.043 |
| 76 to 78 | 0.061 | 0.098 |
| 78 to 80 | 0.060 | 0.130 |
| 80 to 84 | 0.064 | 0.148 |
| 84 to 90 | 0.059 | 0.144 |

Below the caps the two columns are identical to the last digit, the ramp climbs over four degrees instead
of stepping, and above it the gain is flat. The two PNGs land in the print preview folder.

Two properties of these products are not written in their labels and were measured rather than assumed,
using `APolarCapMatchesTheBundledElevationGrid` and the sweep beside it, both reduced to the same 2 by 2
degree cells because comparing a 120 m grid with a 12 km grid one sample at a time measures mostly relief
the coarse grid cannot hold:

| Question | Result |
| --- | --- |
| Datum | The caps sit **9 to 23 m** from the elevation grid the plugin already uses, after ingest adds the 10 km difference between the products' 1737.4 km reference radius and the caches' 1727.4 km datum. |
| Orientation | The transform the plugin uses correlates **0.98 to 1.00** at 76 to 84°; mirrored, quarter-turned and half-turned alternatives reach **0.11 to 0.74**. Longitude 180, not 0, is on the near edge of the square. |

```powershell
$env:UNPHASED_NASA_FIXTURES = "C:\path\to\the\LOLA\polar\caps"
$env:UNPHASED_PRINT_PREVIEW_DIR = "C:\path\to\print-preview"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~RenderPolarHillshade" --logger "console;verbosity=detailed"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~APolarCapMatchesTheBundledElevationGrid" --logger "console;verbosity=detailed"
```

### Why the two tiers look the same from far out

`RenderPolarCropAtCapResolutionForEveryTier` answers the next question an observer asks: 120 m or 60 m,
and at what zoom does it matter. A 300 km square centred on the north pole, shaded with the plugin's own
slope sampler and a fixed light, sampled at **300 m per step** - a ground pitch, not a degree grid, which
converges at the pole and smears radially when the coarse grid is read at that pitch:

| Caps | Mean slope | Median | 95th percentile | Steeper than 0.05 |
| --- | ---: | ---: | ---: | ---: |
| Off (bundled grid) | 0.064 | 0.044 | 0.196 | 45% |
| 120 m | 0.150 | 0.119 | 0.383 | 80% |
| 60 m | 0.156 | 0.126 | 0.389 | 82% |

So at a pitch of a few hundred metres the 60 m tier is **four percent** more slope energy than the 120 m
tier: 2.3 times better than no caps, and indistinguishable from 120 m to the eye. Telling the two tiers apart
means sampling at well under 100 m per pixel - in the app, a polar view a hundred kilometres across.

The same arithmetic explains why neither tier can be seen in a full-disc view. In a north-up orthographic
view the edge of the disc is 90°, and latitude φ sits at sin φ of the radius, so the whole region the caps
touch - 75° and above - occupies the outer 3.4% of the radius, about sixteen pixel rows on a thousand-pixel
disc, of which the fully blended part above 79° is under nine. Each of those rows stands for tens of
kilometres of latitude, because near the rim one pixel of height is a pixel of latitude divided by cos φ:
at 85° that is about 42 km. A 20 m difference in relief cannot appear in a pixel that spans 40 km, which is
why a full-disc screenshot with the 120 m tier and one with the 60 m tier come out identical.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~RenderPolarCropAtCapResolution" --logger "console;verbosity=detailed"
```

### What the march stride costs the shadow mask

Cast shadows come from walking a ray sunward and asking how high the terrain along it rises above the
Sun's lower limb. The stride was one planet-wide figure - about 950 m for the installed 5,760-cell
elevation map, and `max(0.5 × cell, 947 m)` for any other - which is coarser than the polar caps installed
in 0.11.9.0 by a factor of five to twenty. The refinement pass that polishes a shadow edge only searches
half a stride either side of the strongest sample it already found, so a rim that no sample ever landed on
is not refined, it is absent.

`MeasureNearFieldAgainstADenseReference` (explicit) measures what that is worth, on the published 120 m
caps, at a fixed Sun two degrees above the local horizon, 100 × 70 points at 150 m spacing - 15 × 10 km -
sampled three ways on the same DEM: the production stride, the production stride with a fine near field,
and a 50 m reference march. Occlusion is the fraction of the solar disk blocked; 0.5 is the middle of a
shadow edge.

| Field | Mean occlusion: stride / near field / reference | Mean absolute error vs the reference | Reference shadows it did not | Recovered | ms per 7,000 points |
| --- | --- | ---: | ---: | ---: | ---: |
| Hermite, 88.6° N 43° E | 0.919 / 0.939 / 0.949 | 0.030 → **0.010** | 154 | **124** | 39 / 45 / 370 |
| Shackleton, 89.6° S 150° E | 0.969 / 0.987 / 0.989 | 0.020 → **0.002** | 135 | **130** | 11 / 5 / 23 |

Both fields sit mostly in shadow at a two-degree sun - the ground there runs from 7.1 to 11.5 km above the
caches' 1727.4 km datum, so −2.9 to +1.5 km against the products' own radius, crater floor to rim - and a
march returns as soon as the disk is fully covered, which is why the finer stride is not the slower one
here. Sun angles where most rays run to their reach limit have not been timed, and these are this desktop
CPU's numbers: a MeLE figure needs a render pressed on MeLE.

The masks themselves are written as six 100 × 70 grayscale images (lit to shadowed) into the print-preview
folder: `shadow-hermite-baseline.png`, `-nearfield.png`, `-dense.png`, and the same three for Shackleton.
`TheNearFieldCatchesARidgeTheCoarseStrideWalksOver` is the automatic half of the same question: one point
at 89° N, Sun 0.4° up, a 30 m ridge about 960 m across centred 2.85 km along the ray - between the coarse
samples at 1.9 and 3.8 km. Occlusion there is **0.000 with the coarse stride and 1.000 with the near
field**, same DEM, same Sun.

The stride the near field uses is the spacing of the grid the ray is reading, along the ray's own
direction. `ANorthSouthRayAndAnEastWestRayNeedDifferentMarchSteps` takes a grid whose cell is 85.28 km and
asks at 85° latitude: **85.28 km along a meridian, 7.43 km along the parallel** - an equirectangular grid
closes up by cos latitude, so a single floor scaled by latitude oversamples one direction and stays blind
in the other. The same arithmetic on the 64 samples-per-degree map, 0.474 km per cell, gives 474 m
north-south and 41 m east-west at 85°. Above 79° a cap carries the terrain and its pixel spacing is used
in every direction, because polar stereographic does not converge; the mean near-field stride the caps
report is **0.120 km** against a coarse stride of 0.95 to 1.9 km.

That arithmetic bounds what the near field can cost in samples - a 5 km near field at 41 m is 122 samples
where the coarse march takes 5, and at the caps' 120 m it is 42 - and the timing below is what those samples
are worth in milliseconds. Only the first 5 km of the ray is affected, and the step never goes below the
30 m floor, so it is a bounded cost on the full-resolution path rather than something that grows with zoom.

### What the owner's desktop timings say about zoom

Reported from a real session on **0.11.10.1**, desktop, centred on the Hermite scene, `NASA LOLA 64 ppd`,
wall-clock from the render label, all on the **120 m** caps on **2027-03-18** except where stated. Pitch and
stride columns are derived, not measured: the crop down the panel's smaller side is 3,474/z km at zoom *z*,
and the pixel is that divided by the panel's short side, taken as ~700 px here.

| Zoom | Crop down the short side | Mask pixel | Caps | Near stride | Samples in the first 5 km | Hires shadows on |
| --- | --- | --- | --- | --- | --- | --- |
| 1,116 % | 311 km | ~444 m | 120 m | **222 m**, half a pixel - the floor binds | 22 | 7.0 s, and 4.0 s on 2027-04-01 |
| 2,219 % | 157 km | ~224 m | 120 m | **120 m**, the DEM - the floor of 112 m is below it | 42 | 11.5 s (5.0 s with the option off) |
| 4,800 % | 72 km | ~103 m | 120 m | **120 m**, the DEM | 42 | 18.5 s |
| 4,800 % | 72 km | ~103 m | **60 m** | **60 m**, the DEM | 83 | **27.0 s** |

The march sample count **saturates** at the DEM's own pitch, and that fact rules the march out as the driver
of the zoom curve. Between 2,219 % and 4,800 % the near-field stride is 120 m in both cases and every shadow
pixel takes the same 42 samples in the near field, yet the render went from 11.5 s to 18.5 s. An earlier draft
of this note attributed the sweep to sample count - 22, 45, 83 - which was wrong: it assumed the shallower
rows were on the 60 m tier, and they were not. What does grow with zoom while the pixel count stays fixed is
how much relief one pixel resolves, and that feeds two other costs: the subpixel edge pass, which re-renders
pixels that sit on a shadow boundary and whose trigger rate should climb as the pixel gets finer relative to
the terrain, and the cost of reading finer terrain, since consecutive samples 103 m apart touch more cache
tiles than samples 224 m apart. The 4,800 % tier pair does isolate the DEM pitch - 42 samples against 83 for
1.46× the wall clock - but part of that 8.5 s belongs to tile reads in the shading pass as well as to marching.

The floor is still what it was meant to be, a bound on how finely the near field strides: past the zoom where
half a pixel equals the terrain's own spacing - about **2,050 %** with the 120 m caps on a ~700 px panel,
about **4,100 %** with the 60 m caps - the stride is pinned to the DEM and cannot go finer, which is why the
60 m tier costs so much more at 4,800 %. Whether the zoom curve is the edge pass or the tile reads is being
measured; until it is, the near field's **reach**, the first 5 km, remains the only march knob that still has
range at deep zoom.

The same shape shows on MeLE, on the **120 m** tier: **26 s** with polar terrain off, **45 s** with the caps on
and the same `64 ppd` elevation map. That pair was not recorded with zoom or version, so keep it as a ratio to
beat rather than a benchmark, and note the caps roughly double the slope energy and put far more pixels over
the edge-refinement threshold, which is a plausible part of the difference but was not measured as its cause.
What both machines agree on is that the polar caps cost on the order of **1.5 to 1.7×**, and that the cost
comes from the terrain being finer under every read, not from the near field alone.

The floor is what bends the zoom curve: past the zoom where half a pixel equals the terrain's own spacing -
about **4,100 %** with the 60 m caps on a ~700 px panel, about **2,050 %** with the 120 m caps - the stride is
pinned to the DEM and marching cost stops tracking zoom. So at deep zoom the lever is no longer the stride,
which is already at the DEM's pitch; it is the **reach** of the near field, the first 5 km, which is still
untuned. The one datum the march does *not* explain remains the same zoom and pitch going from 7.0 s on
2027-03-18 to 4.0 s on 2027-04-01: the sample count is identical there, so that difference is sun angle
acting on the rest of the render - how many pixels sit on a shadow edge and therefore get the subpixel pass,
and how many rays exit early. The march benchmark says a *lit* field is the dearer one to march, so this is
the other mechanisms winning, which is a guess until it is measured.


### What each floor under the fine stride costs

The renderer only turns the near field on when a mask pixel is finer than half the march step, which with the
installed 64 samples-per-degree map means **under about 474 m per pixel** - the step comes from the bundled
grid's 5,760 columns, not the installed map's 23,040. So the pitches worth measuring are the ones inside
that gate. `TimesTheNearFieldAgainstTheMaskPitch` (explicit) marches the same 15 × 10.5 km Hermite rectangle
on the published **60 m** caps five ways, best-of-three, at a sun 2° up (mostly shadowed, early exits) and
12° up (2.3-5.3 % shadowed, so almost every ray runs to its reach limit):

| Mask pixel, sun | Cost vs the old stride: terrain spacing / half a pixel / whole pixel | Crossings recovered of the reference's | Error vs the 50 m reference: spacing / half / whole / old stride |
| --- | --- | --- | --- |
| 150 m, 2° | 1.1× / 0.9× / 0.7× | 81 / 78 / 62 of 84 | 0.0022 / 0.0028 / 0.0057 / 0.0175 |
| 150 m, 12° | 2.9× / **2.5×** / 1.7× | 186 / **183** / 159 of 187 | 0.0006 / **0.0014** / 0.0044 / 0.0272 |
| 270 m, 2° | 1.7× / 1.2× / 1.0× | 30 / 22 / 14 of 33 | 0.0024 / 0.0058 / 0.0097 / 0.0186 |
| 270 m, 12° | 3.0× / **2.2×** / 1.5× | 61 / **52** / 43 of 62 | 0.0005 / **0.0047** / 0.0095 / 0.0287 |
| 400 m, 2° | 1.3× / 0.7× / 0.7× | 8 / 5 / 2 of 10 | 0.0021 / 0.0071 / 0.0120 / 0.0172 |
| 400 m, 12° | 4.0× / **2.0×** / 1.5× | 27 / **21** / 12 of 27 | 0.0001 / **0.0058** / 0.0139 / 0.0274 |

Three things follow. At a low sun the fine stride is often **cheaper** than the coarse one, because it
reaches full occlusion and returns several kilometres before the coarse march gets there - which is why a
polar-terminator field understates the cost. At a sun high enough to light the field, marching the terrain's
own 60 m costs two to four times the old stride, and flooring it at **half a mask pixel** gives back a
third of that for a few points' worth of shadow detail; flooring at the whole pixel saves more time and
loses a quarter to a half of the recovered crossings. Half a pixel is what ships, and it matches the finest
sampling the mask already commits to, since the edge pass evaluates each sharp pixel at quarter-pixel
offsets.

The 400 m rows march in 2 to 8 ms, so their ratios carry about a millisecond of granularity; the 150 m and
270 m ratios moved by less than 0.3× between single-shot and best-of-three.

The zoom readout says which of these pitches the app is actually at: the fitted disc is 3,474 km across the
panel's smaller side (`FitDiameter` in `LunarAtlasView`), so a zoom of *z* lays 3,474/z km of latitude down
that side. At **3,333 %** that is about **104 km**, which over a ~700 DIP panel is a **150 m** mask pixel; a
300 km crop - zoom about **1,160 %** - is about **430 m**. Both sit inside the 474 m gate, so these three
pitches are the ones the Atlas really draws at, and the low-sun rows are the ones that describe a polar
terminator scene: at 150 m the near field costs 0.9 to 1.1 times the coarse march there, which is why a
redraw that gets several times slower when **Full-resolution shadows** is switched on is mostly the option's
own viewport-resolution mask and edge pass rather than the fine stride.

```powershell
$env:UNPHASED_NASA_FIXTURES = "C:\path\to\the\LOLA\polar\caps"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~TimesTheNearFieldAgainstTheMaskPitch" --logger "console;verbosity=detailed"
```


```powershell
$env:UNPHASED_NASA_FIXTURES = "C:\path\to\the\LOLA\polar\caps"
$env:UNPHASED_PRINT_PREVIEW_DIR = "C:\path\to\print-preview"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~MeasureNearFieldAgainstADenseReference" --logger "console;verbosity=detailed"
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~LunarShadowMarchTests"
```

