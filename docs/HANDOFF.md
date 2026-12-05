# Handoff

## NASA 27k brightness calibration and Kaguya ingest

The 4 December 2026 ingest added 237 native Kaguya packages to the installed
Atlas cache, bringing coverage to 728 JAXA products including the 16 in the
Copernicus cache. All 237 passed the source geometry, PNG size and archive CRC
checks. The refreshed NASA 27k brightness profile covers all 728 Kaguya cells
and reduced the median held-out brightness mismatch from 43.7 to 5.1 on the
0–255 display scale.

The replay read all three resolutions in two new products at 37.5°E. CPU and
GPU renders agreed when testing the Detail slider at 1000% and the shared
equatorial edge at 5000%. Run logs and the product list are in
`artifacts/kaguya-ingest-20261204-083456697`.
[Ingestion commands, NASA 27k calibration and blend controls](LUNAR-KAGUYA-ROLLOUT.md#cache-all-downloaded-products)

## Automatic GPU defaults and adaptive photo VRAM

The 0.11.26.0 Beta enables eligible GPU photo, slope lighting and viewport
cast shadows by default. Both switches remain in **Options → Unphased Nights
→ Lunar Atlas Defaults**. Unsupported hardware uses CPU. A reported driver
failure switches off the affected option and persists that setting. Upgrades
from the old opt-in defaults start automatic. Subsequent choices are saved.

Photo VRAM grows on demand up to 75% of the available local DXGI budget and
trims on both viewport updates and idle checks. Terrain and other N.I.N.A.
usage reduces the space available to the photo cache. On the RTX 4090 the
replay reached a cache ceiling near 17 GiB. The cross-disk pan loaded 439
unique tiles. Its return to Sinus Iridum needed zero source uploads and
reused 119 tiles from the GPU history banks in 7.4 ms. The shader and tile
release passed on the RTX 4090 and the integrated AMD Radeon. Automatic mode
used the RTX 4090. See `artifacts/lunar-gpu-auto/replay-final.log`.
[Adapter probes, benchmark and replay command](LUNAR-ATLAS-ACCELERATION.md#automatic-gpu-acceleration-and-photo-cache-budget)

The 0.11.26.0 Beta was built from `b1f235d`. All 44 core and 289 plugin tests
passed, including the default migration and simulated driver-failure checks.
The four RTX 4090 shadow comparisons passed. The release smoke repeated the
cross-disk cache hit and passed the photo shader probe on both local vendors.
All six local plugin files match `artifacts/release/UnphasedNina.0.11.26.0.zip`.
The previous installation is in `artifacts/backup-before-01126-20261203-231900047`.
See `artifacts/lunar-gpu-auto/release-smoke.log` and `artifacts/lunar-gpu-auto/deployment.log`.

## GPU photo projection and tile reuse

The 0.11.25.0 Beta adds **GPU acceleration for zoomed Photo imagery** in
N.I.N.A. Options under **Unphased Nights → Lunar Atlas Defaults**. It is off
by default and uses the same plugin package and installed photo caches. The
Earth-facing detail renderer projects and blends photo layers with Direct3D
11. It retains up to 384 MiB of tiles across pans and zooms and releases them
when GPU photo is switched off. Photo and relief acceleration have separate
settings.

The RTX 4090 replay at Sinus Iridum took 18.5 ms with GPU photo and 788.1 ms
with CPU photo at 1,400%, and 15.4 ms and 433.5 ms at 2,200%. Those are warm
photo-stage medians. The zoom gesture reused all 113 required tiles. GPU
slope lighting with GPU photo brought the same views to 23.8 and 29.5 ms.
The fixed-view photo, layer boundary, and existing GPU relief tests passed.
[Benchmarks and replay command](LUNAR-ATLAS-ACCELERATION.md#gpu-photo-projection-and-blending)

The standard Beta package was built from `e7f102a` with 44 core and 283 plugin
tests passing. All six local N.I.N.A. plugin files match the validated archive
`artifacts/release/UnphasedNina.0.11.25.0.zip`. The previous installation is in
`artifacts/backup-before-01125-20261203-230005373`. See the file hashes in
`artifacts/lunar-gpu-photo/deployment.log`.

## Downloaded Kaguya coverage and intermediate zoom

The 0.11.24.0 Beta reads the per-product Kaguya caches under the Atlas root's
`kaguya-native` directory. The offline converter can be rerun against both
archive drives as the visible queue completes more downloads. The local batch
reuses the 16-product Copernicus cache and builds separate packages for all
other complete sources. [Batch command and photo selection](LUNAR-KAGUYA-ROLLOUT.md#cache-all-downloaded-products)

The local 0.11.24.0 installation matched all six release files. Its prior
version is in `artifacts/backup-before-01124-20261203-223626`. The 3 December
catch-up prepared 491 of the 3,311 queued originals, including Copernicus,
with CRC and PNG size checks for the 475 separate packages. The downloader
continued with 2,820 originals remaining at that snapshot. Sinus Iridum was
outside the downloaded coverage. The logs and the initial coverage figure
are in `artifacts/kaguya-downloaded`.

The Sinus Iridum photo replay reproduced the 1,400% and 2,200% delay with WAC
enabled. Keeping the decoded WAC scanline resident reduced the replay from
over 16 seconds to 1.10 s and 0.44 s. The wider GPU relief setting was already
enabled, and the isolated photo stage ran on CPU. The archive checks for
`ldem_64_uint.tif` and the south WAC 415/566 nm images are documented in the
source inventory. [Limb replay](LUNAR-ATLAS-ACCELERATION.md#sinus-iridum-at-intermediate-zoom)

## Native Kaguya Copernicus cache

The 0.11.23.0 Beta adds a separate opt-in Copernicus photo at native 4,096 ppd
from the 16 archived JAXA originals. The 1.11 GB package is at
`artifacts/kaguya-copernicus-native/prepared/copernicus-kaguya-native.tiles`.
It covers 3–15°N and 27–15°W. A 128 ppd overview and 512 ppd midlevel support
wider views. The source coordinates match the PDS labels and are retained.
The prior 21 m Moon Trek cache remains a separate choice.
The local 0.11.23.0 Beta and the native cache were installed and matched their
recorded hashes. The native photo is available as an opt-in choice. The
previous plugin is backed up in `artifacts/backup-before-01123-20261203-082103`.
The final import replay validated and copied the cache in about 18 seconds.
The fixed-view photo and slope stage took 32 ms at Fit, 98 ms at 5,000%, and
259 ms at 19,200%. The comparison and both replay logs are in
`artifacts/kaguya-copernicus-native`.
[Source, import and reproduction commands](LUNAR-KAGUYA-ROLLOUT.md#copernicus-native-cache)

## Compact high-resolution Atlas sidecar

`artifacts/lunar-compact/Atlas-Compact-WAC-304.zip` is a 3.12 GB local sidecar
built from the 6.09 GB installed cache set. Its ten WAC zones retain native
sampling, registration and validity geometry. It includes the NASA 27K base,
LOLA 64 ppd global terrain, 60 m caps, and the optional 21 m Copernicus
Kaguya pilot. Matching 5,000% Copernicus, north polar, and south transition
replays show a mean absolute RGB error of 0.67–1.05 levels out of 255 and
identical alpha, WAC coverage and shadow masks. The package and native
importer validation use a scratch folder and the installed originals remain
available. See `artifacts/lunar-compact/comparison-5000.png`.
[Build, import and reproduction commands](LUNAR-ATLAS-COMPACT-BUNDLE.md)

## Direct3D 11 deep-zoom Photo relief

The opt-in GPU setting in 0.11.22.0 Beta uses the 64 ppd LOLA elevation tiles
and the selected caps for Photo slopes and full-resolution cast shadows.
A warm RTX 4090 drew the 1536 × 1024 Hermite twilight shadow mask in about
30 ms versus 20 s on CPU. 0.135% of shadow pixels differed by at least 16 levels
out of 255. In the 768 × 512 day-lit Hermite crop the slope-lit photo
took 177 ms on CPU and 88 ms with GPU slopes. Cold upload and shader preparation
take 11–14 s in the background. This benchmark used CPU photo sampling.
The validated Beta archive was deployed locally and all six files matched
the validated release ZIP. The prior installation is in
`artifacts/backup-before-01122-20261203-014526`.
[GPU benchmark and replay command](LUNAR-ATLAS-ACCELERATION.md#deep-zoom-photo-gpu-benchmark)

## High-resolution viewport priority and Kaguya intake

The first GPU target is the final viewport frame at the highest installed imagery and
elevation resolution, including slopes and cast shadows. Measure time to a sharp
settled frame, cold and warm. Globe motion and cache generation follow that path
where their own end-to-end measurements justify it. [GPU roadmap](LUNAR-ATLAS-ACCELERATION.md#gpu-work-by-rendering-stage)

The native Kaguya intake uses JAXA TC Ortho Map v2.0. The Copernicus batch covers
3–15°N and 27–15°W, with 16 PDS IMG/LBL pairs and 4.50 GiB of image data.
`tools/Get-KaguyaSources.ps1` creates the regional archive and verifies the product
labels and sizes. It retains completed files and records SHA-256. The native
Copernicus converter is now available from the section above.
[Kaguya download and rollout](LUNAR-KAGUYA-ROLLOUT.md)

The preflight verified all 16 Copernicus labels and IMG sizes, plus four files
crossing the equator and longitude zero. The first download was started on the
desktop with progress in `artifacts/kaguya-download/copernicus-20261203-010748.log`.
The first 288 MiB image completed, and a one-tile replay verified its digest without
downloading it again. The batch continued with the next image.

The user expanded the target to 1 TB and chose to keep the archive on C: while moving
unrelated files off the drive. The bulk job was started and is queued behind the
Copernicus process. It prioritises 3,311 images on the Earth-facing hemisphere
and counts existing files on C: and D:. It preserves a 300 GB reserve on each
drive and switches from C: to `D:/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0`
when the next file would cross that reserve. All 16 Copernicus images verified.
The bulk queue was restarted in the visible **Kaguya download - Earth-facing
archive** terminal with `-ShowProgress` at 161 complete images. Its transcript
is `artifacts/kaguya-download/near-side-visible-20261203-080523.log`.

## Twilight relief and GPU preparation

The 0.11.21.0 Beta restores sunlight on exposed rims and peaks beyond the geometric
terminator. The shadow renderer considers a band up to 15°, with global and per-sample
horizon checks for the installed terrain. Night-side photographic detail still uses
the base overview. Tests cover a sunlit ridge at 3°, dark flat ground and deep night.

The acceleration harness now measures WAC cache building by stage and can probe a native
Direct3D 11 hardware device. It also isolates elevation-slope sampling alongside the
existing photo, shadow and composition benchmarks. The roadmap covers conversion,
elevation, shadows and map presentation in the same plugin. [GPU preparation and benchmarks](LUNAR-ATLAS-ACCELERATION.md#gpu-work-by-rendering-stage)

The standard Beta package from commit `22fafb7` passed 324 tests. The explicit twilight,
cache build, elevation sampling and globe/shadow reference runs also passed. Direct3D
hardware device creation reported feature level 11.1. CPU masks and timings are saved
in `artifacts/lunar-acceleration-0.11.21.0`. GPU kernels remain follow-on implementation.
All six local plugin files matched the verified 0.11.21.0 ZIP. The rollback is
`artifacts/deployment-backups/local-0.11.20.0-before-0.11.21.0-20261203-010131122`.

## WAC menu and daylight rendering

The 0.11.20.0 Beta uses the theme foreground for WAC_EMP navigation and marks the active
tier per sector. An installed 304 ppd cache covers its 152 ppd zone. The 152 ppd full-set job
skips those zones, and completed sets have a coverage status in place of downloads.

Earth-facing renders use the base-photo overview on the geometric night side. High-resolution
photo sampling, local slopes and cast-shadow rays start on the daylight side, with a fade just
inside the terminator. This omits small illuminated peaks beyond the geometric terminator.
An entirely dark crop avoids opening optional detail sources. Globe photo keeps its full
coverage. [Repeatable CPU measurements](LUNAR-ATLAS-ACCELERATION.md#daylight-detail-benchmark)

Commit `03794f5` passed 323 standard tests. The explicit test on the packaged code also
passed. The mixed polar shadow pass dropped from 3.09 s to 2.28 s and the fully dark
pass went from 52,088 terrain rays to zero. The 0.11.20.0 Beta was installed locally
and all six installed files matched the verified ZIP. The rollback is
`artifacts/deployment-backups/local-0.11.19.0-before-0.11.20.0-20261203-005517615`.

## Cache controls and globe performance

The 0.11.19.0 Beta moves transfer to **Unphased Nights Options → Lunar Atlas Caches**.
Import activates the best installed maps and preserves existing cache files. The same
selection can be applied independently. **Open cache folder** exposes the live folder in
Explorer. The WAC **Full set → Build full set from downloaded files…** path activates WAC
once it has finished. The sector and tier menus remain available.

**Globe view** now opens in vector mode. **Globe photo** is an independent choice
on the same camera. Rotation uses a light preview and defers the labels and high detail.
The Earth-facing view retains its previous zoom limits and the globe has a 12× vector
or 24× photo limit. [Acceleration benchmark and playback](LUNAR-ATLAS-ACCELERATION.md)

All ten 304 ppd WAC zones are active in the local cache. Nine prepared zones passed the
bundle importer and the existing zone was preserved. The ten use 4,846,670,385 bytes.
The best-cache policy selected NASA 2025, global LOLA 64 ppd and the complete LOLA 60 m caps.
The selection backup is `artifacts/deployment-backups/cache-selections-before-0.11.19.0-20261203-002918646`.

The standard Beta build from `361e3e2` passed 321 tests. All six installed files matched
the verified ZIP. The plugin rollback is
`artifacts/deployment-backups/local-0.11.18.0-before-0.11.19.0-20261203-003216669`.
The explicit motion benchmark measured about 120 fps in vector and 57–68 fps in photo
preview. The CPU Hermite A cast-shadow median was 6.80 s with 120 m caps. The compositor
test is independent of ray marching. A GPU shadow candidate is needed for the prepared
mask and speed comparison.

## Portable Lunar Atlas caches

The 0.11.18.0 Beta adds **Cache transfer** under **Elevation map** and **Base photo**.
Export writes a dated, flat folder with all recognised installed Atlas caches and a
versioned SHA-256 manifest. The common local root remains
`%LOCALAPPDATA%\Unphased\lunar-atlas`. Source files, benchmark fixtures, and selection
markers stay outside the bundle. Import stages and checks missing
files before installing them, reuses the bounded WAC and Copernicus archive validators,
and preserves existing caches. [Cache transfer runbook](LUNAR-ATLAS-CACHE-TRANSFER.md)

Commit `b71dd16` passed 320 standard tests. The explicit test exported and reimported a
20-file, 6,401,419,601-byte bundle with NASA photos, LOLA elevations, regional imagery
and all ten 304 ppd WAC zones. The round trip took 68 seconds on the local drive and
every destination SHA-256 matched. The 0.11.18.0 Beta was installed locally after
N.I.N.A. closed and all six deployed files matched the verified ZIP. The rollback is
`artifacts/deployment-backups/local-0.11.17.0-before-0.11.18.0-20261203-000908020`.

## WAC sector installation

The 0.11.17.0 Beta adds **Full set** under **Base photo → WAC_EMP sector photos**. It can
download missing originals or import one selected WAC_EMP archive root, then check the
originals and build 10 caches sequentially. The 304 ppd set uses all 40 originals and
includes the 152 ppd colour. The 152 ppd set uses 30. Completed sectors are skipped on
retry. Single-sector install and removal remain available.

`tools/Get-WacEmpSources.ps1 -All` builds the complete archive hierarchy from a fresh
folder, validates SHA-256 against the pinned catalogue and can resume partial downloads.
The default archive is `Documents\Lunar Atlas Source Archive\LROC\WAC_EMP`. Use
`-Archive` to choose another folder, `-ColourOnly` for 152 ppd, or `-LayoutOnly` to
create the directories for manual placement. A local replay verified all 40 original
files and skipped every download. [First-time installation](LUNAR-WAC-EMP-FULL-COVERAGE.md#first-time-installation)

The explicit full-set test imported ten 304 ppd caches from the 40 archived originals in
4 minutes 29 seconds. It wrote 4,446,838,776 bytes (4.14 GiB) and confirmed all ten are
skipped on the next run. The downloader's `-All -CheckOnly` verified the live PDS headers
and byte counts for all 40 files. The standard Beta path passed 316 tests from commit
`64abc54`. All six local plugin files matched the verified 0.11.17.0 ZIP after deployment. The rollback
is `artifacts/deployment-backups/local-0.11.16.0-before-0.11.17.0-20261202-235841783`.
The live Atlas cache was left for the user's own import.

The 0.11.16.0 Beta replaces the sector menu's benchmark `.tiles` picker with the usual Atlas
workflows. **Verify and build cache** uses published IMG originals from the Documents source
archive or the Atlas cache folder. **Download and build cache** uses the pinned LROC files for
any missing bands. Conversion runs in N.I.N.A., and the hardened cache validator checks the output
before it replaces an installed sector. Existing IMG originals stay in place. The 20 prepared
packages remain available for the render benchmark. See the [sector runbook](LUNAR-WAC-EMP-FULL-COVERAGE.md#prepare-and-test-local-sector-packages).

Native conversions from the local originals passed for Copernicus at 152 and 304 ppd and the
south cap at 304 ppd. The three checks compared 50.84 million colour channel values to the prepared
packages. All sampled valid-data masks agreed, and 482 channel values differed by one level.
The direct PDS range check passed for all four Copernicus originals. A multi-gigabyte download
was unnecessary with the originals already archived.

Commit `a1b6557` passed all 314 standard tests through the regular Beta release path. The
0.11.16.0 Beta was installed locally on 2 December 2026 and all six files matched the verified
ZIP. The rollback is `artifacts/deployment-backups/local-0.11.15.0-before-0.11.16.0-20261202-234650437`.

## Optional lunar globe

The 0.11.15.0 Beta adds **Display mode → Globe view**. Drag rotates a Moon-fixed camera and keeps
lunar north up. Shift-drag pans, and the wheel zooms. The globe uses the base photograph for the
overview and imported, enabled WAC sectors for deep zoom. It displays the surface without simulated
shadows so far-side terrain stays visible throughout the lunar cycle. The observing console still
uses the chosen Earth site and time. The Atlas **Fit** command clears the globe camera and pan,
resets zoom to 100%, and restores the previous Earth-facing display mode. **Fit full disk** in
the globe print popup fits the printed face.

Coverage and the exact local WAC package to try first are in the [globe instructions](LUNAR-WAC-EMP-FULL-COVERAGE.md#explore-the-far-side).
The focused tests check the far-side projection, both poles and the Atlas Fit reset. The explicit test
`GlobeRendersTheInstalledWacFarSideSector` imports the real northern 90–180°E 304 ppd package in a
temporary cache and confirms that it contributes pixels at 20°N, 140°E.

Commit `100fd5c` built through the standard Beta release path with 44 core tests, 269 plugin
tests, and the explicit far-side WAC render passing. The 0.11.15.0 Beta was installed locally
on 2 December 2026. All six installed files match the verified ZIP. The previous installation
is in `artifacts/deployment-backups/local-0.11.14.0-before-0.11.15.0-20261202-233932264`.

## Lunar render benchmark

The benchmark uses the production Photo and shadow renderers with fixed Earth-facing scenes and copies of
the installed raster caches. The Desktop has both full-size NASA photo caches, 16 and 64 ppd global DEMs,
and both LOLA polar tiers. Keep march and edge supersampling independent, time photo and shadows separately,
and compare output pixels on identical geometry. The bundled Gazetteer places Hermite A at 87.9403° N,
51.0219° W. The earlier synthetic field at 88.6° N, 43° E is a separate test. The additional
[WAC_EMP north-cap pilot](LUNAR-WAC-EMP-PILOT-HANDOFF.md) has completed four offline benchmark views.
Its cache supplies additional texture in the photo layer. Work on Kaguya remains separate.
The [independent registration check](LUNAR-WAC-EMP-PILOT-HANDOFF.md#independent-north-registration-and-desktop-replay)
found repeatable local offsets and no support for a single correction across the cap. The
Desktop renderer replay passed with the label-derived origin using `cache-replay`.
The owner confirmed a clear improvement in polar detail in N.I.N.A. and approved release.
The 0.11.12.0 Beta includes optional north colour for all users through the same release archive.
Hardware suitability is the user's choice. Start further source work with the
[south registration input](LUNAR-WAC-EMP-PILOT.md#prepare-the-next-sources).
The original north RGB and south red IMG files are archived outside Git under Documents.
The [source archive inventory](LUNAR-ATLAS-SOURCE-ARCHIVE.md) records the full-size NASA SVS
photos, global elevation, four LOLA polar grids with labels, and the next WAC_EMP downloads.
The global 64 ppd SVS elevation TIFF is archived under `NASA-SVS/4720/elevation` and its size and
SHA-256 match the plugin pin.
North WAC_EMP uses the [standard Atlas download flow](LUNAR-WAC-EMP-PILOT.md#release-download-workflow).
The native converter reproduced the decoded pixels of all 361 pilot tiles.
The [0.11.12.0 Beta](https://github.com/zakky2k/unphased-nina-plugin/releases/tag/v0.11.12.0)
was deployed locally from the published archive, with the installed files checked against the ZIP.
The MeLE host `astroq4` was unreachable during deployment. Use the same release archive when
it becomes available.

The explicit test [LunarRenderBenchmark](../tests/UnphasedNina.Tests/Features/atlas/LunarRenderBenchmark.cs)
is built. The Desktop matrix completed under `artifacts/lunar-render-benchmark-desktop`. See the
[benchmark runbook](LUNAR-RENDER-BENCHMARK.md) for the cache setup, scene plan and output interpretation.
The runbook now starts with a bundled-data smoke test and ends with a replay checklist for people
and agents. The exact smoke commands passed on Desktop and wrote a resolved plan, one result with
two march policies, and six PNGs to `artifacts/lunar-smoke-7f92fc80`.
The 4,800% Hermite A preset uses 2027-03-18 19:00 UTC and a Prague observer. The real viewport projection
puts the crater centre 0.53° above the lunar limb with 0.62° solar altitude. Log measured probe counts
and preserve the same terrain and mask geometry when comparing march variants. The explicit test copies
the requested caches into scratch space and writes selections there. It leaves N.I.N.A.'s map preferences
alone. Dense uniform marches are opt-in. The full viewport pilot spent substantially longer on the dense
reference than on the interactive policies, so the accuracy check runs on a separate small crop at the
same projected pitch.

The released colour upgrade remains north-polar only. The
[Copernicus regional pilot](LUNAR-MIDLATITUDE-PHOTO-PILOT.md) uses bounded WAC_EMP PDS crops and
a Kaguya Moon Trek crop in the harness. It holds terrain and shadows fixed while comparing
152 ppd colour, 304 ppd red detail over that colour, and Kaguya.
The fixed-view comparison held every viewport sample constant at 2.51° and 22.44° Sun.
Kaguya resolved the most detail and retained source lighting. The 304 ppd red correction
is measured locally at Copernicus. The 0.11.13.0 Beta exposes WAC with 304 ppd brightness
detail and Kaguya as separate opt-in local imports in the same plugin. See the [N.I.N.A. test steps](LUNAR-MIDLATITUDE-PHOTO-PILOT.md#try-it-in-nina).
Full-sector WAC and wider Kaguya are separate decisions.
The owner approved both Copernicus test views in N.I.N.A. and chose full-coverage WAC_EMP next.
Kaguya is parked. The [full-coverage WAC plan](LUNAR-WAC-EMP-FULL-COVERAGE.md) lists the 33 missing
originals and the registration work. The PDS label survey and north cap spot check are complete.
The read-only archive check on 2026-12-02 found all 33 follow-on files complete. All eight sector
RGB sets, both polar RGB sets and all 304 ppd red originals are present. The relative registration
pass has run on all eight equirectangular sectors. All eight passed held-out checks.
The [measurements](LUNAR-WAC-EMP-FULL-COVERAGE.md#initial-registration-on-the-full-sector-originals)
favour the stated-bounds pixel centres. Registration against the original NASA texture found a
common half-pixel residual. Converted longitude and equatorial joins showed ordinary adjacent-pixel
brightness steps. The ±60° checks found missing edge pixels in some polar sectors, so the renderer
feathers exposed edges to the selected base photo.
Commit `052ff49` hardened the shared manual `.tiles` importer before full-coverage
implementation. It caps the archive and directory before opening, bounds ZIP entry reads, and
checks PNG format and expected dimensions before decoding. Imports replace the installed cache only
after validation. Standard and prepared-cache tests verify that rejected imports preserve the last
good file and its selection. The [security report](SECURITY-VALIDATION.md#manual-import-limits)
records the importer limits. The WAC sector implementation derives file, directory and entry budgets
from fixed product geometries and uses the same importer. The opt-in entry is under Photo → Base photo.
All 20 packages are prepared locally, with 152 ppd colour in every coverage area and a companion
304 ppd package for each. An eight-scene production-renderer replay with the Copernicus and
north-polar 304 ppd packs showed 1.95× the 152 ppd adjacent-pixel contrast at Copernicus, with less
than 0.1 level change in mean brightness. Both polar detail packages use 152 ppd colour in bands
where fine-red registration was inconclusive. The converter and benchmark commands live in the
[WAC package runbook](LUNAR-WAC-EMP-FULL-COVERAGE.md#prepare-and-test-local-sector-packages).
The sector implementation is in `0ce817d`. The standard release script built and verified the
local `0.11.14.0` Beta ZIP and manifest under `artifacts/release` with 44 core and 267 plugin tests
passing. The full replay at `artifacts/wac-emp-full/benchmark-all-810bc8b5` imported all 20 packages
through the production importer and rendered all eight scenes. This candidate uses the same N.I.N.A.
install path. It was deployed locally on 2 December 2026 against N.I.N.A. 3.2.1.3002. All six
installed files matched the verified ZIP. The previous installation is in
`artifacts/deployment-backups/local-0.11.13.0-before-0.11.14.0-20261202-232741040`.
The live UI check is pending.

The artifact cleanup sent 2.02 GiB of generated staging and build output, extracted benchmark
runtime files and verified duplicate source files to the Windows Recycle Bin. The release archives,
rollback copies, prepared WAC packages and benchmark results are available under `artifacts`.
The [0.11.13.0 Beta](https://github.com/zakky2k/unphased-nina-plugin/releases/tag/v0.11.13.0)
was published and is the previous local installation. The real-cache test verified both imports,
switching, a mismatched-package rejection, and the renderer output. The live comparison is
for the owner to run. The MeLE SMB endpoint was unreachable.

The first completed Desktop rows separate cost from appearance. With the 120 m caps at Hermite A,
coarse + edges took 4.69 s, fine without edges 3.39 s, fine + edges 7.20 s, and fine + edges with a
2.5 km reach 6.64 s. The shorter march changed at least 16 levels in only 0.36% of visible pixels in
the 2025-photo composite against the 5 km render. That is a speed/appearance comparison. The dense
reference is needed to tell which shadows are closer to the same-DEM reference.

The Hermite A matrix is complete. With 5 km fine + edges, caps off / 120 m / 60 m took
4.48 / 7.20 / 9.33 s. The 2.5 km variant took 3.90 / 6.64 / 7.37 s. The 120 m to 60 m change moved
at least 16 levels in 4.49% of visible pixels in the final 2025-photo composite, compared with 18.96%
for caps off to 120 m. The numbers use the largest RGB channel delta for each pixel, excluding sky,
with the same lighting and march policy. See `artifacts/lunar-render-benchmark-desktop/hermite-comparison.png`.
The Copernicus control produced identical shadow masks and slope-lit images for all three cap choices.
The full matrix took 9 minutes 19 seconds on Desktop. The Release build and five focused regression
tests passed, including a pixel-for-pixel check of the default benchmark policy against the production
call. MeLE still needs the same plan, trimmed to its installed caches.

The [small-crop reference plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-render-reference-plan.json)
also completed under `artifacts/lunar-render-benchmark-reference`. On the same 120 m DEM at 113
projected m/px, mean mask error versus the 25 m uniform march was 31.27 alpha levels for coarse +
edges, 5.47 for 5 km fine + edges, and 5.93 for 2.5 km fine + edges. The 50 m reference differed by
1.68 levels from the 25 m reference. The shorter march used fewer probes but did not time faster on
this small crop. Treat 2.5 km as a MeLE candidate and retain the current settings until a device
comparison. Prioritize a WAC_EMP polar colour pilot for improvement in the photo layer, then test
643 nm luminance and Kaguya separately against the same views. The
[WAC_EMP north polar colour pilot plan](LUNAR-WAC-EMP-PILOT.md) records the source products, cache
and sampler changes, benchmark controls and criteria for expanding coverage.

## Baseline

The GitHub Beta is **0.11.10.1**, whose headline is the shadow march's near field: in full-resolution
renders the first 5 km of each ray walks at the spacing of the terrain that ray is actually reading, which
catches rims a few hundred metres wide that the old ~950 m stride stepped straight over, floored at half a
mask pixel because measuring the two said a third of the cost bought only a few points' more shadow. It sits on
**0.11.9.0** and its polar terrain: LOLA's polar caps, 75 to 90° at both
poles at 120 m or 60 m per pixel, install beside the elevation map and are blended into the terrain the
Atlas shades, which more than doubles the slope that shading reads near a pole. Behind it sits
the packaging batch: the bundled photo texture is the 4K NASA
derivative and the photorealistic sprites ship as a JPEG plus an alpha plane, with the Base photo menu
corrected to advertise the bundled map at its real 4,096 × 2,048, the download popup handing over its
source link and local folder as selectable text with a copy button each, and a map the observer fetched
by hand taken back from the cache folder once its SHA-256 matches the pinned one. That route now states in
the popup that the cache folder may have to be created, and asks only for room for the cache it produces
rather than the whole source, whose sizes are measured and tabled in
[lunar atlas validation](LUNAR-ATLAS-VALIDATION.md). The same notes now also record what the two full-size
colour maps carry by latitude - one LROC mosaic at 399 m per pixel, measurably crisper in the 2019
rendering and deeper in colour in the 2025 one, with an albedo fill rather than surface data past ±70° in
both - and the popup wording for every colour map says exactly that. The
[Beta installer](../README.md) points to the
release ZIP. See the [changelog](../CHANGELOG.md#01160-beta) for the reworked print
pipeline. The deep-zoom shadow fix uses targeted samples in
[CastOcclusion](../src/UnphasedNina/Features/atlas/LunarShadowRelief.cs#L254).

[ChartPrint](../src/UnphasedNina/Features/ChartPrint.cs) draws the page, including
the readouts and legend. Both views supply a frozen bitmap so the print worker can
access it safely. The Night Planner offers a white-paper chart or the screen colors.
The [Atlas print path](../src/UnphasedNina/Features/atlas/LunarAtlasView.Print.cs)
captures the current frame and label settings. It expands the crop around the same
center and at the same scale to fit the selected paper. The live preview uses an A4
landscape layout and reuses the terrain and shadow renders as brightness changes.

Keep the Atlas ground, shadows and ink separate. The +12% and +25% options apply a
gain to the ground. The selected Shadow intensity then blends in the night side and
cast shadows, followed by the overlays and labels. The detached print map preserves
the on-screen label settings and keeps print hit targets out of the live map.


**0.11.4.0** retunes the **Overlay details** slider in `LunarVectorMap`, and its schedule is a rule,
not a preference: `OverlayFloors(detail, minorFloor)` returns the label floor, the outline floor and
the label allowance, and to **70 %** the outline floor equals the label floor so a crater is either
drawn with its name or not at all; past 70 % it walks down to the smallest rim on its own, reaching it
only at 100 %, which is where the unlabelled rims and the optional **Robbins** catalogue come in
(`CatalogueAtDetail`). Keep the outline floor monotonic - a floor that rises at a later stop hides
craters the previous stop had shown, which is how 90 % and 100 % ended up identical before. The label
allowance also climbs the whole way; it used to saturate at the middle stop, which is what made every
later stop look like outlines only. And in `DrawNamedFeatures` the passes are deliberate: collect,
draw rims and markers, then draw every label last, because drawing each crater complete in catalogue
order let one crater's rim cross another crater's name.

The **0.10.3.0** Beta introduced a locally built **pre-filtered 64 ppd elevation
copy**, retired at 0.11.1.0, the sunlit rim
light that now comes with the standard shadow path, and the Atlas settings rework: the
Options page holds the values **Reset All** restores, and the Atlas keeps the settings
it was left at. Two things were measured and withdrawn rather than shipped, because the
numbers moved and the picture did not: a per-frame relief average
(`LunarShadowRelief`, kept commented in the planner view model with the timing) and the
shadow mask smoothing pass (kept in `LunarShadowRelief.SmoothAcrossShadows` with its
measurements). The previous Beta, **0.10.2.2**, carried the terminator work; **0.10.2.1**
renamed the plugin from *Unphased Night Planner* to **Unphased Nights**: the GUID, the
assembly name and the Night Planner *view* are unchanged, but the name N.I.N.A. installs
under changes, so a folder left behind under the old title loads a second copy of the
plugin.
The Desktop and the MeLE Quieter 4C - host `astroq4`, reached from the Desktop over the
`\\astroq4\Users` share - both ran the **0.10.3.0** binaries taken from the published
release ZIP, then **0.11.1.0**, the **0.11.2.0** print build, the **0.11.3.0** print-options build and
the **0.11.4.0** overlay-detail build and the **0.11.5.0**
atlas-brightness build, all from the working tree; both take the **0.11.5.1** brightness-is-a-gain
build from this deploy. The 0.11.3.0 set is kept at
`Z:\backups\Unphased Nights 0.11.3.0 print options`. The 0.10.2.2 set that was on the MeLE is kept at
`Z:\backups\Unphased Nights 0.10.2.2`, deliberately outside the Plugins tree: a second
folder under `Plugins\3.0.0` loads a second copy of the plugin.
The 0.11.1.0 build removes the optional filtered elevation map and its builder. A saved
selection for a retired cache falls back to the highest-resolution installed elevation map.
The plugin targets **.NET 8 for Windows** and requires
**N.I.N.A. 3.2.0.9001** or later. Use the **.NET 10 SDK** pinned in
[`global.json`](../global.json) and use N.I.N.A. 3.2 as the host compatibility reference.

## Lunar Atlas in 0.10.1.0

- The atlas views live in [`Features/atlas/`](../src/UnphasedNina/Features/atlas/); the shared
  maths is [`LunarAtlasGeometry`](../src/UnphasedCore/LunarAtlasGeometry.cs) in UnphasedCore.
- [LUNAR-ATLAS-VALIDATION.md](LUNAR-ATLAS-VALIDATION.md) records the JPL Horizons comparison,
  the package-size budget, the Windows render measurements, the measured source-to-cache sizes behind the
  free-space check, and what the two full-size colour maps carry by latitude.
- [LUNAR-POLAR-ELEVATION-PLAN.md](LUNAR-POLAR-ELEVATION-PLAN.md) is the approved-but-unbuilt plan for finer
  polar terrain from LOLA's polar stereographic grids, and it also tracks the deferred WAC_EMP colour
  upgrade so that option is not lost.
- Regenerate the bundled vector map with [`tools/prepare-lunar-atlas.py`](../tools/prepare-lunar-atlas.py)
  (pinned Gazetteer KMZ and mare shapefile ZIP plus `assets/landing-sites.tsv`).
- Photo ships an embedded 4K NASA color JPEG (`assets/lroc_color_4k.jpg`) rather than the 8K map: the
  panel caps its relief raster at 1,536 px and a whole-disc print samples about 2.2k, so the smaller
  map covers every offline path and keeps 6 MB out of the download. The 8K mosaic and larger are
  entries in the Base photo menu. Both views work offline with the bundled maps, and the NASA and
  Robbins upgrades stay explicit downloads. Regenerate the embedded texture with
  [`tools/prepare-lunar-photo.py`](../tools/prepare-lunar-photo.py) (NASA 8K TIFF → Lanczos 4096 → JPEG q85 4:4:4;
  `--width 8192` writes the unresampled map).
- The photorealistic sprites ship as two embedded parts, `assets/photorealistic-glyphs.jpg` for the
  photographs and `assets/photorealistic-glyphs-alpha.zlib` for the rims, because a PNG of photographs
  stores the alpha inside every pixel. The PNG stays the master and the reviewer's file;
  [`tools/prepare-glyph-sheet.py`](../tools/prepare-glyph-sheet.py) writes the pair and
  `PhotorealisticGlyphs.Sheet()` reassembles the same premultiplied BGRA sheet the PNG decoder used to hand back.
- Both views composite the same mask from `LunarShadowRelief`. The Shadow slider changes
  the mask's opacity. The phase edge is antialiased over one mask pixel and the same mask
  carries cast shadows. Photo uses the same slider to fade in directional slope lighting.
- Atlas renders run through one worker. A new geometry/Photo preview publishes before
  terrain shadows. Balanced refinement caps each crop at 360,000 pixels and keeps
  three overlapping crops per frame. Full-resolution refinement is an opt-in.
  Robbins caches its dense crater layer separately from live labels and selection.
  Keep the [render benchmarks](LUNAR-ATLAS-VALIDATION.md#01000-render-measurements)
  separate from live N.I.N.A. performance on a mini PC.
- Windows CI validates the bundled map and exercises the guarded Beta build. Atlas
  cache tests use a temporary root. Copy source caches through
  `UNPHASED_ATLAS_CACHE_FIXTURES` for optional benchmarks.
- Run the atlas WPF smoke tests in a separate `dotnet test` invocation from
  `RenderThePanelAtTwoWidths`; both create WPF applications and clash in one run.
- The GitHub prerelease carries the installer and Beta manifest. Follow
  [RELEASING.md](RELEASING.md) for release verification and catalogue submission.

## Where to start

- [`UnphasedCore`](../src/UnphasedCore/) calculates night data. The
  [WPF planner](../src/UnphasedNina/Features/planner/) owns date selection, zoom,
  multi-night stitching and rendering.
- The [README build commands](../README.md#build-from-source) cover both projects.
  Use the [contributor guide](../CONTRIBUTING.md) for local deployment and opt-in tests
  and the [release guide](RELEASING.md) for packaging and catalogue submission.

## Still open

- **A virgin first run has never been seen on a real machine.** Both N.I.N.A. installs have long had
  `LocalAppData\Unphased\lunar-atlas` caches and `NINA\PluginSettings\09572065-...` settings in place.
  Renaming both aside for one launch - the only way to see what a new observer actually meets - has been
  offered more than once and never taken up.
- **Polar terrain landed at 0.11.9.0 and wants a look in the app.** LOLA's polar stereographic caps
  (75 to 90°, both poles, 120 m or 60 m) install beside the elevation map and are blended into the terrain
  the Atlas shades; the measured gain and the two hillshades are recorded in
  [lunar atlas validation](LUNAR-ATLAS-VALIDATION.md#polar-terrain-with-and-without-the-caps). Since 0.11.10.0
  the shadow march's near field turns that finer grid into finer cast shadows over the first 5 km of each
  ray, measured against a 50 m reference march in
  [the same notes](LUNAR-ATLAS-VALIDATION.md#what-the-march-stride-costs-the-shadow-mask). Three things are
  deliberately left: beyond that near field the stride is still one planet-wide figure, and shortening it
  safely wants conservative maximum elevations per group of DEM cells rather than a smaller constant;
  `Invalidate()` closes the
  cap caches while a render may still be reading them, which costs one failed, logged render rather than a
  crash; and the 60 m tier has never been installed on MeLE, though the desktop has both tiers converted.
  The march timings are this desktop CPU's. The mostly-lit case is measured as well now - a sun 12 degrees up,
  where the fine stride costs 2.9 to 4.0 times the coarse march and 2.0 to 2.5 times floored at half a pixel -
  and the 60 m tier is active on the desktop, so the numbers in the table above are the worst tier, not the best.
  The owner's desktop now has 0.11.10.1 timings on the Hermite scene at three zooms, all on the **120 m** caps -
  7.0 s at 1,116 %, 11.5 s at 2,219 % (5.0 s with the option off) and 18.5 s at 4,800 %, against **27.0 s** at
  4,800 % with the **60 m** caps. They do **not** track the march sample count: at the 120 m tier the half-pixel
  floor stops binding above about 2,050 %, so the stride is the DEM's own 120 m at both 2,219 % and 4,800 % and
  every shadow pixel takes the same 42 near-field samples, yet the render went from 11.5 s to 18.5 s. So the
  zoom cost at constant pixel count is somewhere else - the subpixel edge pass, whose trigger rate should rise
  as a pixel resolves more relief, and reading finer terrain across more cache tiles - and which of those it is
  has not been measured. An earlier draft of the validation note blamed sample count, having wrongly assumed the
  shallower rows were on the 60 m tier; that is corrected. Table in `docs/LUNAR-ATLAS-VALIDATION.md`. MeLE has
  no 0.11.10.1 measurement yet; its previous-version pair - **26 s** with polar terrain off, **45 s** with the
  caps on, `NASA LOLA 64 ppd` both times - was on the **120 m** tier, and the version and
  zoom were not recorded, so keep it as a ratio to beat rather than a benchmark. Note the caps roughly double
  the slope energy and put far more pixels over the edge-refinement threshold, which is a plausible part of
  that difference but was not measured as its cause. The zoom readout fixes what pitch the app draws at: 3,474 km divided by
  the zoom laid down the panel's smaller side, so 3,333 % is about 104 km of latitude and a roughly **150 m**
  mask pixel, inside the ~474 m gate where the near field engages. At that pitch with the Sun near the
  horizon the near field measured 0.9 to 1.1 times the coarse march, so a slow redraw in a polar scene there
  is mostly the option's own viewport-resolution mask and edge pass; the 2.0 to 4.0 times figure belongs to
  a lit field.
- **The colour upgrade is deliberately deferred, not forgotten.** WAC_EMP carries seven bands at 152 px/degree
  (~200 m/px) and the 643 nm band at 304 px/degree (~100 m/px), each with polar-stereographic tiles for
  60-90°, so the albedo fill past ±70° can be replaced with real data in the projection the plugin already
  uses; LROC publishes the seven-band set as a 6.4 GB ZIP and the 304 ppd band as an 18.6 GB ZIP. That is a
  different class of download and still needs a human read of the redistribution terms. The same section of
  the plan now also tables the other ceilings - a 10 m/px LOLA cap over 87.5-90° at 460 MB per pole, GLD100
  at 100 m spacing which its own publishers put at ~300 m of real resolution, and the NAC polar mosaics at
  189.5 GB each - in [the polar terrain plan](LUNAR-POLAR-ELEVATION-PLAN.md) under "Other ceilings".

## Behaviour to preserve

- **A map is converted only from a file that matches its pinned hash.** Installed state is judged on the
  converted cache (`CacheBytes(asset.Path)`), while the hand-back route looks for the published NASA file
  name beside it (`SourcePath`/`SourcePresent`, then `InstallLocalAsync`). Nothing reads that file until
  the length and SHA-256 have been checked, so a lookalike installs nothing, is not deleted, and the
  status line says "That file did not match" rather than "Download failed".
- **A menu tooltip names the row; the dialog carries the detail.** The map and cache row headers already
  print the name, resolution and download size, so their tooltips stay to one line and the confirm popup
  carries source, free space, conversion and usage. `AssertBriefTooltips` guards the length, and
  `DescribeNasaAsset` is internal precisely so the per-map wording - including that the 8K gain shows in a
  deep zoom print - remains pinned after moving out of the tooltip.
- **The manual route is two popups, not one.** While no source file is present the popup shows the source
  link and the cache folder, and says the folder may need creating - it only appears once a map has been
  installed. Once the file is there, `ConfirmNasaLocal` builds the same window with `showSource: false`:
  no link, no folder box, no description paragraph, just the exact file that will be read, the size of the
  cache the conversion produces and the room it needs, and the promise that Unphased deletes that file once
  the conversion succeeds. Do not add a manual cleanup step; the delete already happens in `InstallLocalAsync`.
- **Free space is asked for by route, not by map alone.** `NasaAsset` stores the measured
  `ConvertedBytes`, and the two thresholds come from it: `MinimumFreeBytes` for a download, which holds the
  fetched source and the converted cache at the same time, and `LocalFreeBytes` for a hand-fetched file,
  which is already on the drive and so only needs the cache. Asking the hand-back route for the download
  figure told observers 2.4 GiB of a 2.4 GiB file had to appear twice. The measured sizes are tabled in
  [lunar atlas validation](LUNAR-ATLAS-VALIDATION.md#source-and-cache-sizes).
- **Colour maps are described by what differs, and the shared source is stated once.** The four colour maps
  are renderings of one LROC mosaic at 399 m per pixel, so no row may imply a resolution difference:
  `DescribeNasaAsset` says the 2019 maps are crisper and the 2025 map carries colour depth, while
  `ColourSourceNote` states in the popup that the mosaic stops at ±70° and the caps are an albedo fill.
  The measurements behind that wording come from `ComparesTheTwoFullSizeColourMosaics` and are tabled in
  [the validation notes](LUNAR-ATLAS-VALIDATION.md#what-the-two-full-size-colour-maps-actually-carry).
- **Option rows carry their own words.** The plugin's toggle switch shows only ON or OFF
  and ignores `Content`, so an option whose only label is text on the control itself
  reaches the screen as a bare switch. Name every `CheckBox` with a sibling `TextBlock`,
  as the Atlas Options rows do; the wiring tests assert both the wording and that no
  switch stands unlabelled.
- **Label sizes are absolute, not a multiplier.** `LabelMetrics(size)` returns the text size
  and the chip padding each of the **eight** stops draws. Stops 0 and 1 (8/10 and 9/12 units)
  sit below the 11/13 base the map used before; stops 2 to 7 are that ladder unchanged, 10 %
  per step. A size saved under the old six stops moves up two on load, once, marked by
  `atlasLabelSizesShifted` in the settings file, so an existing panel keeps the lettering it
  had instead of shrinking on upgrade.
- **The label allowance is per side of the terminator.** `OverlayFloors(...).LabelBudgetPerSide`
  is what one half of the disc may name - 150 each at All, 90 up to the 70 % stop. The lit and
  unlit halves queue separately (`litNames` / `nightNames` in `DrawNamedFeatures`), which is the
  only reason switching the night overlay on cannot take the lit side's names away. Keep it a flat
  count: it ignores zoom and viewport area, and the printed page asks for the same number as the
  screen, so everything displayed is printed. `MinorFloor(radius, fitRadiusPixels)` decides which
  features are eligible and is shared by both paths for the same reason. The outline floors stay
  unlinked from the allowance on purpose, so unnamed rims keep arriving as the user zooms.
  `FindLabel` still drops a name when its four slots are taken and there is no text caching, so
  raising the number past 150 per side means revisiting both.
- **Print options carry paper shape as well as gain.** `PrintOptions.Orientation` reaches
  `ChartPrint.Show` (the print ticket) and `PrintOptions.Paper` (the preview sheet), and the Atlas
  preview cache rebuilds whenever the shape changes. The orientation row appears only where a
  preview exists, because that is where the crop follows the paper; the planner keeps one layout.
  Brightness has three stops, 0% / +12% / +25%, and 0% means no gain at all. The
  **default follows what is on screen**: a photograph opens on +12 % because paper prints photos
  darker than a monitor, the flat Atlas opens on 0 % because its grey fills are already the printed
  tones (`DefaultPrintOptions` reads `PrintIsPhoto`).
- **The Earth-facing print popup's "Fit full disk" uses the zoom group's Fit.** The print
  crop has always been the live view (`CapturePrintJob` reads the current zoom, centring and
  `VisibleRaster`), so the popup calls `LunarAtlasView.FitForPrint`, which runs
  `ResetZoomCommand` on the view model and captures the job again. `Resources.OnPrintAtlas` keeps the
  job in a local that the preview and the print both read lazily - do not capture it once up front,
  or the popup's Fit would print the old crop. `FitForPrint` returns the previous job when the view
  cannot be captured yet, so the preview keeps an older crop instead of blanking. The owner asked for
  the button **in the row under the preview, left of Print and Cancel** (0.11.7.3); a test pins that
  row, so do not move it back into the "Print preview" caption line.
- **Observatory clock.** Each N.I.N.A. profile can select an observatory time zone.
  Windows local time is the fallback. Keep UTC instants for astronomy and convert
  them at night boundaries, chart labels and alert display. The Atlas controls use
  UTC. The planner worker owns a 96-night cache and a rolling window of up to 51 nights.
- **Date selection and background work.** The picker identifies a night by its
  morning date, with the frame anchored at the preceding local noon. Keep the
  requested date visible while loading and when no night is available. Background
  results must respect the latest date and zoom. Window growth uses calendar days
  across daylight-saving changes. Publish UI changes on the dispatcher and drop
  queued callbacks during shutdown. See the
  [planner tests](../tests/UnphasedNina.Tests/Features/planner/).
- **Chart rendering.** Keep the shared altitude scale at **+90° to −24°** and
  clip curves at the plot boundaries. Mouse scrubbing follows the pointer
  continuously. Custom horizon uses the selected object's azimuth and supports
  one reference object at a time.
- **Overlays and lunar alerts.** Keep the 10-target display cap and preserve
  enabled targets when filling open slots. Experimental occultations start off
  each session. Deep-sky proximity is separate and uses the catalogue centre
  and longest dimension. Forward searches run off the UI thread for up to 90 days.
- **WPF tests.** Use [`WpfHost`](../tests/UnphasedNina.Tests/WpfHost.cs) for
  fixtures that need a WPF application. [`TestEnvironment`](../tests/UnphasedNina.Tests/TestEnvironment.cs)
  redirects N.I.N.A. data to a unique test directory to protect live settings.

- **Feature descriptions.** [`PillarIdentityTests`](../tests/UnphasedNina.Tests/Features/settings/PillarIdentityTests.cs)
  checks shared feature names and artwork. The Options page and catalogue
  listing share their full descriptions. The README has its own introduction
  and feature descriptions.
