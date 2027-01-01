# Unphased Nights verification

Use the [paired source setup](../README.md#build-from-source). Record the
plugin commit, Core commit, consumption mode and host version with results.
Run the Core suite separately in its own checkout. Historical download
links describe the releases named there.

For each [affected scenario](../CONTRIBUTING.md#feature-scope), distinguish source tests, packaged files and installed-host observations. Identify the candidate, Core inputs, N.I.N.A. build and backend used. Record expected and observed behaviour, including any fallback. Leave unexercised paths open.

## Package

Requires N.I.N.A. 3.2.0.9001 or later on Windows x64.
Qualification targets include Stable 3.2 (3.2.0.9001), Beta 3.2 HF1 RC2 (3.2.1.3002).

Check the [release procedure](RELEASING.md#review-the-package) against the selected ZIP.
Confirm that the target framework is .NET 8 and that the assembly and
manifest agree on the minimum N.I.N.A. version. Verify the
installer checksum against the manifest and the source notice against the
plugin commit and its committed Core pin. Open both links without signing in.

Check the plugin, native renderer, private dependencies, symbols and
licence notices. The host supplies N.I.N.A. assemblies. The default package includes Medium lunar imagery and elevation. Additional image sets are separate downloads. See [third-party notices](../THIRD-PARTY-NOTICES.txt) for data
credits and licences. Check installation without those sets before testing imports.

## Installed host qualification

Use the [qualification levels](RELEASING.md#qualification-levels) to select
extended scenarios and document any evidence reused. Always verify the actual
installer on the minimum and advertised hosts. Keep prior results attributed
to their original builds.

Use the [candidate installation procedure](RELEASING.md#verify-the-candidate-in-nina)
to stage the matching ZIP and manifest. Check the product revision of
`UnphasedNina.dll` and compare every staged file with the ZIP. Staging
alone cannot verify the installed host. Use authorised test installations,
isolated profiles and disconnected equipment. Preserve settings, the layout
and the previous plugin before installing.

- Test the **same installer SHA-256** on the exact `MinimumApplicationVersion`
  in the manifest, current Stable, applicable Beta (including an offered RC)
  and additional regression hosts in the notes. One run covers identical hosts.
- Nightly testing is optional unless this release claims a specific build.
  A claim requires a pass on that exact installed build with the same final
  installer. Otherwise withdraw the claim and review the revised candidate.
  Record optional skips, failures and unavailable hosts accurately in the
  release record. An isolated Nightly failure is advisory. Investigate any
  shared regression on required hosts before proceeding. A Nightly result
  cannot replace the minimum or another required host.
- Verify discovery and compare all installed files with the ZIP. Reject stale
  files. Record the executable version, installer and installed file hashes,
  loaded module paths, actual backend, logs and results for each build.
- On a fresh profile, start with the [Orrery first-frame check](#native-orrery-candidate-checks)
  before changing the layout. Then use the [central Imaging dock](#imaging-dock-setup-for-a-fresh-profile)
  for Planner dates, navigation and [Atlas redraw and cache checks](#atlas-header-and-cache-import).
- Confirm clean shutdown, restored state, unchanged file hashes after restart
  and recovery of the previous installation. Include upgrade and rollback
  from an installation containing the older WebView2 files.
- Compare results with the release notes. Repeat qualification for any rebuilt
  installer, including changes to embedded catalogue text. For major releases
  retain inputs, digests and raw timings. Compare with previous runs and a
  second machine where available. Keep checks reproducible with public tooling.

## Host behaviour

Unphased Nights provides its own dock in N.I.N.A.'s Imaging tab. Night Planner can compare observing windows and multiple altitude curves, including a target selected in the Framing Assistant. Lunar Atlas draws a time-dependent, observer-specific Moon globe from local data. The plugin reads the active profile and framing target. Equipment and sequence operations remain with N.I.N.A.

## Imaging dock setup for a fresh profile

1. Open **Imaging** and show **Unphased Nights**. A fresh profile can place the plugin in a narrow side dock. Complete any [first-frame checks](#native-orrery-candidate-checks) in that layout before continuing.
2. Drag the **Unphased Nights** title bar over the main central **Image** pane. Drop it on the **centre** docking target. Confirm **Unphased Nights** and **Image** appear as tabs in the same pane. If the plugin floats or opens beside **Image**, drag it onto the centre target again.
3. Select **Unphased Nights**, maximise the N.I.N.A. window and drag the surrounding pane dividers outwards to give the viewport as much space as possible within **Imaging**. Use this layout for normal testing and screenshots.
4. Switch to **Image** and back to **Unphased Nights**. Confirm the view renders in the expanded pane. Record the original narrow and expanded results separately when testing both layouts.

## Native Orrery candidate checks

Check the plugin folder separately from the host files. Verify a fresh
installation and an upgrade. Expect `renderer/Unphased.Orrery.dll`,
its dependency manifest, both SkiaSharp libraries, `renderer/atlas_gpu.dll`,
both WGSL shaders, the root and renderer copies of `Unphased.Wgpu.2553D71226C96F97.dll`,
and `orrery/states.bin`. Confirm that the renderer opens offline without
scene scripts, a browser or a JavaScript engine. Reject leftover WebView2,
ClearScript, V8, private Newtonsoft.Json files and `orrery/viewport.html`.
Inspect the active renderer paths separately from any copies loaded by
other plugins or by N.I.N.A.

1. **First frame.** In an offline disposable guest, keep the initial 800 × 600
   window and default dock unchanged. In **Imaging**, select **Orrery** from
   **Night Planner**. Capture the overview before resizing, redocking or
   moving the camera. A timestamp or a ready indicator alone does not count.
2. **Compact controls.** Check the timestamp, reach the readout with Tab,
   open it with Enter and dismiss it with Escape. Check long text and the
   optional Atlas action at maximum zoom. Verify the scene stays visible.
3. **Expanded view.** Follow the [fresh-profile setup](#imaging-dock-setup-for-a-fresh-profile).
   Check all 48 destinations, site and horizon, shadow presets, the three
   spacecraft families, palettes, View from Earth and Switch to Atlas.
   Verify the selected time transfers to Atlas. Return to the original
   narrow width and change focus to rule out a stale image.
4. **Lifecycle.** Exercise playback, background idle, unloading, offline
   reopening and coexistence with other plugins. Return from Planner and
   check that the previous camera and time are restored with playback paused.
5. **Backends.** Repeat the startup and layout checks with the guest vGPU
   disabled to exercise adapter absence. Confirm the actual GPU and software
   paths from logs. Record host version, layout, backend and outbound attempts
   separately from staged tests. Visible rendering alone cannot establish
   that no network requests were attempted.

## Atlas camera and overlays

Run the lunar camera check below at normal and narrow dock widths. Check control access separately from the camera result.

Pan and zoom a lunar feature, switch between Earth and Globe Photo, then rotate.
Check that a visible centre feature stays centred, shadows refine on release and Fit
keeps the rotation at 100%. Reset All should restore the Earth-facing horizon.
With no imported Mars cache, search for Olympus Mons, toggle sites and check the four
rover paths. Import a partial catalogue and verify its own layers take precedence.
On Saturn toggle Ring labels, hide rings and return to the body after switching away.
Check narrow gaps at high zoom and idle responsiveness with labels enabled.

### Fixed terrain acceleration

Set `UNPHASED_LUNAR_PERF_CACHE` to an extracted fixed lunar cache and
`UNPHASED_REQUIRE_GPU_SHADOWS=1` on a Vulkan test machine. Run the explicit
`CheckDockShadowZoom`, `MeasureSettledGlobe` and `CompareDockTerrain` tests for
each of 16 and 64 ppd. Check initial Photo, moving Globe photo, settled balanced
and full shadows at 1×, 7× and 24×, and the explicit CPU control. Compare the
same terrain at both poles and the terminator, including full-disc widths on
either side of 1,536 and 1,833 pixels. Keep mean alpha error at most 0.30 and
at most 0.01% of pixels with error of 16 or more. Check cancellation, memory
rejection, simulated dispatch failure and recovery. Repeat `CheckDockShadowZoom`
in an isolated process without a Vulkan adapter with
`UNPHASED_REQUIRE_GPU_SHADOWS=0`. Verify CPU completion and zero GPU shadows.

## Atlas header and cache import

In the Imaging dock, select the Atlas title beside Night Planner to return to the last body. Use the arrow beside it from either view to select a body or **Import…**. The check marks the current body. The second line shows its cache name or **No cache installed**. Both basic globes remain available without imagery.

Use a test profile with disposable cache installations. Check the following in the narrow dock and the [expanded central pane](#imaging-dock-setup-for-a-fresh-profile). Confirm the Atlas redraws after switching bodies and resizing.

1. Navigate to the title and arrow with Tab. Open the menu with Enter, select a body with the arrow keys and Enter, then reopen and dismiss with Escape. Check zoom and camera restoration across rapid switches.
2. Import a ZIP for the other body. Cancel first and verify the current body and both installations are unchanged. Confirm the second time and check that Atlas switches only after success. Repeat in the reverse direction and verify both labels.
3. When replacing an installed cache, verify the estimated backup size and that **Keep previous cache as backup** starts unchecked. Leaving it unchecked removes the previous installation after activation. Enable it to retain a backup. Verify both choices and confirm that a damaged ZIP leaves the original usable.

Check lunar layer tooltips, Mars layer credits and the other bodies’ credit
lines after reopening offline. Include a legacy cache and a current export.
Verify that inconsistent product details or a mismatched declared digest
leave the previous installation intact. No checksum prompt is required.

For local import coverage, set `UNPHASED_CACHE_EXPORT_LIST` to a text file
with one absolute ZIP path per line. Supply a single-body export for each
supported body and optionally the complete image cache bundle. Run
`dotnet test UnphasedNina.slnx -c Release --filter FullyQualifiedName~ImportAndReopenExportedCaches`.
The test uses temporary installation directories.

## Astrometry

Planet altitude and azimuth use N.I.N.A.'s `NOVAS.Place` with an Earth-surface observer and its `AstroUtil` coordinate utilities. Deep-sky target overlays use N.I.N.A.'s SOFA topocentric conversion after the Framing Assistant coordinates are normalized to J2000.

Sun and Moon planning uses the pinned Astronomy Engine package. The same core library calculates the observer and sunlight direction in the Moon's body-fixed frame, including light time and lunar orientation. Sharing that core keeps the plugin and standalone [Unphased Atlas Cache Builder](https://github.com/zakky2k/unphased-atlas-release) preview on the same geometry. The topocentric altitude and phase calculations are local and are refreshed for the selected time and site.

In the development checkout, `NightAccuracyTests` checks the planning calculations against independent reference data. `LunarAtlasGeometryTests.MatchesHorizons` checks observer and Sun coordinates, illumination, disk orientation, and the horizon orientation derived from azimuth and altitude against JPL Horizons for Prague and Sydney. `OverlayAltitudesAgreeWithIndependentEphemerisAndFollowTheLatestFrame` exercises the plugin's NOVAS and SOFA adapters against Astronomy Engine and checks the chart update path. The adapter test uses the host's native astrometry files.

## Historical results

### Lunar Atlas benchmark

On 8 December 2026, the Ryzen 9 9950X3D desktop and Intel N100 MeLE each passed 32 display-mode cases. Both used the same benchmark source, photo and elevation fixtures, and 1,280 × 1,024 viewport. The figures below are CPU-only median settled times in milliseconds with low shadows. Each cell shows full disk / maximum zoom.

| Mode (maximum zoom) | Ryzen 9 9950X3D | MeLE Intel N100 |
| --- | ---: | ---: |
| Atlas (1,200%) | 221 / 205 | 345 / 467 |
| Photo (1,200%) | 268 / 520 | 437 / 834 |
| Globe view (1,200%) | 558 / 548 | 576 / 579 |
| Globe Photo (2,400%) | 562 / 575 | 626 / 638 |

The desktop ran at its local console with N.I.N.A. open. The MeLE ran in a Remote Desktop session with N.I.N.A. closed. Both runs also tried the GPU-enabled profile. Neither reported GPU photo, terrain shadow, or slope compute stages. The measurements cover Atlas rendering with the benchmark fixtures. Compact - MedDetail, Night Planner scrubbing, and interactive globe rotation were outside this run.

### 1.11.0.0 native Orrery review

The staged plugin uses the native WebGPU renderer. The 1.10 checks below describe the previous embedded viewport. After the loader and mock-profile checks, the owner authorised a clean installation in disconnected Windows Sandbox guests. N.I.N.A. 3.3.0.1074 passed 12 dock opens across Vulkan, explicit DX12 and genuine software fallback. The host attempted its manifest and artwork requests before the dock opened. Both failed offline. The artwork request is tracked separately. The installed-host comparison then passed 176 timed opens and verified file restoration on two PCs with other plugins present. A separate WPF check exercised wheel and keyboard input, drag through the adapter and layout scaling up to 200% on one monitor.

#### Beta candidate checks

The 1.11.0.0 Beta ZIP from `4677697` passed on two Windows x64 hosts running N.I.N.A. nightly 3.3.0.1074. Both installations matched all 47 package files, opened 14 Atlas workspaces and passed restart and rollback checks. The disconnected Windows Sandbox run covered first frame, camera and time restoration, playback, palettes, resize and UTC handoff. The second host used process-specific HTTP blocking.

The earlier stable and HF1 RC2 checks below apply to the previous renderer.

#### Future host checks

These two checks are optional follow-up work. Neither is required for the 1.11.0.0 Beta.

1. With the staged native build loaded, move the dock between two physical monitors at different scales and back. Check pointer alignment, drag, wheel zoom, text and the first image after the move. Switch to Planner and reopen with the camera and UTC restored paused.
2. On an approved test rig without equipment attached, exercise native graphics device loss during playback. Confirm that N.I.N.A. stays responsive, presents a visible recovery or error, releases the old dock and allows a working reopen. Record adapter, backend and logs. A missing adapter at startup and a lost browser device are separate cases.

### 1.10.0.0 Beta host checks

Requires N.I.N.A. 3.2.0.9001 or later. Tested successfully on stable 3.2.0.9001, HF1 RC2 (3.2.1.3002-rc) and nightly 3.3.0.1074.

| Host | Development build checks |
| --- | --- |
| Stable 3.2.0.9001 | Planner and Lunar Atlas loaded. In Windows Sandbox on the stable build, the Orrery appeared after resizing the N.I.N.A. window. |
| HF1 RC2 (3.2.1.3002-rc) | Orrery rendered on first open, after returning from Atlas and after resizing. |
| Nightly 3.3.0.1074 | Orrery opened on two Windows hosts without Hocus Focus after the assembly resolution fix. |

These observations apply to development builds. Repeat the checks with the packaged release candidate.

### N.I.N.A. 3.3.0.1071 nightly verification

On 8 December 2026, automated and manual compatibility checks for Unphased Nights **1.0.0.0 Beta** completed successfully on N.I.N.A. **3.3.0.1071 Nightly**.

- An isolated .NET 10 build of the published 1.0.0.0 source used the installed nightly's managed assemblies. The default automated suite passed 360 tests, with 2 skipped and 0 failed.
- The exact binaries from the public 1.0.0.0 installer passed 316 plugin tests in a separate .NET 10 run against the same nightly assemblies, with 2 skipped and 0 failed. The separately run native astrometry check also passed using the nightly's bundled NOVAS and SOFA libraries.
- The maintainer reran the in-app checks with 1.0.0.0 after manually deploying Compact - MedDetail and confirmed that Night Planner and Lunar Atlas worked as expected, including planner overlays, Atlas Photo and Globe views, and zoom.

[Unphased Nights 1.0.0.0 Beta release and matching source ZIP](https://github.com/zakky2k/unphased-nights-plugin-release/releases/tag/v1.0.0.0)
