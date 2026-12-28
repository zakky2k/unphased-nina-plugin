# Unphased Nights plugin — architecture

Self-contained, plugin-scoped architecture for the Unphased Nights N.I.N.A.
plugin. It describes component responsibilities, the rendering strategy and
the host contracts as they apply to the plugin, verified against the
production source, build inputs and runtime behaviour. Cross-product
statements for the wider Unphased product are out of scope and are not
restated here.

## Project layout and dependency direction

`UnphasedNina.slnx` contains `src/UnphasedNina` and `tests/UnphasedNina.Tests`.
Tests reference production code in one direction. [Core settings](../build/UnphasedCore.props)
select an editable project by default or the local package identified by
[the pin](../UnphasedCore.pin) in Release consumption mode. Both routes use
the Core checkout for scene inputs and map generation. The plugin owns
N.I.N.A. integration, packaging and dock checks. Paths starting with
`src/UnphasedCore` and the shared verification tools below belong to Core.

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
(`NINA.Plugin`) and the astronomy engine package declared in
`UnphasedNina.csproj`. The host version comes from `build/Nina.props`. `src/UnphasedNina/Features/planner/DockRuntime.cs` is compiled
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
evidence records the observed backend and reason per reported stage. Core embeds
the WGSL kernels and owns the Windows Vulkan renderer.

**Search features** in Display Options uses the active Moon catalogue or installed Mars vectors even when labels are hidden. The editable list offers up to ten highlights. Type a name and use the arrow keys and Enter, or click a result to centre the globe. Core supplies a diameter-based fit bounded by the active zoom cap. Landing sites use the maximum zoom. Switching bodies or replacing the cache clears the search.

### Terrain and photo acceleration

The plugin uses Core Vulkan sessions for planetary shadows, lunar shadows,
slope lighting and lunar photographs. The plugin maintains tile residency
and history. Core discovers visible tiles, samples them and blends the
uploaded imagery. The Viewer reports photo and terrain adapters separately
with independent CPU fallback. Stage the matching ABI 4 bridge, runtime
and notices together. Distribution requires the release verifier and a
pinned Core package.

In the N.I.N.A. dock, detailed Earth-view photos can use Vulkan for a
single global recipe source at 2× and above. The renderer checks grading,
brightness references and active overlays before projection. Compact
elevation uses the same float upload as the standalone Viewer. A selected
polar pair or a terrain blend excludes that shortcut. A fixed elevation
band retains its overview through zoom changes. Polar and archive
transitions still invalidate it. Overview frames can use the CPU even
when the detail stage runs on Vulkan.

For float lunar overviews without caps the plugin re-evaluates alpha
127 and 128 with the CPU sampler. Legacy overview rays preserve sub-cell
offsets through bilinear interpolation and height differencing. The existing
correction budget limits this work to 1% of the frame and 4,096 pixels.
Larger repairs return the frame to CPU without retiring the session.
Repairs of at least 128 pixels use up to eight CPU workers. Packed terrain has no such correction. Core can
losslessly compress oversized packed grids with complete 8 × 8 blocks.
The plugin reads one row of archive tiles at a time into a reusable buffer
when Core requests compressed heights. Every tile is still checked for the
expected size and complete payload. The Viewer reports uploaded terrain
bytes after compression, independently of process working memory.

Lunar dispatch failures retire the affected session and allow retry after
five seconds. A photo device in cooldown reports no ready adapter. The
Viewer keys cached photos by readiness and the last retry deadline, so a
restored device can render the same view even when its adapter name stays
the same. A photo rejected for insufficient tile memory can retry once the
reported budget covers the request. Deliberate CPU frames remain reusable.
The Viewer drops results from a retired relief session from its reuse cache.
Transient adapter unavailability or temporary photo setup errors allow
retry after 30 seconds. CPU fallback and device recovery preserve the saved
photo and relief preferences. A failed planetary session uses CPU shadows
until the renderer is recreated.

The explicit TerrainBindingTests require a disposable Kaguya cache
at `UNPHASED_KAGUYA_TEST_CACHE` with the four TC Ortho products meeting at
0° N, 3° E. Set `UNPHASED_EXPECT_TERRAIN` to the expected adapter substring.

## Native orrery architecture

### Shared scene and execution engine

The authoritative shared scene is the JavaScript in `src/UnphasedCore/Orrery/Scene/scene.js`.
It executes inside `Unphased.Orrery.dll` through a ClearScript V8 engine
(`V8ScriptEngine` with `AllowReflection = false`), which is runtime
compilation of the scene against C# host functions — no browser is involved
in the plugin path. `adapter.js` reproduces the webview message shape
in-process so the same scene code runs unchanged. The scene receives its
catalogue and model data (embedded or read from the `orrery/` folder) through
host calls and emits drawing commands that the surface renders.

