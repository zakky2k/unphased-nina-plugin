# Unphased Nights verification

Use the [paired source setup](../README.md#build-from-source). Record the
plugin commit, Core commit, consumption mode and host version with results.
Run the Core suite separately in its own checkout. Historical download
links describe the releases named there.

## Package

Check the [release procedure](RELEASING.md) against the selected ZIP.
Confirm that the target framework is .NET 8 and that the assembly and
manifest agree on the minimum N.I.N.A. version (3.2.0.9001). Verify the
installer checksum against the manifest and the source notice against the
versioned source snapshot.

Compare every archived file with the staged inventory. Check the plugin,
native renderer, private dependencies, symbols and licence notices. The
host supplies N.I.N.A. assemblies. Optional Atlas image sets are separate
downloads. See [third-party notices](../THIRD-PARTY-NOTICES.txt) for data
credits and licences. Check installation without those sets before testing imports.

Test the same installer on the current N.I.N.A. stable release, Beta
(including an RC offered on that channel) and nightly. Also cover the
declared minimum and any additional regression versions if different.
For each build, record the executable version, installer SHA-256, rendering
backend and outcome. Check the release notes against those results before
publication. Earlier results apply only to the builds identified below.

## Host behaviour

Unphased Nights provides its own dock in N.I.N.A.'s Imaging tab. Night Planner can compare observing windows and multiple altitude curves, including a target selected in the Framing Assistant. Lunar Atlas draws a time-dependent, observer-specific Moon globe from local data. The plugin reads the active profile and framing target. Equipment and sequence operations remain with N.I.N.A.

## Native Orrery candidate checks

[Stage the matching installer and manifest](RELEASING.md#verify-the-candidate-in-nina). Confirm the revision in the product version of `UnphasedNina.dll`. Expect `renderer/Unphased.Orrery.dll`, `renderer/atlas_gpu.dll`, `renderer/wgpu_native-release.dll` and both WGSL files. Reject an overlay with the old WebView2 loader, bindings or `orrery/viewport.html`. Check the plugin folder separately from the host's own files.

On the approved test installation, open Imaging and select Orrery without touching the camera or resizing. Check a visible overview, 48 destinations, site and horizon, preset shadows, all three spacecraft families, palette changes and a return from Planner with the previous time and camera paused. Test narrow and wide layouts, View from Earth and Switch to Atlas. Check offline reopen, background idle, unloading, coexisting plugins, software fallback at startup and upgrade or rollback with older WebView2 files present. Record the observed backend and check for outbound attempts independently of visible rendering.

## Atlas header and cache import

In the Imaging dock, select the Atlas title beside Night Planner to return to the last body. Use the arrow beside it from either view to select a body or **Import…**. The check marks the current body. The second line shows its cache name or **No cache installed**. Both basic globes remain available without imagery.

For verification, use a test profile with disposable cache installations. Check the following in a narrow and a wide dock.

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

The declared minimum remains 3.2.0.9001. Earlier stable and HF1 RC2 checks below apply to the previous renderer. Repeat package verification for any rebuilt candidate, including a rebuild that changes embedded catalogue text.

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
