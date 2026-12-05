# Lunar Atlas globe and acceleration benchmark

**Globe view** opens the vector map. **Globe photo** uses the same rotating camera
with a 512-pixel photo while moving and restores a 1024-pixel overview and the available
close-up tiles on release. The globe limits zoom to 12× in vector mode or 24× in photo
mode. Labels, the grid and catalogue rims return when rotation stops. **Fit** restores
the previous Earth-facing mode and resets zoom.

The global LOLA elevation grids cover both hemispheres and the polar caps add finer terrain.
The bundled vector catalogue has 9,031 entries, including 2,376 beyond ±90° longitude.
Named features and the optional Robbins catalogue project on either side. Both globes
use the Sun position at the Atlas's selected UTC date and time. During rotation the
renderer projects the last completed 512-pixel terrain mask onto the new camera. A
geometric terminator fills in newly visible ground until the settled view gets a fresh
terrain mask with cast shadows and grazing sunlight. Pan and zoom reuse the disk mask
while the camera and Sun stay fixed. **Shadow intensity** controls the mask on screen and in print.

## Automatic GPU acceleration and photo cache budget

Starting with 0.11.26.0 Beta, eligible zoomed Earth-facing Photo views use
GPU acceleration for photo projection, terrain lighting and viewport cast
shadows by default. Windows must expose a dedicated hardware adapter at
Direct3D feature level 11 or higher with a readable local memory budget. The
same Direct3D shader is used across GPU vendors. The renderer uses the CPU
while the GPU prepares, on systems without an eligible adapter, and when
the available budget is too small for the render.

Switching between a photographic and vector view releases the GPU photo and
relief caches before rendering the new mode. Earth-facing Photo prepares fresh
GPU resources when acceleration is enabled.

In **Options → Unphased Nights → Lunar Atlas Defaults**, the photo and relief
switches both allow CPU rendering on demand. A reported device removal, reset,
hang or internal driver error switches off the affected option and saves it.
Re-enable the option to try the device again. New installs and upgrades from
0.11.25.0 start with both switches on. The earlier opt-in versions wrote the
same off value for a fresh install and for a manual opt-out.

