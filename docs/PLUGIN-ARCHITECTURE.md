# Unphased Nights plugin — architecture

Self-contained, plugin-scoped architecture for the Unphased Nights N.I.N.A.
plugin. It describes component responsibilities, the rendering strategy and
the host contracts as they apply to the plugin, verified against the
production source, build inputs and runtime behaviour. Cross-product
statements for the wider Unphased product are out of scope and are not
restated here.

## Project layout and dependency direction

The solution (`UnphasedNina.slnx`) builds four projects:

- `src/UnphasedCore` — platform-independent calculations and contracts. It
  references no other project.
- `src/UnphasedNina` — the N.I.N.A. plugin (assembly `UnphasedNina`). It
  references UnphasedCore and imports the shared build props and targets from
  `build/` (`Nina.props`, `Plugin.props`, `Nina.targets`, `Plugin.targets`).
- `tests/UnphasedCore.Tests`, `tests/UnphasedNina.Tests` — the test suites,
  which consume the production projects.

Production code never references tests. The `tools/` projects are not part
of the solution build: `OrreryNative` builds the shared native renderer
assembly (`Unphased.Orrery.dll`), `OrreryPack` is a packaging verification
tool, `ReferenceHost` is a standalone verification host, and `OrreryD2`
carries the D2 bridge source, build targets and WebGPU layer. The shared
scene scripts and binary data live in `tools/orrery`.

## UnphasedCore — shared calculations and contracts

UnphasedCore owns the host-independent computation and the contracts shared
across hosts:

- Lunar and planetary geometry, terrain, shadow masks and tile selection
  (`LunarAtlasGeometry`, `LunarTerrainGrid`, `LunarShadowMask`,
  `AtlasTileSelection`, `AtlasBodies`).
- Night and observing-window calculation (`NightCalculator`,
  `ObservingNight`, `PlannerChart`), with no display preferences.
- Viewer rendering stage policy (`ViewerRenderPolicy`) and the
  terrain-shadow request contract (`TerrainShadowRequest`).
- Display formatting (`DisplayFormat`) for dates, clocks and labels.
- Embedded catalogue and display resources (planetary product data, atlas
  body definitions, planner palettes, viewer display settings) compiled into
  the assembly.

## UnphasedNina — plugin and host integration

UnphasedNina is the N.I.N.A. plugin. `src/UnphasedNina/Features` holds the
WPF views and host integration: the lunar and planetary atlas dock
(`Features/atlas`), the night planner (`Features/planner`), the orrery
presentation (`Features/planner/OrreryView.cs`, `OrreryVM.cs`) and the
Options pages (`Features/settings`). `NightFrame` in `Features/planner` is a
compatibility wrapper for plugin callers; the calculation logic stays in
UnphasedCore. The plugin depends on the N.I.N.A. host assembly
(`NINA.Plugin`) and the astronomy engine package, both pinned in
`UnphasedNina.csproj`. `tools/OrreryNative/DockRuntime.cs` is compiled
directly into the plugin and owns the orrery assembly-loading boundary
(described below).

## Atlas dock rendering

The atlas dock renders lunar and planetary surfaces and keeps native bitmaps;
it accepts a render result only while its request owns the viewport. The
viewer stage policy selects CPU or permits a GPU attempt from the requested
mode, workload eligibility and available resources; render adapters own
capability checks, kernels and resource lifetimes. Unsupported hardware,
unavailable helpers and allocation failures fall back to the CPU path. A
successful CPU fallback is never evidence of GPU qualification. Frame
evidence records the observed backend and reason per reported stage. The GPU
kernels ship embedded (`LunarGpuShadow.hlsl`, `LunarGpuPhoto.hlsl`).

## Native orrery architecture

### Shared scene and execution engine

The authoritative shared scene is the JavaScript in `tools/orrery/scene.js`.
It executes inside `Unphased.Orrery.dll` through a ClearScript V8 engine
(`V8ScriptEngine` with `AllowReflection = false`), which is runtime
compilation of the scene against C# host functions — no browser is involved
in the plugin path. `adapter.js` reproduces the webview message shape
in-process so the same scene code runs unchanged. The scene receives its
catalogue and model data (embedded or read from the `orrery/` folder) through
host calls and emits drawing commands that the surface renders.

### Renderer assembly and surfaces

`Unphased.Orrery.dll` is built by `tools/OrreryNative/OrreryNative.csproj`
from `Entry.cs` plus the shared `tools/OrreryComparison` implementation
(`NativeSurface.cs`, `WebSurface.cs`, `Drawing.cs`, `Spacecraft.cs`,
`Timings.cs`), compiled with `NATIVE_ONLY` and `PLUGIN_DOCK`. `ISurface` is
the production surface contract. `NativeSurface` is the production
implementation: it hosts the V8 engine, composes frames with SkiaSharp and
presents them to WPF. `WebSurface.cs` also carries the legacy WebView2
implementation, which the `NATIVE_ONLY` define compiles out; it is retained
unchanged for historical reference, and its structural separation from the
production contract is future work, not current architecture.

### Isolated assembly loading

The plugin never statically references the renderer. `DockRuntime`, compiled
into `UnphasedNina`, creates a dedicated `AssemblyLoadContext`
(`"Unphased.Orrery"`), loads `renderer/Unphased.Orrery.dll` by reflection
from that context, and resolves the renderer's dependencies from the
`renderer/` folder beside it. No process-wide assembly resolver is
registered. This keeps the renderer's dependency closure isolated from the
plugin and the host.

### WebGPU bridge and backend selection

