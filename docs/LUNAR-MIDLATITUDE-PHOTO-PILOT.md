# Copernicus mid-latitude photo pilot

This records the historical plug-in comparison. The current Atlas uses the
normal WAC and Kaguya sources. The archive's [Copernicus Preview](LUNAR-ATLAS-SOURCE-ARCHIVE.md#copernicus-preview)
provides a current source crop, and **Centre on Copernicus** remains available in the plug-in.

North-polar WAC_EMP is the first broad-coverage imagery upgrade. South polar colour and 304 ppd
polar detail are separate validation work. The 0.11.13.0 Beta adds an opt-in Copernicus test
window in the same plugin. Wider mid-latitude coverage remains a separate decision.

## Try it in N.I.N.A.

1. Install the standard 0.11.13.0 Beta release ZIP and restart N.I.N.A.
2. Open **Lunar Atlas → Photo → Base photo → Copernicus regional photos (test)**.
   For **Copernicus WAC colour + 304 ppd detail**, choose **Import local cache** and select
   `artifacts/lunar-midlatitude-pilot/overlays/copernicus-wac-304.tiles`. For **Copernicus Kaguya photo**,
   import `artifacts/lunar-midlatitude-pilot/overlays/copernicus-kaguya.tiles`. The two packages
   are about 203 KiB and 3.78 MiB. They contain their manifests. Import verifies and enables
   the chosen crop and keeps the original packages for future installs.
3. Use **Centre on Copernicus** from the same menu. For a useful illuminated comparison, set
   the Atlas to 2026-01-29 10:00 UTC. In a UTC+1 local clock that is 11:00. Once centred, switch
   between the installed choices or **Turn off regional photo** to compare with the base image.
   The test zoom cap of 19,200% is available while either crop is selected. If you turn the
   regional layer off, zoom returns to the normal limit if it was higher.
4. With Kaguya selected, compare at **Shadow intensity 0%** and at the usual intensity.
   The source shadows stay in the photo. The north polar layer can stay enabled while testing
   either Copernicus photo. A narrow feather blends the edge of the regional crop to the fallback.

The test uses imported regional packages offline. The release archive contains the plugin
code and the normal bundled assets, and the two prepared Copernicus packages remain local.

## Reproduce the comparison

From the repository on Windows, use Python with NumPy and Pillow and the .NET SDK from
`global.json`. The preparer caches bounded byte ranges of the four original WAC PDS products
in `source`. Three files are the 643/566/415 nm bands at 152 ppd and one is 643 nm at
304 ppd. All are from the `E300N3150` sector. The crop uses about 63 MiB of PDS raster
data. The NASA Moon Trek Kaguya crop uses level 10 at about 21 m/sample. The overlay sidecars
preserve source range positions, URL and hashes, including each Kaguya tile's SHA-256.

```powershell
$pilot = Join-Path $PWD 'artifacts/lunar-midlatitude-pilot'
python tools/prepare-copernicus-photo-pilot.py --out $pilot
if ($LASTEXITCODE -ne 0) { throw 'Photo preparation failed.' }
$plan = 'tests/UnphasedNina.Tests/Features/atlas/lunar-midlatitude-pilot-plan.json'
python benchmarks/lunar-atlas-benchmark.py run --profile installed --only render --plan $plan --overlays (Join-Path $pilot 'overlays') --output "$pilot/run"
```