The viewport tile array and retained tile banks share the local DXGI budget
after other N.I.N.A. allocations, including WPF and terrain. On a card with
at least 8 GiB of dedicated memory and at least 4 GiB available for this cache,
it can use up to 85% of that room and reserves at least 768 MiB. In tighter
conditions it can use up to 75%. The cache grows in 64 MiB blocks and checks
the budget while rendering and when idle. Returning to terrain can copy tiles
from a retained bank to the viewport array on the GPU. Windows can lower this
budget while the plugin is open. A render that falls back due to insufficient
memory can try the GPU again after a short cooldown. [DXGI memory budgeting](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_4/nf-dxgi1_4-idxgiadapter3-queryvideomemoryinfo) · [Direct3D 11 resource limits](https://learn.microsoft.com/en-us/windows/win32/direct3d11/overviews-direct3d-11-resources-limits)

When GPU Photo is ready, Atlas can prepare a margin of 14% or 24% per edge at
the viewport's pixel density, depending on local memory. Full-resolution GPU
shadows also prepare a margin. Atlas retains completed photo and shadow crops
in separate, bounded histories and reuses them when returning to a matching
view within the same scene. A GPU request that cannot complete the expanded
crop retries at the visible size. The older shadow mask stays in place during
that work.

GPU Photo prepares fine imagery through the terrain twilight band. Its fade
finishes at the same terrain-based sunlight limit used by the cast-shadow
renderer, with an outer cap of 15° of solar depression. The shadow mask
determines which peaks and ridges are illuminated.

The desktop RTX 4090 reported 23,370 MiB of local DXGI budget. Photo frames
had roughly 17 GiB of photo cache headroom. The two 1,400% views in the
cross-disk replay loaded 439 distinct tiles and allocated 768 MiB. The return
to Sinus Iridum took 7.4 ms and reused all 263 required tiles, 119 from a
retained bank. The warm photo medians were 14.5 ms at 1,400% and 16.3 ms at
2,200%. The shader and cache release probe passed on the RTX 4090 and integrated
AMD Radeon. Automatic selection excluded the integrated AMD adapter. Intel's
probe requires an Intel GPU. The run is in `artifacts/lunar-gpu-auto/replay-final.log`.
[Direct3D unified memory detection](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/ns-d3d11-d3d11_feature_data_d3d11_options2)

```powershell
$bench = 'UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark'
dotnet test tests/UnphasedNina.Tests -c Release --filter "FullyQualifiedName=${bench}.CheckAutomaticPhotoAdapterSelection|FullyQualifiedName=${bench}.PhotoShaderRendersOnSelectedHardware|FullyQualifiedName=${bench}.PhotoCacheReusesTilesAfterCrossDiskPan" --logger 'console;verbosity=normal'
```

## Deep-zoom Photo GPU benchmark

The 0.11.22.0 benchmark used **GPU acceleration for deep-zoom Photo relief**,
the LOLA 64 ppd elevation map and **Full-resolution shadows**. The shadow and
slope passes use the chosen polar DEM when installed. The current automatic GPU
option also applies to eligible viewport shadows at the standard resolution.

On the RTX 4090, the 64 ppd DEM and two 60 m caps occupy about 1.36 GiB of GPU
texture storage. The measured cold setup took 11–14 seconds, including opening,
decompressing and uploading terrain plus shader creation. Preparation starts in
the background on Earth-facing Photo entry. Warm timings include GPU readback.

| Replay | Size | CPU shadows | GPU shadows | Shadow `≥16/255` error |
|---|---:|---:|---:|---:|
| Copernicus daylight | 768 × 512 | 1.63 s | 6.4 ms | 0.004% of pixels |
| Hermite daylight | 768 × 512 | 3.34 s | 7.1 ms | 0.098% |
| Hermite twilight | 768 × 512 | 6.04 s | 14.0 ms | 0.119% |
| Hermite twilight | 1536 × 1024 | about 20 s | about 30 ms | 0.135% |

These are render-stage measurements with the installed WAC tiles and the same
terrain on both sides. The day-lit Hermite detail photo took a median 177 ms with
CPU slopes and 88 ms with GPU slopes, including sampling and readback. The
mean rendered channel error was 0.003/255 for that crop with CPU photo
projection. WPF presents the returned bitmap.
Globe motion, cache building and the live N.I.N.A. click-to-settled interval
have separate benchmarks.

```powershell
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarGpuViewportPrototype.CompareNativeElevationShadowRayMarch' --logger 'console;verbosity=normal'
```

## Run the presentation benchmark

The [standalone runner](LUNAR-RENDER-BENCHMARK.md#standalone-runner) collects the
presentation, photo and shadow benchmarks in one run and compares results from
matching inputs. Use `--only globe-motion` for the WPF presentation and CPU
shadow reference, or `--only globe-shadows` to measure the live globe masks and the
detailed shadow reference on a fixed camera.

Atlas keeps the last completed shadow crop in lunar coordinates during a pan,
zoom or quality change. The disk mask covers the area around the crop while
the replacement is calculated. For a different camera or Sun, the old frame
stays visible until the new frame and its preview mask are ready to display
together.

Run in the Windows desktop session with the monitor refresh rate fixed. Select and record
the same Atlas photo, elevation and polar tier for repeated runs. Close N.I.N.A. while
benchmarking to avoid other Atlas work. The test opens a small window for each measured
presentation mode and writes its results in the chosen folder.

```powershell
$env:UNPHASED_LUNAR_ACCEL_OUTPUT = Join-Path $PWD 'artifacts/lunar-acceleration'
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.MeasureGlobePresentationAndCompareShadowBackend' --logger 'console;verbosity=normal'
```

**Globe.** `globe-motion.json` reports composition-paced frame rate and median and
95th-percentile frame intervals. Each run uses the same 48 camera steps after warmup and
tests both the vector and 512-pixel photo previews. WPF **Default** permits hardware
composition. **SoftwareOnly** forces software composition for the benchmark window.
Both use the production CPU projection and texture sampling. The numbers are from the
controlled benchmark window and will vary with the monitor and the rest of the N.I.N.A. UI.

**Shadows.** The harness records the current CPU ray marcher on a fixed 1024 × 640
Hermite A crop at 48×. It writes the input IDs, SHA-256 digests and viewport in
`shadow-case.json`, the CPU mask in `cpu-shadow.png`, and three timings in
`shadow-timing.json`. Computing that mask is CPU work in both WPF modes.

To compare a future GPU shadow backend, replay the case and save its `gpu-shadow.png` and
`gpu-timing.json` in a separate folder. The JSON uses `CaseSha256` from the CPU report,
`Device`, and `Milliseconds` with at least three wall-clock times. Include resource or
texture transfers and readback in the times if they are needed per frame. Rerun with
`UNPHASED_LUNAR_ACCEL_SHADOW_RESULT` set to that folder. The report checks the case ID
and output dimensions and reports median speedup, mean shadow-alpha error, and the
percentage of pixels with error of at least 16 levels.

## What to accelerate

An acceleration toggle should select a terrain or globe rendering backend. Changing WPF's
composition mode leaves the shadow ray marcher and photo sampling on the CPU. Benchmark a
GPU globe against the same camera path with the texture resident on the device. For shadows,
start with the same projection, elevations, sampling policy and solar-disk treatment and
compare the mask before comparing speed. Keep the CPU path available for hardware without
a suitable graphics adapter and use the vector globe as the low-cost option.

## Desktop result

### Sinus Iridum at intermediate zoom

In the original replay, GPU relief was enabled and the 64 ppd DEM was selected.
Photo sampling ran on CPU. Near the limb, a wide WAC scanline can span more
than the old 16-tile cache, causing repeated PNG decoding. The detail photo and
shadow jobs share a worker, so a stalled photo can also delay the shadow update.
The 0.11.24.0 Beta keeps up to 64 decoded tiles per WAC sector and skips NASA
texture reads for pixels fully covered by a detail layer.

The 2,528 × 869 replay used the 27K NASA base, installed WAC sectors, fixed
observer geometry and a synthetic daylight Sun at Sinus Iridum. Timings are for
photo only. The original 1,400% and 2,200% WAC runs hit the 16 s limit. After the
change they took 1.10 s and 0.44 s. The runs that completed on both builds at
1,000%, 3,200% and 4,800% produced identical image hashes. GPU eligibility for
the terrain stages remains independent of the selected photo region.

```powershell
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.MeasureSinusIridumPhotoAtIntermediateZoom'
```

### GPU photo projection and blending

In 0.11.25.0 Beta, enable **GPU acceleration for zoomed Photo imagery** under
**Options → Unphased Nights → Lunar Atlas Defaults**. The setting is off on
first install and independent of GPU terrain relief. It runs in zoomed
Earth-facing Photo views on a Direct3D 11 hardware adapter with at least 4 GiB
of dedicated memory. The shader projects the view and blends the selected
NASA, WAC and regional layers. The CPU decodes source tiles as needed. The GPU
retains up to 384 MiB of photo tiles and reuses them on later frames. CPU
rendering covers unavailable hardware and views outside that tile budget.

The RTX 4090 replay used the 2,528 × 869 Sinus Iridum viewport at 47.50°N,
31.42°W with the NASA 2025 base photo and installed WAC sectors. Each median
covers an exact repeat, a pan of 2.5% of the viewport width, and the return.
The slope comparison keeps GPU slope lighting enabled in both columns with
the 64 ppd LOLA DEM. These render times include CPU tile loading where needed
and GPU bitmap readback. WPF presentation and cast shadows are separate stages.

| Stage | Zoom | GPU photo off | GPU photo on |
|---|---:|---:|---:|
| Photo projection and blending | 1,400% | 788.1 ms | 18.5 ms |
| Photo projection and blending | 2,200% | 433.5 ms | 15.4 ms |
| Photo and GPU slope lighting | 1,400% | 817.2 ms | 23.8 ms |
| Photo and GPU slope lighting | 2,200% | 446.5 ms | 29.5 ms |

Background shader and tile-bank setup took about 1 s. The first photo frame at
1,400% took 724.5 ms with a prepared device and a cold tile bank. It uploaded
263 tiles. The pan needed five new tiles out of 257 and the zoom to 2,200%
reused all 113 tiles it needed. The mean image difference was 0.002 levels out
of 255. The layer checks included both WAC cap boundaries, longitude zero,
the terminator and red palette, and Copernicus and downloaded Kaguya coverage.

Select the NASA 2025 base photo and install the WAC sectors, native Copernicus
cache and 64 ppd LOLA elevation cache to reproduce the runs. Logs from the
desktop are in `artifacts/lunar-gpu-photo/replay-release.log`.

```powershell
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.MeasureSinusIridumGpuPhotoProjection|FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.GpuPhotoPreservesDaylightAndSourceBoundaries' --logger 'console;verbosity=normal'
```

### Globe presentation

| Preview | WPF default | Forced software | Default p95 | Software p95 |
|---|---:|---:|---:|---:|
| Vector | 120.1 fps | 120.0 fps | 8.7 ms | 8.8 ms |
| Photo | 56.8 fps | 68.2 fps | 22.0 ms | 15.5 ms |

This desktop reported WPF tier 2. The CPU Hermite A cast-shadow median was 6.80 s
with the 64 ppd global DEM and 120 m caps. The benchmark artifacts are under
`artifacts/lunar-acceleration-0.11.19.0`. That run predates the Direct3D
shadow backend.

## Daylight detail benchmark

The Earth-facing Atlas uses the base-photo overview on the geometric night side and
fades extra photo detail in on the daylight side. Since 0.11.21.0, the shadow mask
reveals exposed terrain beyond the terminator. Its 15° test band is an upper limit.
The Moon's curvature and the maximum height in the DEM can rule out the Sun at
shallower depressions. A deep-night crop skips detail imagery, slopes and rays.
Globe photo keeps its unlit coverage on both sides.

```powershell
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.MeasureDaySideOnlyDetail' --logger 'console;verbosity=normal'
```

Historical 0.11.20.0 two-run averages with the 64 ppd global DEM, 60 m caps and
installed WAC 304 ppd imagery, when the shadow pass used a strict geometric terminator:

| Hermite A replay | Shadow mask before → after | Photo before → after | Terrain rays before → after |
|---|---:|---:|---:|
| Mixed | 3.09 s → 2.28 s | 241 ms → 157 ms | 286,874 → 219,587 |
| Fully dark | 517 ms → 2.5 ms | 117 ms → 8.7 ms | 52,088 → 0 |

These are individual render-stage timings for the fixed crop.

## GPU work by rendering stage

The first GPU deliverable is the **settled, high-resolution Atlas viewport**. Use
the highest installed WAC or Kaguya imagery and the selected global DEM and
polar caps in the same frame. Prioritise the photo, elevation slopes and
cast-shadow path together. Time from a pan, zoom or illumination change to the
first sharp frame, including tile decode and upload, GPU execution and display.
Motion preview remains a separate benchmark. Cache building is follow-on work
where profiling shows an end-to-end benefit.

The shipped renderer remains the CPU reference. Start with a Direct3D 11 compute
prototype outside the plugin UI and require a working device on the intended adapter.
The WPF composition tier alone cannot identify the adapter or show that the terrain
or photo kernel ran on the GPU. Use a single shared presentation surface only after
measuring the frame hand-off. WPF interop can copy or flush the surface, and adapter
switching, screenshots and printing need separate checks. [Direct3D 11 feature-level requirements](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/ns-d3d11-d3d11_feature_data_d3d10_x_hardware_options) · [WPF surface interop](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/wpf-and-direct3d9-interoperation)

| Area | Candidate GPU work | End-to-end acceptance check |
|---|---|---|
| Elevation rendering | Keep a bounded, reusable texture cache for DEM tiles and polar caps. Sample heights and normals with the same datum, wrap and blend. | Compare heights and slopes on polar seams, across longitude zero and at deep zoom. Report first-use tile upload and warm sampling separately. |
| Shadow rendering | Dispatch ray marching over the visible crop, reuse the elevation textures and preserve twilight culling, signed horizons and finite solar-disk coverage. | Replay the saved shadow cases and compare the mask. Report total dispatch, transfers and presentation time, including cancellation latency. |
| Map presentation | Project and sample the highest-resolution visible photo tiles into a resident surface. Reuse it for motion while retaining interactive WPF labels and selection. | Measure time to first fully detailed viewport frame, then repeat the same vector and photo camera paths for p50/p95 motion intervals. Exercise device loss, integrated graphics and CPU fallback. |
| WAC and elevation cache building | Batch projection, registration replay, resampling, colour and high-pass arithmetic, and elevation overview reduction in bounded strips. | Measure read, upload, compute, readback, encode, ZIP write and validation together. Keep the CPU verifier and atomic install. Compare geometry, valid-data masks and channel values using the approved products. |

Preserve one release path. The eventual per-area backend choice should remain optional
until the GPU path beats CPU end to end on the intended hardware. Hashing, file I/O,
PNG/JPEG encoding and cache validation stay separately measured. Pixel compute timings
alone cannot predict a faster install.

Run the cache build from a complete source archive and the slope pass with the desired
elevation and caps already selected. The cache profile uses a scratch destination. It
reports wall time per phase and overlapping aggregate worker time for pixel arithmetic
and PNG encoding.

```powershell
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.ProfileCacheBuildAndCheckGpu|FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarAccelerationBenchmark.ProfileElevationSampling' --logger 'console;verbosity=normal'
```

### 0.11.21.0 desktop baselines

- The Direct3D hardware device opened at feature level 11.1. The probe does not select or
  identify a specific adapter.
- The Copernicus 304 ppd WAC cache built in 27.00 s. Original verification used 3.00 s,
  conversion 20.70 s, and cache validation plus commit 3.30 s. Pixel arithmetic used 47.46
  aggregate worker seconds and PNG encoding 28.04. Worker times overlap.
- With the 64 ppd global DEM and 120 m caps, 173,365 slope samples took 206, 161 and 96 ms.
  The isolated pass excludes projection, photo sampling and shadow rays.
- The 768 × 512 mixed polar replay took about 2.93 s for the shadow mask. The twilight
  replay took about 0.61 s, and the deep-night mask took 2.4 ms with zero rays.
- The 1024 × 640 CPU shadow reference with the twilight rule took a median 6.72 s.
  New masks, timings and globe-motion results are in `artifacts/lunar-acceleration-0.11.21.0`.
  The case fingerprint includes the twilight rule, so older GPU candidates cannot be
  compared against the new mask by mistake.