### Renderer assembly and surfaces

Core builds `Unphased.Orrery.dll` from `src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj`.
Its explicit source list includes `ISurface`, `NativeSurface` and `WebGpu`.
The production build defines `NATIVE_ONLY`, `PLUGIN_DOCK` and `WEBGPU`.
The renderer hosts V8, composes frames with the CPU rasteriser from
SkiaSharp.NativeAssets.NanoServer and presents them to WPF. Core compiles
wgpu-native with Vulkan and WGSL only. The package and release checks run
`build/verify_graphics.py` against the ZIP to check both runtime copies,
the native Skia digest and DLL references. The Windows Vulkan loader,
system text rendering and the host WPF runtime remain external.

### Isolated assembly loading

The plugin never statically references the renderer. `DockRuntime`, compiled
into `UnphasedNina`, creates a dedicated `AssemblyLoadContext`
(`"Unphased.Orrery"`), loads `renderer/Unphased.Orrery.dll` by reflection
from that context, and resolves the renderer's dependencies from the
`renderer/` folder beside it. No process-wide assembly resolver is
registered. This keeps the renderer's dependency closure isolated from the
plugin and the host.

### WebGPU bridge and backend selection

Core’s `src/UnphasedCore/Orrery/Renderer/Native` carries the native acceleration layer: `bridge.c` compiles
to the `atlas_gpu.dll` bridge, `WebGpu.cs` (a partial `Gpu` class) invokes it
through P/Invoke (`openGpu`, `uploadGpu`, `meshGpu`, `beginGpu`, `drawGpu`,
`readGpu`), and the `globe.wgsl`/`ship.wgsl` shaders run through
`wgpu_native-release.dll`. `WebGpu.Register` exposes the bridge to the
shared scene's V8 engine. The native renderer requests Vulkan and honours the low-power
preference independently of shared-scene execution: the
scene always runs in V8, and the GPU layer is an optional acceleration
around it. When acceleration is unavailable the Skia CPU composition path
carries the frame; the same fallback principle as the atlas dock applies —
a successful CPU fallback is not GPU qualification.

### Shared ownership versus plugin-specific code

Authoritative shared source is the scene (`scene.js` and
`saturn-ring-profile.js`), the renderer and bridge implementations (the
Core renderer sources compiled into `Unphased.Orrery.dll` and
`atlas_gpu.dll`), `UnphasedCore`, the shared resource inputs and their
generation tooling. Compiled assemblies, native binaries and composed
resource files (`models.bin`, `catalogue.json`, `atlas_gpu.dll`,
`wgpu_native-release.dll`) are derived artifacts: they are regenerated
from that authoritative source by the documented build tooling and are
never independently owned implementations. The plugin-specific
presentation and host integration are `OrreryView`, `OrreryVM`,
`DockRuntime` and the WPF dock wiring. Fixes to shared behaviour belong
in the shared source, and derived artifacts are rebuilt rather than
patched.

## Dependencies

- **ClearScript.V8 7.5.1.1** (plus the win-x64 native package) — pinned in
  `OrreryNative.csproj`; hosts the shared JavaScript scene in the renderer.
- **SkiaSharp 3.119.1** — image decoding and frame composition in the
  renderer.
- **Newtonsoft.Json 13.0.3** — production code in this repository uses
  `System.Text.Json` exclusively, and neither the plugin nor the renderer
  assembly references Newtonsoft.Json at the assembly level. The dependency
  enters the package transitively: `Microsoft.ClearScript.V8` 7.5.1.1
  declares it for every target framework, it resolves through the
  `OrreryNative.csproj` closure, and Core’s `build/Orrery-Package.ps1` lists it
  in the renderer package. At runtime it is required only by ClearScript's
  JSON marshalling layer: `V8ScriptEngine` construction binds to
  `Newtonsoft.Json` unconditionally, and the renderer constructs the
  engine exactly once, in `NativeSurface` — the single production
  surface. An isolated package A/B check (renderer startup with and
  without the bundled copy) demonstrated that removing it fails renderer startup with
  `FileNotFoundException` on that binding. Because the isolated
  `DockRuntime` load context resolves the renderer closure only from the
  `renderer/` folder, the pinned, attributed, shipped copy is the
  supported arrangement; relying on a host-provided copy would couple
  renderer startup to host assembly packaging and weaken that isolation.
  The pinned ClearScript.V8 7.5.1.1 requires this dependency. Retention is
  therefore provisional, not a permanent architectural decision: a focused
  removal investigation found no practical removal opportunity within the
  approved constraints, and the arrangement is recorded for N.I.N.A.
  maintainer review. The host-assembly validation reference in
  `build/Nina.targets` (`Private="true"`) is a separate validation-only
  mechanism; its plugin-level copy does not ship.