`tools/OrreryD2` carries the native acceleration layer: `bridge.c` compiles
to the `atlas_d2.dll` bridge, `WebGpu.cs` (a partial `Gpu` class) invokes it
through P/Invoke (`openD2`, `uploadD2`, `meshD2`, `beginD2`, `drawD2`,
`readD2`), and the `globe.wgsl`/`ship.wgsl` shaders run through
`wgpu_native-release.dll`. `WebGpu.Register` exposes the bridge to the
shared scene's V8 engine. GPU backend selection (Vulkan first, Direct3D 12
explicit, a low-power flag) is independent of shared-scene execution: the
scene always runs in V8, and the GPU layer is an optional acceleration
around it. When acceleration is unavailable the Skia CPU composition path
carries the frame; the same fallback principle as the atlas dock applies —
a successful CPU fallback is not GPU qualification. The D2 build
configuration swaps the legacy `Gpu.cs` comparison path out; OpenTK remains
only in the non-D2 configuration used for the comparison baseline.

### Shared ownership versus plugin-specific code

The shared production components are the scene (`scene.js`,
`saturn-ring-profile.js`), the renderer assembly (`Unphased.Orrery.dll` and
its closure), `UnphasedCore`, and the composed shared maps. The
plugin-specific presentation and host integration are `OrreryView`,
`OrreryVM`, `DockRuntime` and the WPF dock wiring. Fixes to shared
behaviour belong in the shared components.

## Dependencies

- **ClearScript.V8 7.5.1.1** (plus the win-x64 native package) — pinned in
  `OrreryNative.csproj`; hosts the shared JavaScript scene in the renderer.
- **SkiaSharp 3.119.1** — image decoding and frame composition in the
  renderer.
- **OpenTK 4.9.4** — non-D2 configuration only (legacy comparison baseline).
- **Newtonsoft.Json 13.0.3** — production code in this repository uses
  `System.Text.Json` exclusively. The bundled Newtonsoft.Json.dll exists
  through the host-assembly validation reference in `build/Nina.targets`
  (`Private="true"`) and ships as a companion in the renderer package under
  the accepted dependency arrangement; runtime-compatibility verification of
  its removal is pending N.I.N.A. maintainer acceptance, and the pinned
  attributed copy is retained until that verification concludes. No
  dependency redesign is part of the current architecture.
- **CosineKitty.AstronomyEngine 2.1.19** and **NINA.Plugin** — pinned in
  `UnphasedNina.csproj`.

Licence attribution for the renderer closure ships in the package
(`renderer/NOTICES.txt`, `THIRD-PARTY-NOTICES.txt`).

## Data and resources

- **Embedded resources.** Planetary product data, atlas body definitions,
  planner palettes, viewer display settings, the photorealistic glyph pair
  and the lunar map are compiled into the assembly at build time.
- **Shared maps.** The build composes the globe and map inputs
  (`MapInput` → `build/Build-SharedMaps.ps1`) into `shared-maps/models.bin`
  and `shared-maps/catalogue.json`, which ship beside the scene scripts in
  the package's `orrery/` folder.
- **Atlas cache resolution.** The plugin reads installed atlas cache files
  directly. It uses the manually deployed `%LOCALAPPDATA%/Unphased/lunar-atlas`
  directory when present, then the package's `atlas-cache/` directory beside
  the plugin DLL. With no cache set present, the vector globe remains
  available with a geometric terminator.
- **Asset regeneration.** The bundled glyph pair is regenerated by
  `tools/prepare-glyph-sheet.py` from the master sprite sheet, and the
  bundled lunar map is validated by `tools/prepare-lunar-atlas.py
  --validate` (run in the release workflow). See `CONTRIBUTING.md`.

## Packaging and release

`build/Build-Release.ps1` produces the release package. The version,
description and package metadata live in `build/Plugin.props`; the plugin
manifest is validated against the vendored N.I.N.A. schema in `build/vendor`
(kept unmodified; stable manifests omit `Channel`, beta manifests carry
`Channel: "Beta"`, per the upstream convention). The native renderer is built
by `build/Build-NativeOrrery.ps1` and composed by `build/Orrery-Package.ps1`
(the authoritative package file list). Packaging accepts a saved atlas cache
set through `-p:AtlasCacheSetPath` (or the `UNPHASED_ATLAS_CACHE_SET`
environment variable). Release procedure:
[RELEASING.md](RELEASING.md).

## Testing and verification

- `tests/UnphasedCore.Tests` gates night-calculation accuracy against
  reference golden values (`NightAccuracyTests`).
- `tests/UnphasedNina.Tests` covers plugin features, including the atlas,
  planner, orrery and packaging checks.
- `tools/ReferenceHost` is a standalone host that verifies shared actions
  (control direction and value) outside N.I.N.A.
- The verification checks are recorded in
  [PLUGIN-VERIFICATION.md](PLUGIN-VERIFICATION.md).

## Current architecture versus proposed work

This document describes the implemented production architecture only.
Structural consolidation proposals — the `OrreryComparison`/`OrreryNative`/
`OrreryD2` tooling layout, the legacy D1 comparison baseline and the
non-productive WebView2 surface residue — are future work requiring owner
approval. Nothing in this document should be read as endorsing a proposal,
and no proposal has changed the production behaviour described above.

## Documentation map

- [../README.md](../README.md) — product overview and build from source.
- [../CONTRIBUTING.md](../CONTRIBUTING.md) — build, test and contribution workflow.
- [../AGENTS.md](../AGENTS.md) — repository instructions and maintainer requirements.
- [../src/AGENTS.md](../src/AGENTS.md) — implementation contracts for `src/`.
- [RELEASING.md](RELEASING.md) — maintainer release procedure.
- [../CHANGELOG.md](../CHANGELOG.md) — release history.