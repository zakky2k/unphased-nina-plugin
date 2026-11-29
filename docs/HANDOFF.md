# Handoff

## Baseline

The published [installer](../README.md) stays **0.9.0 Beta**, with assembly version **0.9.0.0**.
main carries the working version **0.9.1.1** — not a release — with the Lunar Atlas feature in
progress. The plugin targets **.NET 8 for Windows** and requires
**N.I.N.A. 3.2.0.9001** or later. Use the **.NET 10 SDK** pinned in
[`global.json`](../global.json) and use N.I.N.A. 3.2 as the host compatibility reference.

## Lunar Atlas (in progress, 0.9.1.1)

- The atlas views live in [`Features/atlas/`](../src/UnphasedNina/Features/atlas/); the shared
  maths is [`LunarAtlasGeometry`](../src/UnphasedCore/LunarAtlasGeometry.cs) in UnphasedCore.
- [LUNAR-ATLAS-VALIDATION.md](LUNAR-ATLAS-VALIDATION.md) records the JPL Horizons comparison,
  the package-size budget and the Windows render measurements for the current state.
- Regenerate the bundled vector map with [`tools/prepare-lunar-atlas.py`](../tools/prepare-lunar-atlas.py)
  (IAU/USGS KMZ + mare shapefile → `assets/lunar-map.tsv.gz`).
- Photo ships an embedded 8K NASA color JPEG (`assets/lroc_color_8k.jpg`). Both views work
  offline with the bundled maps. The 16K color and elevation upgrades are explicit
  downloads. Regenerate the embedded texture with
  [`tools/prepare-lunar-photo.py`](../tools/prepare-lunar-photo.py) (NASA 8K TIFF → JPEG q90 4:4:4).
- Both views composite the same mask from `LunarShadowRelief`. The Shadow slider changes
  the mask's opacity. The phase edge is antialiased over one mask pixel and the same mask
  carries cast shadows. Photo uses the same slider to fade in directional slope lighting.
- Run the atlas WPF smoke tests in a separate `dotnet test` invocation from
  `RenderThePanelAtTwoWidths`; both create WPF applications and clash in one run.
- CHANGELOG.md carries an in-development entry for 0.9.1.1; there is no download link or
  catalogue manifest for it until it is released; follow [RELEASING.md](RELEASING.md) when it is.

## Where to start

- [`UnphasedCore`](../src/UnphasedCore/) calculates night data. The
  [WPF planner](../src/UnphasedNina/Features/planner/) owns date selection, zoom,
  multi-night stitching and rendering.
- The [README build commands](../README.md#build-from-source) cover both projects.
  Use the [contributor guide](../CONTRIBUTING.md) for local deployment and opt-in tests
  and the [release guide](RELEASING.md) for packaging and catalogue submission.

## Behaviour to preserve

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
