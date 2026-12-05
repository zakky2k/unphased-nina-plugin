# Lunar render benchmark

## Standalone runner

The [benchmark folder](../benchmarks/README.md) includes the Windows launcher,
repeat controls, and the averaged run history.

From a Windows checkout with Python 3.11 or later, the SDK in
[global.json](../global.json), and the .NET 8 Desktop Runtime, run:

```powershell
python benchmarks/lunar-atlas-benchmark.py run --output artifacts/atlas-baseline
python benchmarks/lunar-atlas-benchmark.py run --output artifacts/atlas-candidate
python benchmarks/lunar-atlas-benchmark.py compare artifacts/atlas-baseline artifacts/atlas-candidate
```

The default `portable` profile uses the bundled Moon data for the fixed photo
and shadow matrix, globe presentation, the globe shadow probe, and elevation
sampling. The `installed` profile adds the display-mode matrix, detailed photo and
WAC passes, daylight gating, GPU relief and photo rendering, and tile reuse. It uses the local Atlas
cache by default. `--cache` selects a different cache root, `--plan` takes any
render plan below, and `--only` selects one workload at a time and can be
repeated. `--wac-source` adds an offline WAC cache-build measurement.

For a shadow change, the `globe-shadows` workload times the live globe terminator
preview, terrain shadow reprojection during rotation, and the settled terrain mask.
It also times the globe photo, detailed
shadow reference, and their combined cost on the same fixed camera. The
`globe-motion` workload measures the WPF presentation baseline and the Earth-facing
CPU shadow reference.

```powershell
python benchmarks/lunar-atlas-benchmark.py run --only globe-shadows --output artifacts/atlas-shadow-before
```

Each run saves `report.html`, `benchmark.json`, and detailed logs. Automatic
captures keep the render and motion preview images for the two newest runs.
Use `--output` to keep all files from a named capture. A repeated command uses
a new subfolder when its output path contains a previous result. To compare
machines, import each completed `benchmark.json` or the whole results directory
on the same computer. `compare`
selects one reference run per machine and uses the matching conditions and input
digests to select runs from the history. Lower milliseconds and higher frames per
second indicate better performance. For comparable presentation results, use the
same refresh rate and run in an interactive Windows session with N.I.N.A. closed.

## Full display-mode sweep

```powershell
python benchmarks/lunar-atlas-benchmark.py run --profile installed --only display-modes --output artifacts/atlas-display-comparison
```

The sweep opens the Atlas control in a test window and measures three warm redraws
for each combination of **Atlas**, **Photo**, **Globe view** and **Globe photo**, with
**Full-resolution shadows** off and on, at full disk and each mode's maximum zoom.
The viewport is 1,280 × 1,024 pixels. Maximum-zoom views are centred on Copernicus.
Both acceleration profiles replay the
same UTC times and installed data. CPU-only uses software presentation and disables
both Atlas GPU renderers. GPU-enabled allows WPF hardware presentation and records
which photo, shadow, and slope calculations completed on the GPU.

The overview time ends when the replacement disk and its initial mask are ready.
The settled time includes viewport refinement and the normal delay before it runs.
Warm-up draws and initial GPU preparation precede measurement. The globe modes
use a 512-pixel terrain mask for both shadow settings. Their rotation throughput is
in the separate `globe-motion` workload.

`display-modes/report.html` pairs CPU and GPU settled medians. `display-modes/display-modes.json`
contains the individual samples, viewport and mask sizes, and completed GPU work.

## Major-release baseline

Use the full installed profile for each major release. Set the release version
and the saved run folder for the previous major release in the example.

```powershell
$releaseVersion = '0.12.0.0'
$previousRun = 'artifacts/previous-major-benchmark'
$output = "artifacts/release-benchmarks/$releaseVersion"
python benchmarks/lunar-atlas-benchmark.py run --profile installed --output "$output/run"
python benchmarks/lunar-atlas-benchmark.py compare $previousRun "$output/run" --output "$output/comparison"
```

- Record the version, source revision, assembly SHA-256, machine, GPU driver,
  refresh rate, and selected photo and terrain caches. Keep the fixture views
  and cache inputs fixed for the comparison.
