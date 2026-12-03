# Compact Lunar Atlas sidecar

The local `Atlas-Compact-WAC-304.zip` prototype measures **3.12 GB** (2.91 GiB).
It packages the equivalent of 6.09 GB of full-size installed caches. The ten
registered WAC sectors alone fell from 4.85 GB to 1.88 GB. The sidecar includes
the NASA 2025 27K base photo, the 64 ppd global DEM, both 60 m polar DEMs, and
the existing Copernicus Kaguya pilot as a separate optional photo. That pilot
is the 21 m Moon Trek cache with source lighting. Native 7.4 m downloads
need their own conversion before they can be added.

The eight midlatitude sectors and two polar projections keep their sample
positions, dimensions, and valid-data masks. The 304 ppd tiles combine the
152 ppd WAC colour with the registered 643 nm brightness detail. A tile-local
palette encodes its original luminance levels and approximates small changes
in chroma. The packer retains the original PNG where the candidate fails its
error limits or grows in size. The embedded registration manifests and
all elevation files are copied byte for byte.

## Install

1. Extract the sidecar ZIP to a folder. The extracted `Atlas-Compact-WAC-304`
   folder contains `atlas-cache-bundle.json` and 15 cache files.
2. In N.I.N.A., open the plugin's **Lunar Atlas Caches** options, choose
   **Import caches…**, and select that folder.
3. The importer validates the files and activates the best installed compatible
   layers. When the same cache names already exist, it keeps the installed
   copies. To compare compression on that machine, use the isolated replay
   below.

The sidecar stores elevation so the Atlas can derive shadows for any observation
time. On supported hardware the same optional GPU shadow renderer reuses the
resident DEM textures as the Sun moves.
[GPU benchmark](LUNAR-ATLAS-ACCELERATION.md#deep-zoom-photo-gpu-benchmark)

## Build and validate

With Python 3.12 or later, NumPy and Pillow installed, run from the repository:

```powershell
python tools/build-lunar-compact-bundle.py "$env:LOCALAPPDATA/Unphased/lunar-atlas" artifacts/lunar-compact/Atlas-Compact-WAC-304
```

Choose a fresh output name for another build. The tool writes an importable folder,
a ZIP alongside it, and a JSON report with archive size, SHA-256, and sector error
statistics. The original source archive and installed cache files stay in place.

For the render comparison, run the same plan twice with distinct output folders.
Point `UNPHASED_ATLAS_CACHE_FIXTURES` first at the original installed cache
folder and then at the new bundle folder.

```powershell
$env:UNPHASED_LUNAR_BENCH_PLAN = (Resolve-Path 'tests/UnphasedNina.Tests/Features/atlas/lunar-compact-wac-plan.json').Path
$env:UNPHASED_ATLAS_CACHE_FIXTURES = (Resolve-Path 'artifacts/lunar-compact/Atlas-Compact-WAC-304').Path
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $PWD 'artifacts/lunar-compact/render-compact'
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark'
$env:UNPHASED_LUNAR_CACHE_TRANSFER_FIXTURE = $env:UNPHASED_ATLAS_CACHE_FIXTURES
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarPolarPhotoTests.TransfersRealAtlasCachesWithoutRebuilding'
```

The 768 × 512 samples at 5,000% used the same date, location, projection and
terrain before and after compression. Errors below use opaque pixels
with complete WAC coverage. The shaded comparison reused the same elevation
policy and produced identical cast-shadow masks. Visible alpha and WAC coverage
also matched exactly.

| Scene | Mean RGB error out of 255 | 99th-percentile RGB error | Mean luminance error |
|---|---:|---:|---:|
| Copernicus | 0.83 | 5 | 0.25 |
| North polar terrain | 1.05 | 6 | 0.54 |
| South polar transition | 0.67 | 5 | 0.25 |

Local results are in `artifacts/lunar-compact`. `comparison-5000.png` shows
the NASA base, original WAC tiles and the compact WAC tiles at the same scale.
The benchmark fixture includes an unlit north polar photo so polar albedo can
be inspected at an observing time with a low Sun.
