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

**Search features** in Display Options uses the active Moon catalogue or the embedded Mars vectors with imported layers taking precedence by ID even when labels are hidden. The editable list offers up to ten highlights. Type a name and use the arrow keys and Enter, or click a result to centre the globe. Core supplies a diameter-based fit bounded by the active zoom cap. Landing sites use the maximum zoom. Switching bodies or replacing the cache clears the search.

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
transitions still invalidate it. Photo imagery and the shadow mask
are separate stages. A CPU photograph can carry GPU shadows at fit.

Fixed lunar dock masks use GPU output directly. CPU fallback and the lunar
shader calculate the angle from the horizontal radius and vertical component.
Near a pole they measure the row from the closer pole to preserve small
offsets. The separate shared renderer path for float grids can still
recheck ambiguous alpha values on the CPU. Core can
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

Mars defaults to the standard distance march. Developers can opt in per
view with `LunarAtlasView.MarsShadowPrecision` or per frame with
`MarsRenderer.Options.Precision`. The selection is never saved. On settled
frames with cast shadows, `Cell` and `Fine` request full-resolution Core
traversal with two and eight samples per cell interval respectively. They
use the existing bounded MOLA and HRSC relief grids. Globe callers supply
the original `Camera` alongside the projection to retain double-precision
coordinates. Earth views use the ephemeris observer vector. Moving frames
retain the standard preview.

Vulkan and CPU return occlusion bytes for the same lighting pass. When a
second terrain layer becomes active, the renderer reopens the Vulkan
session with enough capacity to upload both grids. An upload or dispatch
failure discards partial GPU masks and retries the entire shadow stage
on the CPU at the selected precision. Cancellation is checked during CPU traversal and around each
synchronous Vulkan dispatch. Observed frames report the adapter and which
grids ran on it, with the cell-mode masks available before lighting.
The explicit `MarsPrecisionTests.VulkanRidgeMatchesCpuOnTheRenderedFrame`
test requires Windows Vulkan and uses a synthetic cache.

The explicit TerrainBindingTests require a disposable Kaguya cache
at `UNPHASED_KAGUYA_TEST_CACHE` with the four TC Ortho products meeting at
0° N, 3° E. Set `UNPHASED_EXPECT_TERRAIN` to the expected adapter substring.

## Native orrery architecture

### Shared scene and execution engine

The plugin runs the Orrery scene as compiled C# in `Unphased.Orrery.dll`.
`OrreryView` supplies the asset folder and Atlas destinations and handles
messages for the dock. The renderer reads the catalogue, models, textures
and complete offline playback table from `orrery/`. The Saturn ring
profile is embedded in the renderer as binary RGBA data. The renderer
requires no browser, JavaScript engine, external server or reconstruction
of orbital data.

### Renderer assembly and surfaces

Core builds `Unphased.Orrery.dll` from `src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj`.
The plugin calls `Entry.Open` for the WPF view, the command delegate and
the disposable lifetime. SkiaSharp handles images and CPU composition.
The package includes the NanoServer native build of SkiaSharp.
Core compiles wgpu-native with Vulkan and WGSL support. The installer and
release checks run `build/verify_graphics.py` against the ZIP to check the
renderer dependency manifest, both runtime copies, the native Skia digest
and DLL references. The Windows Vulkan loader, system text rendering and
the host WPF runtime remain external.

### Isolated assembly loading

The plugin never statically references the renderer. `DockRuntime`, compiled
into `UnphasedNina`, creates a dedicated `AssemblyLoadContext`
(`"Unphased.Orrery"`), loads `renderer/Unphased.Orrery.dll` by reflection
from that context, and resolves the renderer's dependencies from the
`renderer/` folder beside it. No process-wide assembly resolver is
registered. This keeps the renderer's dependency closure isolated from the
plugin and the host.

### WebGPU bridge and backend selection