- **CosineKitty.AstronomyEngine 2.1.19** and **NINA.Plugin** — pinned in
  `UnphasedNina.csproj`.

Licence attribution for the renderer closure ships in the package
(`renderer/NOTICES.txt`, `THIRD-PARTY-NOTICES.txt`).

## Data and resources

- **Embedded resources.** Core embeds planetary data, atlas body definitions,
  planner palettes and viewer display settings. The plugin embeds the
  photorealistic glyph pair and lunar map.
- **Shared maps.** The build composes the globe and map inputs
  (`MapInput` → Core’s `build/Build-SharedMaps.ps1`) into `shared-maps/models.bin`
  and `shared-maps/catalogue.json`, which ship beside the scene scripts in
  the package's `orrery/` folder.
- **Atlas cache resolution.** The plugin reads installed atlas cache files
  directly. It uses the manually deployed `%LOCALAPPDATA%/Unphased/lunar-atlas`
  directory when present, then the package's `atlas-cache/` directory beside
  the plugin DLL. With no cache set present, the vector globe remains
  available with a geometric terminator.
- **Cache imports.** The offline reader checks the payload inventory and
  SHA-256 values before activation. It compares product declarations with
  embedded catalogue records in `Features/atlas/CacheSources.json`, the lunar
  catalogue and Core grid definitions. Source records describe the original
  data. A processed tile has its own checksum. Metadata inside a ZIP cannot
  independently authenticate the publisher. Older sets may omit the lunar
  description checksum or Mars source record. Preserve their existing
  file, structure and geometry checks. Keep supplied credits alongside
  catalogue attribution.
- **Asset regeneration.** Core owns `tools/prepare-glyph-sheet.py` and
  the master sprite sheet. Validate regenerated assets in both builds.

## Packaging and release

`build/Build-Release.ps1` produces the release package. The version,
description and package metadata live in `build/Plugin.props`; the plugin
manifest is validated against the vendored N.I.N.A. schema in `build/vendor`
(kept unmodified; stable manifests omit `Channel`, beta manifests carry
`Channel: "Beta"`, per the upstream convention). The native renderer is built
by Core’s `build/Build-NativeOrrery.ps1` and composed by `build/Orrery-Package.ps1`
(the authoritative package file list). Automated releases ship the base
plugin without optional Atlas image sets. For local packaging, a saved set
can be supplied through `-p:AtlasCacheSetPath` or `UNPHASED_ATLAS_CACHE_SET`.
Release procedure:
[RELEASING.md](RELEASING.md).

## Testing and verification

- Core’s `tests/UnphasedCore.Tests` gates night-calculation accuracy against
  reference golden values (`NightAccuracyTests`).
- `tests/UnphasedNina.Tests` covers plugin features, including the atlas,
  planner, orrery and packaging checks.
- Core’s `tools/ReferenceHost` is a standalone host that verifies shared actions
  (control direction and value) outside N.I.N.A.
- The verification checks are recorded in
  [PLUGIN-VERIFICATION.md](PLUGIN-VERIFICATION.md).

## Current architecture versus proposed work

This document describes the implemented production architecture only.
Changes to the shared contract require coordinated consumer verification.

## Documentation map

- [../README.md](../README.md) — product overview and build from source.
- [../CONTRIBUTING.md](../CONTRIBUTING.md) — build, test and contribution workflow.
- [../AGENTS.md](../AGENTS.md) — repository instructions and maintainer requirements.
- [../src/AGENTS.md](../src/AGENTS.md) — implementation contracts for `src/`.
- [RELEASING.md](RELEASING.md) — maintainer release procedure.
- [../CHANGELOG.md](../CHANGELOG.md) — release history.

## Shared Atlas sources

The pinned Core checkout supplies the Windows renderer, catalogue and
cache converters through `build/AtlasShared.props`. These sources compile
into the plugin so existing internal types, namespaces and capability
metadata stay available. The plugin owns the N.I.N.A. logger, astrometry
adapters, interaction and dock controls. Edit shared rendering in Core
and validate the plugin against that exact revision. No standalone
executable is loaded by the plugin.