- Retain the [full display-mode sweep](#full-display-mode-sweep). Report the
  median overview and settled times, actual GPU compute use, and shadow raster
  sizes alongside the stage timings and globe presentation measurements.
- Use matching workload input hashes, measurement names, and units for
  release-to-release deltas. Report changes in inputs and any skipped or failed
  workloads alongside the matching results.
- Record installed and completed Kaguya product counts at benchmark time and at
  report time. Map the installed footprints and label the scenes and zooms that
  use Kaguya. Include the latest brightness calibration and tile-seam checks
  when coverage has expanded. [Kaguya registration and calibration](LUNAR-KAGUYA-ROLLOUT.md#cache-all-downloaded-products)
- Save one versioned report with the display-mode results, stage timings, previous
  run comparison, and coverage snapshot. Keep the run and comparison folders with
  their JSON, raw samples, logs, and replay plan for the next major release.

### Desktop and MeLE comparison

Run the portable display sweep on the MeLE Quieter from the same source
snapshot as the desktop run, including any uncommitted benchmark changes.
Use the [standalone runner prerequisites](#standalone-runner) and an interactive
Windows session. The sweep uses bundled Moon data and software rendering. It
times all four modes at full disk and each mode's maximum for the bundled
assets, with low and high shadow detail.

```powershell
python benchmarks/lunar-atlas-benchmark.py run --profile portable --only display-modes --display-cpu-only --repeat 3 --wait-for-idle 120 --conditions 'Quiet desktop'
```

Transfer the completed `benchmark.json` from each run and import it into the
desktop history. Choose a run from each machine to select the conditions to
compare. The example uses the captures already saved for the 0.11.26.7 report.

```powershell
$releaseFolder = 'artifacts/lunar-atlas-0.11.26.7-report-20261205'
$desktopRun = "$releaseFolder/desktop-portable"
$miniPcRun = "$releaseFolder/mele-portable-20261205-141822"
$releaseReport = "$releaseFolder/report.html"
python benchmarks/lunar-atlas-benchmark.py compare $desktopRun $miniPcRun --update-report $releaseReport
```

The report pairs the average of the settled CPU medians for each case and shows
how long the MeLE took relative to the desktop. It also shows the desktop's
GPU-enabled times if the matched desktop runs include them. Omit `--display-cpu-only` on the
desktop to measure both profiles. The comparison requires the full set of 16
CPU cases and a matching workload input hash. For a comparison with installed
imagery, give both runs the same prepared cache via `--cache` and retain the
corresponding CPU-only reference.

## Render matrix and custom plans

The explicit test runs the Atlas's photo, slope and shadow renderers without launching N.I.N.A. It uses
the normal lunar ephemeris and perspective projection. The exported composites use the selected contrast
and shadow strength with the Atlas layer order. Labels, the render queue, and display scaling are outside
the timing. Use the same plan on Desktop and MeLE to compare machines.

## 1. Smoke-test the harness

From the repository root on Windows, use the .NET SDK pinned in [global.json](../global.json) and
the .NET 8 Desktop Runtime. Start in a fresh PowerShell session. This example uses bundled data
and needs no Atlas downloads.

```powershell
$run = Join-Path $PWD ('artifacts/lunar-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$env:UNPHASED_LUNAR_BENCH_PLAN = "$run-input.json"
$env:UNPHASED_LUNAR_BENCH_OUTPUT = $run
New-Item -ItemType Directory -Force (Split-Path $run) | Out-Null
@'
{
  "Scenes": [
    { "Name": "copernicus", "Instant": "2026-01-27T12:00:00Z", "Latitude": 9.62,
      "Longitude": -20.08, "Zoom": 12, "Width": 256, "Height": 160 }
  ],
  "Elevation": ["bundled"],
  "Photos": ["bundled"],
  "Caps": ["off"],
  "Policies": [
    { "Name": "coarse", "Fine": false, "Edges": false },
    { "Name": "fine", "Fine": true, "Edges": false }
  ],
  "Repeats": 1
}
'@ | Set-Content -LiteralPath $env:UNPHASED_LUNAR_BENCH_PLAN -Encoding utf8

dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release `
  --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark' `
  --logger 'console;verbosity=detailed'
if ($LASTEXITCODE -ne 0) { throw 'Lunar benchmark failed.' }

$report = Get-Content -Raw (Join-Path $run 'results.json') | ConvertFrom-Json
if (@($report.Results).Count -ne 1 -or @($report.Results[0].Shadows).Count -ne 2) {
    throw 'Expected one terrain combination and two march policies.'
}
$report.Results[0].Shadows | Select-Object Policy, MedianMs, Probes
Get-ChildItem -LiteralPath $run -Recurse -Filter '*.png' | Select-Object -ExpandProperty FullName
```

Expect one passing explicit test, the resolved `plan.json`, one terrain combination in
`results.json`, and six PNGs under `copernicus/bundled/off`. Keep the fully qualified filter.
The normal test suite skips explicit benchmarks.

## 2. Run a real-data comparison

Pick an experiment and set its inputs before running the test.

| Experiment | Inputs |
|---|---|
| Standard march and terrain matrix | Clear `UNPHASED_LUNAR_BENCH_PLAN` to use the default. Requires both full-size NASA photos, the 64 ppd DEM, and both LOLA cap pairs. |
| March accuracy | Set `UNPHASED_LUNAR_BENCH_PLAN` to the [Hermite A reference plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-render-reference-plan.json). Requires the caches named in the plan. |
| WAC_EMP north colour | Set `UNPHASED_LUNAR_BENCH_PLAN` to the [WAC_EMP preset](../tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-pilot-plan.json). Prepare the overlay using the [WAC_EMP cache instructions](LUNAR-WAC-EMP-PILOT.md). Set `UNPHASED_LUNAR_BENCH_OVERLAYS` to the directory containing the matching WAC `.tiles` and `.json` files. Requires the 2025 NASA photo, 64 ppd DEM, and 120 m north and south terrain caches. |
| Custom comparison | Copy an emitted `plan.json`, change the relevant fields, and set `UNPHASED_LUNAR_BENCH_PLAN` to its path. Start with one scene and one combination before expanding the matrix. |

```powershell
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $PWD ('artifacts/lunar-render-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release `
  --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark' `
  --logger 'console;verbosity=detailed'
if ($LASTEXITCODE -ne 0) { throw 'Lunar benchmark failed. Check the first error and any partial report.' }
Get-Item (Join-Path $env:UNPHASED_LUNAR_BENCH_OUTPUT 'results.json')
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
elevation, and `off`, `polar-120`, or `polar-60` for the caps. For a quick hardware check, trim the plan to
one scene, one photo, one terrain combination, and coarse and fine policies. A plan with a reference
march over a large bright crop can take substantially longer than an interactive render.

## 3. Read the results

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
adapter and the matched views for the 152 ppd north polar colour comparison. Use the plan's
`Overlays` list and `UNPHASED_LUNAR_BENCH_OVERLAYS` to select the local pilot cache even when
it is stored separately from installed Atlas caches. The report includes the sidecar and
coverage metrics. Kaguya remains a separate photographic layer experiment.

## 4. Replay checklist for people and agents

1. Record the question to test, the Git revision and any uncommitted changes, machine, preset,
   cache directories and intended A/B difference. Use a fresh output directory and keep the original
   run intact.
2. Keep the UTC instant, observer, viewport and other inputs fixed within each A/B. Compare photo
   variants using the same march policy. Compare march variants at the same edge setting. For
   timing runs, use at least three repeats and record medians for photo plus slope and shadows
   separately.
3. Check that the exact explicit test passed and that `Results` contains every requested
   scene × elevation × cap combination. Each combination should contain the requested policies
   and photo variants. A partial report can exist after a failed test. Use the first error to
   correct the missing cache or invalid preset and retry in a fresh directory.
4. Inspect the matching PNGs at native size. For WAC, check the photo, final composite and
   `*-polar-weight.png` together. Confirm visible coverage in the polar views and zero coverage
   with unchanged photo bytes in the Copernicus control. For march quality, use alpha mask
   differences and the small-crop dense reference as well as timings.
5. Link `plan.json`, `results.json` and the relevant PNGs in the handoff. State whether the run
   measured the renderer or the live N.I.N.A. viewport. Follow the [current Desktop-first scope](HANDOFF.md)
   before scheduling runs on a second machine.