Compare the unlit photos first, then the composite PNGs. The NASA 2025 base, 64 ppd terrain,
render geometry and shadow mask are shared across each group. The 4,800% case includes the
regional crop boundary. The 19,200% research zoom fills the frame with the test crop.
The low- and higher-Sun presets use the same observer instant and projection. The higher-Sun
preset supplies a separate `SunInstant` so every output pixel still samples the same ground.
Hermite A exercises the zero-contribution fallback. The output field called `PolarPixels`
counts pixels from the selected photo overlay, including a regional overlay in this run.
The [source archive inventory](LUNAR-ATLAS-SOURCE-ARCHIVE.md#equatorial-and-mid-latitude-options)
records the full tile layout and the distinction between source files and preview formats.

## Registration

The 152 ppd companion bands have matching PDS transforms. In two nonoverlapping longitude
windows around Copernicus, the 304 ppd red image matched the 152 ppd red at (−1.32, −1.53)
and (−1.35, −1.55), in pixels of the 152 ppd reference grid. Correlation increased from
0.21–0.23 at the label coordinates to 0.69–0.71 on the best integer offset. The fused pilot
samples the 304 ppd image at the average of these shifts, about −2.67 columns and −3.08 rows on
its finer grid. This is a relative alignment at Copernicus. It does not establish a sector-wide
offset or absolute position against LOLA.

Comparing the Kaguya edge-strength image with the 152 ppd red image gave peaks of 0.41–0.43
near (−1.9, −2.4) 152 ppd pixels. Differences in source lighting limit that comparison. Kaguya
retains its published grid and is rendered as a separate grayscale variant. Retest against
independently marked crater rims or a controlled source before mixing these images across a
larger area. The [Moon Trek layer metadata](https://trek.nasa.gov/moon/TrekWS/rest/cat/abstract?label=Kaguya_TCortho_Mosaic_Global_4096ppd)
identifies a different control network from its LOLA-registered products. The report is
`artifacts/lunar-midlatitude-pilot/registration.json`.

## Fixed-view results and source lighting

The four-scene benchmark passed. At 19,200% the output pitch was 35 projected metres per
pixel, with the observer fixed at 66.28° above the target. Times below are medians of three
warm photo-and-slope renders using prepared local caches.

| Photo variant | Sun at 2.51° | Sun at 22.44° |
|---|---:|---:|
| NASA 2025 base | 65 ms | 62 ms |
| 152 ppd WAC colour | 77 ms | 77 ms |
| 152 ppd colour with 304 ppd red detail | 78 ms | 76 ms |
| Kaguya from Moon Trek | 98 ms | 100 ms |

The shadow pass was held constant across variants at each Sun position. It took 690 ms and
854 ms, respectively. All four unlit photos were pixel-identical between the two Sun
positions. The shadow mask changed alpha over 99.38% of the viewport, with 99.28% crossing
half opacity. The Kaguya image still shows dark crater walls in the higher-Sun view. At
22.44°, the Atlas cast-shadow mask is fully clear over 94.25% of the pixels in Kaguya's
darkest decile. The shape and direction of the dark walls in the unlit image reveal source
lighting. Individual dark pixels can also be genuine albedo features.

The 152 ppd image improves the larger shapes only modestly in this crop. Adding 304 ppd red
resolves more structure around the central feature. Kaguya resolves many small craters
and sharp rims that are indistinct in either WAC variant. Its stronger source lighting
is also conspicuous. The exposure-matched top row of `copernicus-comparison.png` is for
detail comparison. The composite row retains each source's rendered tone. At Hermite A
all three regional overlays contributed zero pixels, with pixel-identical photo, slope
and composite outputs.

Artifacts are in `artifacts/lunar-midlatitude-pilot`. Use `benchmark-fixed-view/results.json`
for timings and `fixed-view-lighting.json` for the pixel checks. The fixed-view contact sheet
is `copernicus-fixed-view-lighting.png`.

## One plugin, optional regional imagery

The regional packages implement the same plugin release path and opt-in installation flow,
with fallback to the selected base photo. The test allows the 19,200% research preset while
regional imagery is active. The full `E300N3150` originals are needed if extending the WAC layer to that
entire sector. There is no need to acquire the near-global Kaguya archive for a region test.

Kaguya is practical as an on-demand tile layer. The pilot fetched 70 level-10 PNGs for
2.87 MiB total, about 42 KiB per tile. The resulting local package is 3.77 MiB.
Those are measurements for this crop. The timing table starts after data preparation.
For wider coverage, select a pyramid level by projected viewport pitch and fetch just
visible tiles. Use a user-chosen disk budget, bounded decoded-tile memory, request
deduplication and cancellation on navigation. Render the selected base photo while
tiles are missing or the service is unreachable. An offline local package uses the
same reader. Test request volume and cache behaviour on both fast and slow connections
before enabling public on-demand streaming. The [NASA WMTS documentation](https://trek.nasa.gov/tiles/apidoc/)
and [ISAS/JAXA data policy](https://www.isas.jaxa.jp/en/researchers/data-policy/) cover
the public interfaces and source attribution. Verify service usage expectations and
layer-specific attribution before offering streaming widely.

## Photo choices and overlap

Use the 304 ppd red image as brightness detail over 152 ppd RGB. The pilot uses a bounded
brightness multiplier applied to all three channels. A production fuse should use
linear-light detail with controlled gain, preserve the base colour, and match the regional
tone before blending at coverage boundaries. Users do not need a monochrome display mode
for this. A standalone monochrome red-band view, if offered, would be a separate photo
choice.

Prefer one high-detail source at each pixel. Where coverage overlaps, use the selected
regional source and fall back through WAC colour to the base photo where needed. Keep
the north and south overlays available in their own regions. Use masks and a short feather
through transition areas. Offer Kaguya as a separate photo choice with a source-lighting
label. Keep an option to view it with the simulated shading disabled, and avoid treating
it as calibrated reflectance. Do not mix Kaguya into the WAC brightness layer until the
registration and lighting differences have been resolved. Elevation and its shadow controls
remain independent from photo selection.
