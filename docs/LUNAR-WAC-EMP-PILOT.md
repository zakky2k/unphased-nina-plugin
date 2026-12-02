# WAC_EMP north polar colour pilot

Use the [lunar render benchmark](LUNAR-RENDER-BENCHMARK.md) to find out how much photographed surface
detail the 152 ppd WAC_EMP mosaic adds around Hermite A. The first implementation is an offline
benchmark input for the north cap. A successful pilot can inform the Atlas photo menu and the south
cap. The 304 ppd band and Kaguya each get their own comparison after this baseline.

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

Store the registered bands and their mask as local tiles in native polar stereographic coordinates.
Keep calibrated sample precision through conversion and interpolation, with one display conversion at
the end. Write the mask and georeferencing beside the cache so the renderer can report which source it used.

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

| View | What to check |
|---|---|
| Hermite A at 4,800% | Compare crater and ejecta texture in the unlit layer and check whether it stays visible in the final observer view. Inspect at native output size and report the fraction of visible pixels using valid WAC colour. |
| Hermite A, second lighting | Use the ephemeris to choose a visible view with a higher local Sun, record its UTC instant and Sun altitude, then repeat the pair. Look for source-image shading that persists as the simulated Sun moves. |
| North transition near 70°N | Choose a visible crop spanning 68–72°N in the shared overlap. Compare the source-weight map and RGB across the transition, watching for colour steps and gaps around missing data. |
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
