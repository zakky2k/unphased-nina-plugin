# Lunar render benchmark

The explicit test runs the Atlas's photo, slope and shadow renderers without launching N.I.N.A. It uses
the normal lunar ephemeris and perspective projection. The exported composites use the selected contrast
and shadow strength with the Atlas layer order. Labels, the render queue, and display scaling are outside
the timing. Use the same plan on Desktop and MeLE to compare machines.

## Run a benchmark

Run this from the repository on Windows with the normal plugin build dependencies available.

```powershell
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $PWD 'artifacts/lunar-render-benchmark'
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release `
  --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark' `
  --logger 'console;verbosity=detailed'
```

Set a fresh output directory for each run. By default, the source is
`%LOCALAPPDATA%\Unphased\lunar-atlas`. Set `UNPHASED_ATLAS_CACHE_FIXTURES` to use another directory
containing the converted cache files. The test copies only the requested files into a temporary directory
and writes its map selections there. Allow scratch disk space for those copies. Missing requested caches
stop the run with the precise path, so a render cannot quietly substitute a different tier.

The default plan runs Hermite A at 4,800% on 2027-03-18 19:00 UTC and Copernicus at 1,200% near sunrise.
It pairs both full-size NASA photo caches with the 64 ppd global DEM and tests polar terrain off, 120 m
and 60 m. Coarse and fine rays are each rendered with and without subpixel edge sampling at identical
mask dimensions. The ray-level horizon refinement remains on for the coarse and fine comparisons when
the production gate allows it. The final default policy tests a shorter fine reach. Add a uniform reference policy
when assessing accuracy on a small crop.

Copy the emitted `plan.json` and set `UNPHASED_LUNAR_BENCH_PLAN` to its path to tune the experiment.
It supports the UTC instant, lunar latitude and east-positive longitude, observer coordinates, zoom as a
factor (48 means 4,800%), width, height, contrast, shadow strength and repeat count. Each march policy can
set the near reach in kilometres and the stride floor as a fraction of a projected mask pixel. A
`ReferenceMetres` value runs a uniform stride for the full ray reach. For example, add
`{"Name":"dense-50m","Fine":false,"Edges":true,"ReferenceMetres":50}` to the policies. Select a smaller reference stride
on a small crop to check convergence when the reference itself may be sensitive to sampling. The same
production maximum reach and horizon model are used for every policy.

Use the cache file names from the data directory as keys. Use `bundled` for the embedded photo or
elevation, and `off`, `polar-120`, or `polar-60` for the caps. For a quick MeLE pass, trim the plan to
one scene, one photo, one terrain combination, and coarse and fine policies. A plan with a reference
march over a large bright crop can take substantially longer than an interactive render.

## Read the results

- Each scene records the local Sun altitude and azimuth, the observer's altitude above the target and
  the **projected** pitch. Close to the limb, a pixel covers more ground in the direction toward the limb.
- `results.json` is written as each combination finishes. It records individual warm render times,
  medians, total rays, terrain probes, full-shadow early exits and flagged edge pixels. A separate
  instrumented pass counts work so the counters are excluded from the timing.
- The shadow masks are black PNGs with occlusion in alpha. Shadow metrics report the mean absolute
  8-bit alpha change, percentages changing by at least 16 or 32 levels, and exact counts crossing the
  midpoint in either direction at matching on-disc pixels. Compare against coarse with the same edge
  setting. When a reference is configured, match its edge setting to the policy being assessed.
- Compare `*-photo.png` for the imagery, `*-slopes.png` for the direct terrain lighting, and the final
  composites for what an observer sees. The photos are rendered once per asset/terrain combination and
  reused for the shadow variants. Keep the viewport, source, times and observer fixed for each A/B.

The [Hermite A reference plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-render-reference-plan.json)
keeps Hermite A's projected pixel pitch and uses a smaller crop at the same instant. Point
`UNPHASED_LUNAR_BENCH_PLAN` to it to compare the 5 km and 2.5 km reaches against both 50 m and 25 m
uniform marches.

The [WAC_EMP pilot plan](LUNAR-WAC-EMP-PILOT.md) describes the registered, coverage-aware source
adapter and the matched views for the 152 ppd north polar colour comparison. Kaguya remains a
separate photographic layer experiment.
