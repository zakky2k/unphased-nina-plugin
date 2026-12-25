# Unphased Nights plugin — architecture

Self-contained, plugin-scoped architecture for the Unphased Nights N.I.N.A.
plugin. It describes component responsibilities, the rendering strategy and
the host contracts as they apply to the plugin. Cross-product decisions for
the standalone Unphased Atlas are out of scope and are not restated here.

## Project layout and dependency direction

The solution (`UnphasedNina.slnx`) builds four projects:

- `src/UnphasedCore` — platform-independent calculations and contracts. It
  references no other project.
- `src/UnphasedNina` — the N.I.N.A. plugin (assembly `UnphasedNina`). It
  references UnphasedCore and imports the shared build props and targets from
  `build/` (`Nina.props`, `Plugin.props`, `Nina.targets`, `Plugin.targets`).
- `tests/UnphasedCore.Tests`, `tests/UnphasedNina.Tests` — the test suites,
  which consume the production projects.

Production code never references tests. The `tools/` projects
(`ReferenceHost`, `OrreryNative`, `OrreryPack`) are not part of the solution
build: `ReferenceHost` is a standalone verification host, and the native
orrery runtime source (`tools/OrreryNative`) is compiled into the plugin
assembly rather than referenced as a project.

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
(`Features/atlas`), the night planner (`Features/planner`), and the Options
pages (`Features/settings`). `NightFrame` in `Features/planner` is a
compatibility wrapper for plugin callers; the calculation logic stays in
UnphasedCore. The plugin depends on the N.I.N.A. host assembly
(`NINA.Plugin`) and the astronomy engine package, both pinned in
`UnphasedNina.csproj`.

## Rendering

The atlas dock renders lunar and planetary surfaces and keeps native bitmaps;
it accepts a render result only while its request owns the viewport. The
viewer stage policy selects CPU or permits a GPU attempt from the requested
mode, workload eligibility and available resources; render adapters own
capability checks, kernels and resource lifetimes. Unsupported hardware,
unavailable helpers and allocation failures fall back to the CPU path. A
successful CPU fallback is never evidence of GPU qualification. Frame
evidence records the observed backend and reason per reported stage. The GPU
kernels ship embedded (`LunarGpuShadow.hlsl`, `LunarGpuPhoto.hlsl`).

## Data and resources

- **Embedded resources.** Planetary product data, atlas body definitions,
  planner palettes, viewer display settings, the photorealistic glyph pair,
  the lunar map and the orrery assets (`models.bin`, `catalogue.json`, scene
  scripts, textures) are compiled or copied into the assembly at build time.
- **Atlas cache resolution.** The plugin reads installed atlas cache files
  directly. It uses the manually deployed `%LOCALAPPDATA%/Unphased/lunar-atlas`
  directory when present, then the package's `atlas-cache/` directory beside
  the plugin DLL. With no cache set present, the vector globe remains
  available with a geometric terminator.
- **Shared maps.** The build composes the globe and map inputs
  (`MapInput` → `BuildSharedMaps`) into `models.bin`, `catalogue.json` and
  the atlas image tiles shipped with the package.

## Packaging and release

`build/Build-Release.ps1` produces the release package. The version,
description and package metadata live in `build/Plugin.props`; the plugin
manifest is validated against the N.I.N.A. schema in `build/vendor`.
Packaging accepts a saved atlas cache set through `-p:AtlasCacheSetPath`
(or the `UNPHASED_ATLAS_CACHE_SET` environment variable). Release procedure:
[docs/RELEASING.md](docs/RELEASING.md).

## Testing and verification

- `tests/UnphasedCore.Tests` gates night-calculation accuracy against
  reference golden values (`NightAccuracyTests`).
- `tests/UnphasedNina.Tests` covers plugin features, including the atlas,
  planner, orrery and packaging checks.
- `tools/ReferenceHost` is a standalone host that verifies shared actions
  (control direction and value) outside N.I.N.A.
- The verification checks are recorded in
  [docs/PLUGIN-VERIFICATION.md](docs/PLUGIN-VERIFICATION.md).

## Documentation map

- [README.md](README.md) — product overview and build from source.
- [CONTRIBUTING.md](CONTRIBUTING.md) — build, test and contribution workflow.
- [AGENTS.md](AGENTS.md) — repository instructions and maintainer requirements.
- [src/AGENTS.md](src/AGENTS.md) — implementation contracts for `src/`.
- [docs/RELEASING.md](docs/RELEASING.md) — maintainer release procedure.
- [CHANGELOG.md](CHANGELOG.md) — release history.