Core builds `renderer/atlas_gpu.dll` from
`src/UnphasedCore/Orrery/Renderer/Native/bridge.c`. The C# renderer calls
the native bridge through P/Invoke. The globe and spacecraft shaders
(`globe.wgsl` and `ship.wgsl`) use Vulkan through the private
`renderer/Unphased.Wgpu.2553D71226C96F97.dll`. The Atlas terrain bridge keeps a
separate copy at the plugin root. The private import name includes the first
16 hexadecimal digits of the verified runtime SHA-256. Windows may reuse the
first matching module in the process. Both bridges require the same bytes,
and neither imports the generic DLL used by older builds.
Before opening a device, each renderer requires its own bridge file and verifies
the adjacent private runtime against the full SHA-256 digest. Missing or damaged
runtime files trigger CPU fallback even after the sibling has initialised. Each renderer can initialise its own
resources and recover independently. The Orrery retains a CPU rendering
path when acceleration is unavailable. Successful CPU output alone
cannot establish that Vulkan ran.

### Shared ownership versus plugin-specific code

Core owns the C# scene, the native bridge and shaders, the resource
inputs, and the tooling that generates the shared map pack. The plugin
owns `OrreryView`, `OrreryVM`, `DockRuntime` and WPF dock integration.
Rebuild the assemblies, native binaries and composed resources from
their authoritative sources.

## Dependencies

Core owns the pinned terrain inputs and verifies them. The plugin selects
the [build mode](../README.md#build-from-source) before native compilation.
Only local development can request automatic reuse. Staging builds with
isolation propagated to nested projects, including WPF temporary projects.


- **SkiaSharp 3.119.1** handles image decoding and frame composition.
- **System.Text.Json** handles JSON. The plugin distributes no private
  Newtonsoft.Json assembly. The host validation reference in
  `build/Nina.targets` and test dependencies are outside the installer.
- **CosineKitty.AstronomyEngine 2.1.19** and **NINA.Plugin** — pinned in
  `UnphasedNina.csproj`.

Licence attribution for the renderer closure ships in the package
(`renderer/NOTICES.txt`, `THIRD-PARTY-NOTICES.txt`).

The plugin and Core own their Git identities independently. An exported
source tree has no verified revision. The SDK must not infer one from an
enclosing repository. Release checks bind staged plugin, Core and Orrery
assemblies to their respective commits and verify portable symbols.
The [development snapshot record](RELEASING.md#trace-a-development-snapshot)
stays outside the installer.

## Data and resources

- **Embedded resources.** Core embeds planetary data, atlas body definitions,
  planner palettes and viewer display settings. The plugin embeds the
  photorealistic glyph pair and lunar map.
- **Shared maps.** The build composes the globe and map inputs
  (`MapInput` → Core’s `build/Build-SharedMaps.ps1`) into `shared-maps/models.bin`
  and `shared-maps/catalogue.json`, which ship beside the full `states.bin` in
  the package's `orrery/` folder.
- **Atlas framing and relief.** Mode changes reproject the centre through the active
  lunar camera. A settled globe requests a visible shadow crop after the overview
  through ViewerShadowStages. With hardware relief enabled, lunar Photo and
  Globe photo try GPU shadows from fit through deep zoom. Rotation can reuse a
  matching mask or compute a small preview. Worker jobs wait for preparation
  outside the device lock and check cancellation before publishing. Fixed
  16 and 64 ppd terrain use the same source at fit and detail, including the
  full tiled grid for 64 ppd. GPU masks require no CPU edge repair in the dock.
  Unsupported requests, insufficient memory and failed devices retain CPU
  rendering. The 4,096 pixel per-axis device limit still applies. The standalone
  viewer and slope passes retain their sampling guard. Raw and predictive tiles share the CPU
  reader's height conversion. Blended terrain, archive terrain and polar
  substitutions stay outside this single-grid route. Saturn ring annotations use
  the published camera and crop in a separate WPF drawing layer.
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
(the authoritative package file list). Release packaging defaults to Medium. The pinned public ZIP and nine
lunar member hashes in `build/Lunar-Medium.json` define the permitted additions
to the base inventory. The Base profile excludes these files. Only local
custom packaging can use an arbitrary prepared cache. Release checks verify
the final inventory and both public source revisions in the installer and notes.
They check the shipped DLLs against matching
portable symbols, including the Core PDB from the pinned symbol package.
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
