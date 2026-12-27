# src/ — implementation contracts

These instructions apply to work under `src/` (UnphasedNina).
The root [AGENTS.md](../AGENTS.md) governs the whole repository and takes
precedence; this file adds implementation contracts for this directory only.

## Architectural boundaries

Verified contracts; [PLUGIN-ARCHITECTURE.md](../docs/PLUGIN-ARCHITECTURE.md)
carries the plugin architecture overview.

- **Dependency direction.** UnphasedCore references no other project in the
  repository (verified from UnphasedCore.csproj); UnphasedNina references
  Core. Tests consume the production projects; production code never
  references tests.
- **Component ownership.** The sibling Core project holds shared calculations and
  contracts (viewer stage policy `ViewerRenderPolicy`, terrain-shadow request
  `TerrainShadowRequest`, display formatting `DisplayFormat`).
  src/UnphasedNina/Features holds WPF and host integration. Fix shared
  behaviour in shared production code when it belongs there.
- **Platform-independent calculations.** Night calculations are owned by
  UnphasedCore: `NightCalculator` is pure host-independent computation with
  no display preferences, and Core owns the frame and seam rules
  (`ObservingNight`, `PlannerChart`). `NightFrame` in
  src/UnphasedNina/Features/planner is a compatibility wrapper for plugin
  callers and holds no logic. `NightAccuracyTests` in UnphasedCore.Tests
  gates them against reference golden values.
- **Rendering backend and fallback.** The viewer stage policy selects CPU or
  permits a GPU attempt from requested mode, workload eligibility and
  available resources; render adapters own capability checks, kernels and
  resource lifetimes. Unsupported hardware, unavailable helpers and
  allocation failures keep the CPU fallback. A successful CPU fallback is
  never evidence of GPU qualification. Frame evidence includes the observed
  backend and reason per reported stage.
- **Native renderer and host integration.** The N.I.N.A. dock keeps native
  bitmaps and accepts a result only while its request owns the viewport.
  Cache limits and body-specific rendering stay in their adapters.
- **Orrery boundaries.** The shared JavaScript scene executes inside
  Unphased.Orrery.dll through ClearScript/V8; the plugin reaches it only
  through DockRuntime's isolated AssemblyLoadContext. The production GPU
  bridge lives in `unphased-core` under `src/UnphasedCore/Orrery/Renderer/Native`.
  Core's `tools/OrreryVerification` contains verification tools. The plugin selects GPU
  acceleration independently of scene execution and falls back to the CPU.
  WebView2 is outside production code. See the native orrery section of the plugin architecture
  document.
- **Display and clock formatting.** Options stores date order, clock cycle
  and label position per N.I.N.A. profile. WPF uses UnphasedCore
  `DisplayFormat`. Reformat existing labels from typed values on a display
  change. Never feed display text to calculation, session, sorting or export
  identity paths. Native pickers use device settings; numeric UTC edits use
  24 hours.

## UI and formatting contracts

- Use **+** to increase a value and **−** to decrease it. This applies to
  dates, times, counts and zoom. Include the step unit where useful, such as
  **− day**, **+ hr** or **+ min**, and give each control an accessible name
  or tooltip. Use chevrons for navigation or disclosure when they do not
  adjust a value. ReferenceHost verifies the direction and value of shared
  actions. WPF tests verify visible labels and the controls they drive.
- Use `Local: HH:mm (UTC±HH:mm)` for the default observing-site clock. Put
  the fixed `UTC:` prefix inside the UTC editor's frame and keep the typed
  value separate from the prefix. Show the UTC date separately where it
  disambiguates editing. Preserve seconds in the controls that accept them
  and the distinct `MTC:` prefix for Mars sol time.