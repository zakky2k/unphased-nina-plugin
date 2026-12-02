# WAC_EMP north polar colour pilot

Use the [lunar render benchmark](LUNAR-RENDER-BENCHMARK.md) to find out how much photographed surface
detail the 152 ppd WAC_EMP mosaic adds around Hermite A. The first implementation is an offline
benchmark input for the north cap. A successful pilot can inform the Atlas photo menu and the south
cap. The 304 ppd band and Kaguya each get their own comparison after this baseline.

## Implementation status

The three canonical inputs are verified. The converter, polar sampler and benchmark overlay are
implemented. The first cache is 92,834,000 bytes across 361 tiles. The fitted colour match uses
359,771 valid samples in the overlap and red, green and blue gains of 1.0129, 1.0044 and 1.0095.
The [implementation handoff](LUNAR-WAC-EMP-PILOT-HANDOFF.md) records the completed four-view
comparison. Both Hermite views show more photo detail and the Copernicus control is pixel-identical.
Remaining gates for a user-facing layer are independent registration, native-size inspection of
fallback boundaries and performance on MeLE.

The pilot uses **4655.0, 4655.0** in edge coordinates with pixels centred at index + 0.5. This
follows the one-based sample origin in the PDS description, with the north orientation verified
against terrain. The empirical subpixel registration is still uncertain. Earlier correlations that
peaked at the edge of the search window are kept as diagnostics. [LROC RDR projection equations](https://pds-imaging.jpl.nasa.gov/documentation/LROC_SOC_RDR_SIS_Spec_4_v1-2.pdf#page=35)

## 1. Acquire and inspect the three source bands

Use the north polar stereographic RDRs. They share the published 60–90°N extent and 200 m/pixel map
scale. Assign 643 nm to red, 566 nm to green and 415 nm to blue, matching the current SVS channel
assignment. The LROC pages list about 331 MB for each PDS IMG and 83 MB for each supplemental TIFF.
Budget roughly 1 GB for the three canonical IMG files, plus conversion space. The three supplemental
TIFFs total about 249 MB and are useful for a preview. Use their samples for the scored comparison
only after checking the conversion and coverage against the canonical products.
[Red RDR](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_643NM_P900N0000_152P) ·
[Green RDR](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_566NM_P900N0000_152P) ·
[Blue RDR](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_415NM_P900N0000_152P) ·
[NASA SVS source description](https://svs.gsfc.nasa.gov/4720/)

- Keep the attached or detached PDS labels and record product IDs, URLs, actual sizes, SHA-256 hashes
  and citation text in the fixture manifest. Confirm that the archive's terms cover the intended
  distribution method before bundling or hosting derived tiles.
- Read the registered transform and sample metadata from each label. Check projection, reference
  radius, longitude convention, pixel origin, dimensions, sample format, scaling and special values.
  Register all three bands to one pixel grid if their transforms differ. Use asymmetric lunar
  landmarks to verify rotation, mirror direction and pixel registration. The LOLA cap coordinates
  are an independent comparison, so derive the WAC transform from its own product metadata.
- Build per-band valid-data masks from documented special values and any available coverage
  products. Record valid RGB only where all three bands are usable. Dark reflectance is a valid
  sample when supported by the source. Report coverage by latitude, including around Hermite A.
  The nominal polar extent describes the product footprint and can include missing pixels.

## 2. Add a benchmark photo input

The pilot stores locally tiled **8-bit sRGB RGBA** in native polar stereographic coordinates. Alpha
carries the joint source mask and the sidecar carries the input hashes, transform and colour match.
The renderer mixes the two photo sources in linear light. Source storage and per-source bilinear
sampling are still limited by the 8-bit pilot cache. Carrying higher precision through both stages
is a future refinement if the comparison shows a need for it.

Add a photo-source override to `LunarAtlasRenderer.RenderWithSlopeLighting` using the existing
production photo path. The current [photo sampler](../src/UnphasedNina/Features/atlas/LunarAtlasRenderer.cs)
addresses equirectangular textures by longitude and latitude. The override should project that same
surface position into the WAC cap, sample the three bands through their validity mask and blend the
result with the selected NASA 2025 base photo. Keep source selection, cache validation and
diagnostic exports in the [benchmark fixture](../tests/UnphasedNina.Tests/Features/atlas/LunarRenderBenchmark.cs)
for the pilot. Preserve the existing default photo path for callers without an override.

- Use the NASA base wherever WAC RGB coverage is missing and outside its footprint. Mask bilinear
  taps and feather the valid contribution around holes so fill values cannot become dark borders.
- Use valid overlap around **62–68°N** to estimate one robust colour and exposure match against the
  base. Start with a **68–72°N** latitude transition. Blend in linear light and apply one shared
  display transform. Record the overlap samples, coefficients and transition limits. Keep the
  parameters fixed across benchmark views. At zero WAC weight, return the existing NASA sample
  through the current photo path so the control remains byte-identical.
- Register a separate photo key such as `wac-emp-north-152` in the benchmark plan. Make missing
  requested pilot tiles a preflight error. Write the actual input fingerprints to the run report.
  Render the existing base and the WAC composite with the same production slope-lighting call and
  identical cast-shadow mask. Export unlit photo, slope-lit photo, final composite and a map of WAC
  contribution. Time the photo path and cache preparation separately from shadows.

Before the real-data run, use a small synthetic polar fixture to test channel order, pixel-centre
registration, sampling across a tile edge, and the fallback at invalid samples and outside the cap.
Use several real landmarks to confirm the same transform against the source map.

## 3. Run matched views

Use NASA 2025 with the WAC override off and on. Hold the 64 ppd global DEM, LOLA 120 m caps, 5 km
fine march with edge sampling, north-up orientation, contrast and shadow intensity fixed. Reuse
the same shadow mask within each pair. The Hermite anchor from the current desktop run is
**2027-03-18 19:00 UTC, Prague observer, 87.9403°N, 51.0219°W, 4,800%, 1024 × 640**.
Begin with the settings from the emitted benchmark plan.

From the repository root, create a cache from the local sources and then run the
[checked-in plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-pilot-plan.json).
Use fresh paths for each comparison. The normal Atlas caches remain in their installed directory.

```powershell
$pilot = Join-Path $PWD 'artifacts/wac-emp-north-152'
$sourceArchive = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'
python tools/prepare-wac-emp-polar.py --sources "$sourceArchive/north-152" `
  --stages inspect,match,convert --use-label-geometry `
  --out "$pilot/cache-label-origin" --key wac-emp-north-152 `
  --state "$pilot/pilot-state.json" --report "$pilot/pilot-conversion.json"
$env:UNPHASED_LUNAR_BENCH_PLAN = Join-Path $PWD 'tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-pilot-plan.json'
$env:UNPHASED_LUNAR_BENCH_OVERLAYS = Join-Path $pilot 'cache-label-origin'
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $pilot 'benchmark'
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release `
  --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark'
```

| View | What to check |
|---|---|
| Hermite A at 4,800% | Compare crater and ejecta texture in the unlit layer and check whether it stays visible in the final observer view. Inspect at native output size and report the fraction of visible pixels using valid WAC colour. |
| Hermite A, second lighting | 2026-06-04 11:15 UTC gives a 3.61° local Sun and a 5.58° observer altitude. Look for source-image shading that persists as the simulated Sun moves. |
| North transition near 70°N | Use the same higher-Sun instant at 70°N, 30°W and 1,600% zoom. Compare the source-weight map and RGB across the transition, watching for colour steps and gaps around missing data. |
| Copernicus control | Use the existing preset. The WAC override should contribute zero pixels and produce the same photo and shadow bytes as the base run. |

Use three warm timed renders per variant and preserve the plan, input manifest, output PNGs and
timings. Assess crispness after matching exposure. A difference score alone cannot separate genuine
structure from colour, seams or residual baked shadows. Save aligned crops at a few identifiable
features and accompany them with the valid-data map.

## 4. Decide whether to extend the pilot

Advance if the Hermite pair adds identifiable detail on covered ground, the second illumination view
shows acceptable residual source shading, and the transition and hole boundaries look clean. Require
unchanged shadow masks, an identical Copernicus control, and measured cache size, photo render time
and memory use before choosing defaults. Keep the fallback visible in the contribution diagnostic.
Document any failed checks in [HANDOFF.md](HANDOFF.md) and fix those before expanding coverage.

If the north pilot passes, repeat the coverage and alignment checks for the south cap. Then test
the 304 ppd 643 nm band on top of the accepted 152 ppd colour as a separate luminance variant.
Evaluate Kaguya separately as a photographic layer using the same view presets.

## Independent registration

Use the original 643 nm IMG so cache quantization, RGB balancing and rendered illumination
cannot affect the measurement. Check position against NASA Moon Trek's
[LOLA-registered LROC NAC Average Merge](https://trek.nasa.gov/moon/TrekWS/rest/cat/abstract?label=LRO_NAC_AvgMosaic_NPole855_1mp)
and repeat against the
[Chang’e-2 north orthomosaic](https://trek.nasa.gov/moon/TrekWS/rest/cat/abstract?label=CE2_OrthoMosaic_7m_NP).
NAC is imaging from a separate camera registered to the LOLA DEM. Chang’e-2 provides a second
sensor with its own illumination and registration. The initially attempted PDS controlled 1 m NAC
archive read was rate-limited. The executed check uses the two listed Moon Trek products as served.

1. Read the WAC IMG label and use the north polar stereographic grid on a 1,737.4 km sphere.
   The offsets are 4654.5 in zero-based sample-index coordinates, or 4655.0 in the renderer's
   edge coordinates. Pull the Moon Trek tile matrix scale and top-left corner from WMTS
   capabilities. Sample the reference at a 5 × 5 grid within each 200 m WAC pixel and use
   the mean when at least 20 reference samples are valid.
2. Compare eight 112 × 112 windows. Seven were chosen for geographic spread and contiguous
   WAC red coverage using only the WAC validity mask. Hermite A is the fixed benchmark anchor.
   Search ±5 WAC pixels in both axes. Correlate high-pass brightness and edge strength
   on the same valid support for all offsets in each search. Brightness serves as a photometric
   check because differing source lighting can shift bright and dark areas. Fit a quadratic
   near an interior peak on the correlation surface for the fractional offset.
3. Keep the sample count and peak strength. Flag insufficient common coverage below 500 samples,
   peaks at the search limit, and unstable fits. Compare the 9- and 17-pixel edge filters,
   the ±2-pixel sensitivity search, and the two NAC tile resolutions. Known synthetic shifts
   of zero, (+0.5, −0.75) and (−0.6, +1.25) WAC pixels came back within 0.022 pixels per axis.
   This checks the estimator and its sign on known data. Real accuracy depends on repeatability
   across geographic windows and references.

Run on Desktop with Python, NumPy and Pillow. The first run downloads the public reference tiles.
Later runs reuse the cached PNGs and WMTS capabilities. The JSON records the original WAC SHA-256,
reference tile hashes and the per-window results. Use the same `--out` for the three runs.

```powershell
$pilot = Join-Path $PWD 'artifacts/wac-emp-north-152'
$wac = Join-Path $pilot 'sources/WAC_EMP_643NM_P900N0000_152P.IMG'
$out = Join-Path $pilot 'registration'
python tools/verify-wac-emp-registration.py --wac $wac --out $out
python tools/verify-wac-emp-registration.py --wac $wac --out $out --level 8
python tools/verify-wac-emp-registration.py --wac $wac --out $out --layer CE2_OrthoMosaic_7m_NP
```

The [Desktop handoff](LUNAR-WAC-EMP-PILOT-HANDOFF.md#independent-north-registration-and-desktop-replay)
records the result. Two NAC patches support around one row of offset while others differ.
Chang’e-2 gives no independent support for the same translation. The Desktop pilot retains the
label-derived origin. Any future adjustment should reproduce across withheld patches with useful
overlap and preserve alignment in the benchmark views. Finish plugin integration and the live
Desktop N.I.N.A. check before any MeLE work.

## Plugin check

1. Install the same plugin release ZIP on any supported machine.
2. Open the Atlas in Photo mode and select **Base photo → WAC_EMP north polar colour →
   Download north polar colour**. Read the confirmation and choose **Download** to fetch and verify
   the original three bands. Use **Verify and install local IMG files** if those originals are
   already in the Atlas cache folder. **Import local cache** also accepts the prepared archive
   with its embedded manifest. A successful install enables the layer.
3. Center on Hermite A near `2027-03-18 19:00 UTC` or `2026-06-04 11:15 UTC`. At high zoom,
   toggle the layer through Base photo without moving the viewport. Keep the 2025 NASA base photo,
   terrain and shadow settings fixed. Look at rims and colour transitions around missing WAC
   coverage, then check a view near 70°N. Confirm that Copernicus looks the same with either setting.
4. Restart N.I.N.A. once to check that the choice persists. Turn the layer off to return to the
   selected base photo. **Remove cache** frees the imported copy. Report any visible seam, shifted
   rim or extra delay, together with the date, zoom and a screenshot if practical.

## Release download workflow

The north WAC_EMP map is offered through **Base photo** using the same user-initiated download flow as the
other Atlas maps. Selecting a download opens the existing confirmation dialog. Show the data
source and credits, download size, required free space, resulting cache size, and coverage.
Provide the public download link, its copy-to-clipboard button, and the copyable local Atlas
cache path for manual retrieval. Begin transfer only after confirmation and use the existing
progress and cancellation controls. Verify the input before installation and preserve the
previous cache if installation fails. The map stays optional.

The [local source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md) provides originals, checksums and test
inputs. Release downloads use public URLs and the plugin's native converter. Python is used
for pilot and registration experiments.

## Prepare the next sources

Save original IMG downloads in the [source archive](#original-download-archive). Keep the
published filenames and use the cache output directory for generated files.

The 152 ppd south labels were checked with an 8 KiB range read per file. All three are
9,312 × 9,312 polar rasters, with a −90° projection center, 200 m/pixel and 4654.5 line and
sample offsets. The south row direction and actual terrain alignment still need a separate check.
The north 304 ppd red label specifies 18,669 × 18,669 pixels, a 99.747863 m/pixel grid and 9334.5
offsets. Read these values independently when mapping it onto the 152 ppd grid.
The sampled headers are in `artifacts/wac-emp-next/labels`.

| Order | File for the owner to fetch from LROC PDS | What to test before integration |
|---|---|---|
| 1 | [South 643 nm IMG](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_643NM_P900S0000_152P) | Save the original name in the source archive's `south-152` folder. This one band is enough to hash the source, verify hemisphere orientation and check registration on independently chosen south-pole patches before downloading the other channels. |
| 2 | [South 566 nm IMG](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_566NM_P900S0000_152P) and [South 415 nm IMG](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_415NM_P900S0000_152P) | Fetch once the red check is useful. Compare band alignment and common valid coverage. Convert RGB, then render the same southern scenes with and without WAC. Inspect the 68–72°S blend, holes, and an out-of-cap control. |
| 3 | [North 304 ppd 643 nm IMG](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_643NM_P900N0000_304P) | Compare on the north first. Resample 304 ppd red into the 152 ppd grid for an overlap and registration check, then use an A/B to see whether adding fine luminance improves rims without adding halos, colour fringes or residual source shading. |

Use the PDS IMG download for label and valid-data values. Each southern band is about 331 MiB.
The north 304 ppd IMG is about 1.30 GiB. Keep the original file and report its full local path
after download. Later, test one equirectangular WAC colour tile before committing to the
worldwide download. Evaluate one Kaguya orthophoto region in a separate A/B before selecting
a wider mosaic. The [USGS Kaguya archive](https://stac.astrogeology.usgs.gov/docs/data/moon/kaguyatc_dtms/)
documents registered regional inputs and their derived orthoimages.

## Original download archive

On Desktop, the archive is `Documents\Lunar Atlas Source Archive\LROC\WAC_EMP`. It sits outside
the Git repository. Keep the PDS original IMG files in `north-152` and `south-152` as appropriate.
Store converted tiles, reports and partial downloads elsewhere. The three north originals were
copied from the pilot working directory and verified against the source hashes in the conversion
manifest. The working copies were kept for existing harness commands.

The downloads below come from the LROC archive, PDS volume `LROLRC_2001`, directory
`DATA/MDR/WAC_EMP`. Each hash is SHA-256 of the entire original IMG.

| Original filename and direct download | Archive folder | Bytes | SHA-256 |
|---|---|---:|---|
| [WAC_EMP_643NM_P900N0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_P900N0000_152P.IMG) | `north-152` | 346,890,624 | `32a6d6f4aa6bb3fe6d7a4797ffb0dd7928ceb3c34bd4ecfc725a4cea3d0359f4` |
| [WAC_EMP_566NM_P900N0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_P900N0000_152P.IMG) | `north-152` | 346,890,624 | `eeb92e224ef12c90199700f4478d94ed70d40f5e7a550fe2f5476267714e0103` |
| [WAC_EMP_415NM_P900N0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_P900N0000_152P.IMG) | `north-152` | 346,890,624 | `a1acf452f4361c8f30600ba69d9e3ca33b21a0daa32628296d59bbf045dd631a` |
| [WAC_EMP_643NM_P900S0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_P900S0000_152P.IMG) | `south-152` | 346,890,624 | `9f462ed9147461c78ee5e76c197bc189589d8fbd699bcb8f73ce7cd952af683d` |
| [WAC_EMP_566NM_P900S0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_P900S0000_152P.IMG) | `south-152` | 346,890,624 | `3790178f0ad063e9113bba07e4977f45ec89d2bac38510ce5c7ef73ef4106b00` |
| [WAC_EMP_415NM_P900S0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_P900S0000_152P.IMG) | `south-152` | 346,890,624 | `9c2b29d509c9ce113cd3f81d0c00ba840e8e4d2289eaa919f9aebef3ee2a9972` |
| [WAC_EMP_643NM_P900N0000_304P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_P900N0000_304P.IMG) | `north-304` | 1,394,200,920 | `89cf310aa0b3c66233dc4906c54fd090df52d8e4d67620164b4a091d8cb6137e` |

For each later download, add the exact filename, direct source URL, archive folder, measured byte
count and full-file SHA-256 before conversion. Keep the source archive when clearing build or
benchmark artifacts.

The [base photo and elevation source inventory](LUNAR-ATLAS-SOURCE-ARCHIVE.md) records the SVS TIFFs
and the original LOLA polar grids and their labels.
