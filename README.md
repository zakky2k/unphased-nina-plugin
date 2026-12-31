# Unphased Nights

**Find the right time for your target, even when your target is the Moon.**

**Visualise darkness, twilight and moonlight with altitude overlays for the Moon, planets and deep-sky targets across consecutive nights in a single interactive astronomical chart.**

**[Windows plugin releases](https://github.com/zakky2k/unphased-nina-plugin/releases)** · **[Historical Windows plugin downloads](https://github.com/zakky2k/unphased-nights-plugin-release/releases)**

Requires N.I.N.A. 3.2.0.9001 or later on Windows x64.
Qualification targets include Stable 3.2 (3.2.0.9001), Beta 3.2 HF1 RC2 (3.2.1.3002), Nightly 76 (3.3.0.1076).
See the notes for your
[release](https://github.com/zakky2k/unphased-nina-plugin/releases) for the host versions tested with that build.

1. Close N.I.N.A. If upgrading manually, move the previous plugin folder outside the plugins directory. Extract the ZIP into an empty folder at
   `%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights\`.
2. Check that `UnphasedNina.dll` sits directly inside that folder, then reopen N.I.N.A.
3. In **Imaging**, use the Unphased Nights button in the Info bar - the badge with the moon,
   horizon and star - to open the planner.

[All releases](https://github.com/zakky2k/unphased-nina-plugin/releases) · [Changelog](CHANGELOG.md) · [Build and test](#build-from-source)

## Three perspectives in one view of the night.

### Lunar and planetary phases

<img src="assets/pillars/lunar-phases.svg" width="64" height="64" alt="A crescent Moon with its trajectory across the horizon">

Explore the dynamic phases of the Moon, Mercury and Venus alongside their altitude curves. Check when the Moon, planets and deep-sky targets clear your horizon and find moonless imaging windows. In the Orrery, follow the moons of Jupiter and Saturn as their shadows cross each planet. Choose View from Earth to zoom in and see how a disc or crescent tilts relative to your horizon. Import optional image packs for more surface detail from space agency maps.

*Understand the Moon and inner planets.*

### Astronomical darkness

<img src="assets/pillars/astronomical-darkness.svg" width="64" height="64" alt="A setting Sun above the twilight bands, falling below the horizon">

Visualise the transition from daylight through civil, nautical and astronomical twilight into
astronomical darkness.
Easily identify when darkness begins, when it ends and how much dark imaging time is available throughout each night.
Assess potential moonlight interference and find moon-free imaging windows for your N.I.N.A. custom horizon.

*Understand the darkness.*

### Multi-night visualisation

<img src="assets/pillars/multi-night-visualisation.svg" width="64" height="64" alt="A calendar carrying three astronomical altitude curves">

Look beyond tonight and explore how astronomical darkness and the Moon evolve across consecutive
nights. Compare upcoming nights and identify favourable windows for future astrophotography
sessions.
Fast scrubbing through the nights ahead to visualise the evolution of the phases, altitude curves and longer term trends.

*Plan the nights ahead.*

---

The planner calculates conditions locally for the selected observatory using Astronomy Engine
and N.I.N.A.'s astrometry libraries. It visualises astronomical conditions independently of
weather forecasts, atmospheric transparency and local light pollution.

## Dock size

Unphased is designed for a larger viewport. Allow at least **640 × 400** logical pixels
(DIP) for the **Unphased dock itself** for basic chart and Atlas use with most groups closed. Use **1,100 × 700**
or more if you want to keep several control groups open. Windows display scaling and the
other N.I.N.A. panes affect how much room the dock gets.

Control groups start collapsed on first launch. Open any group to use it. Unphased restores
your saved choices on subsequent launches.
The header wraps onto additional rows as needed.

Drag a group by its title to reorder it or move it between docks. The top has **Left**, **Center** and
**Right** positions. The left and right rails each have **Top**, **Center** and **Bottom** positions.
Groups in each position stay aligned together. The side rails start beneath the view selector so an
expanded top group can grow without pushing the side controls down.
The layout previews while you hold the mouse button. Release inside a highlighted dock to save, or press **Esc**
to restore the starting layout. The chevron opens or closes the group.

## Planner controls

- **Overlays** start with the Moon enabled. Use **All** or **Reset** in each group. **Targets → All** preserves enabled targets and fills open slots in list order, up to 10. You can keep additional targets saved.
- **Glyph style** offers photorealistic artwork for the Sun, Moon, planets and deep-sky object types. The Moon's shading follows the observing site and time, with simulated warming near the horizon in Photorealistic mode.
- **Lunar occultations** is experimental and starts off each session. Enable it to mark predicted events for displayed planets and single stars. **Deep-sky proximity** estimates close passes for displayed targets with a catalogue size. **Find next** searches enabled alerts up to 90 days ahead and jumps to the event. Hover over a marker for timing details.
- **Print** offers the chart on a white background or in the colours you see on screen. Either page carries the chart window, the site, sunset and sunrise, darkness and moonless figures, the Moon's illumination at midnight, the time marker when one is set, and a legend below the chart. A **label override** in the print options draws the chart lettering slightly larger for paper.

## Prebuilt Atlas image caches

Open the Atlas body menu to explore offline. The default installer includes Medium lunar
imagery and elevation for offline terrain lighting. Import a compatible image set
for more lunar detail or for Mars photography. Other bodies open with an Orrery illustration or mosaic.
Venus shows clouds and Titan shows simulated haze.

For more detail or extra layers, open **Higher-resolution Prebuilt Atlas Image Caches** in
the plugin options. Choose a compatible ZIP, then select **Import…** in the Atlas body menu
and open the ZIP directly. Atlas uses the installed imagery on subsequent visits.
If you remove a cache for a body other than the Moon or Mars, reopen that body to return
to its bundled map.

## Lunar Atlas

Choose **Lunar Atlas** in the view selector in the Unphased dock. The view opens at the
chart's scrubbed instant, or at the current time when the chart has no marker. Use the same calendar to
pick a UTC date, then edit the UTC time (to the minute) or step it by an hour with the time scrub arrows. **Now** sets
both to the current instant. Use the zoom buttons or scroll over the disk to zoom, and drag to pan.
**Fit** centres the lunar disc at 100% and keeps the selected viewpoint. **Reset All**
also returns to the Earth-facing horizon orientation and resets display controls.
Switching between Photo and Globe keeps the centre feature where visible. The far side
projects to the limb when returning to Earth's view. Each mode retains its zoom limit. The **Options** group after **Lunar Console** holds the
display mode, orientation, map menus, sliders and toggles. The night palette gives the Moon
a red tint. The surface, lighting and relief work offline.

**Globe view** and **Globe photo** rotate the Moon and follow the same selected UTC
date and time as Photo. The terminator and existing terrain shadows follow the Moon
during rotation. Atlas recalculates terrain shadows for the new view when it settles.
After rotation, a detailed shadow pass refines the visible area. Use **Shadow intensity** in either globe mode.

Mars names, landing sites and rover paths are available offline without an imagery download.
Imported layers take precedence over their bundled counterparts. The rover paths are snapshots.
For Saturn, open **Rings → Ring labels** to annotate the model. Zoom for narrower gaps.
Labels are off by default and hidden in source map view.

To add optional maps such as WAC_EMP imagery, use standalone Unphased Atlas to download sources,
prepare a set in **Cache Builder**, save it to **Inventory**, and deploy it with NINA closed. The
plugin's **Image Cache** menu shows the installed layers.

**Print**, beside **Copy** in the console, puts the view as displayed on paper with the console
readouts and a legend, trimming the empty space beside the disk instead of printing it as margin.
Before the printer dialog opens, **print options** offer a lightening - 25 % or 50 %, and both atlas
modes start at 25 % - because paper reflects light while a screen emits it, and the moon was coming
off the printer darker than it looked. The percentage is the percentage you get: every tone on the
ground rises by that much, the shading of the terminator included, so the difference between the dark
side and the lit side stays as deep as the shadow slider set it. The grid, crater outlines, markers
and labels are drawn on top untouched, so brightening never softens a line or a letter. A
**label override** draws the
feature labels larger, with a solid background and a thin border like the night chart's, sized by
how hard the view is being squeezed onto the page. Neither choice changes what is on screen.

Atlas defaults to **Horizon Up**, **20%** overlay detail, **70%** shadow intensity,
and **Invert night** on. In Lunar Atlas, open **Display Palette → Atlas Colours** to
choose the four map colours or restore them with **Reset**.
**Reset All** in Atlas **Options** also restores display behaviour, sliders and toggles
while keeping your selected photo and elevation maps. The N.I.N.A. Options page groups
the default controls for Night Planner and Lunar Atlas separately.

**Overlay details** works in two halves. Up to **70 %** each stop admits more craters and names the
ones that fit, so outlines and labels grow together and no crater is drawn that you cannot identify.
From **80 %** the outlines run ahead of the names, adding smaller unlabelled rims at 80, 90 and
100 %, and the optional **Robbins crater overlay** joins only at those last three stops. Labels are
always the last layer drawn, so a crater rim never crosses a name.

The vector Atlas uses warmer, lighter highlands and darker maria. These are plugin colour
choices informed by lunar imaging and the natural contrast between the two terrains.
[NASA’s Lunar Surface in Color](https://science.nasa.gov/resource/lunar-surface-in-color/)

**Atlas** draws the embedded vector globe with mare outlines and named features. **Photo** renders
imagery from an imported set or one deployed with Cache Builder.
A manually deployed set takes precedence. Without cached imagery, the vector globe is available and
Photo mode is disabled. Both views show the Moon's
apparent topocentric RA/Dec and offer **Overlay Details** and a lunar grid. Hover for lunar coordinates
or click a feature for its location and size.

To install a prepared cache ZIP in NINA, use **Image Cache → Import…** and select the archive.
Unphased verifies the set and keeps a backup of the previous active cache.

The bundled map includes 8,965 named natural features and 66 curated landing, crash and impact sites.
Set **Overlay Details** to **Off** to hide both overlays. Above zero, **Landings** controls the sites.
Add the optional **Robbins crater overlay** to a Cache Builder recipe to see its unnamed crater outlines
and catalogue IDs at high detail and close zoom in NINA. **Image Cache** lists the base, detail and
elevation maps in the active set. Cached elevation supplies terrain lighting in Atlas and Photo views.

The four NASA colour maps are all renderings of the same LROC mosaic, 399 m per pixel at the equator, so
they differ in processing rather than resolution: the 2019 maps are measurably crisper wherever the mosaic
has data, and the 2025 map carries deeper colour and a wider tonal range. That mosaic stops at ±70°
latitude, so near either pole every colour map shows a low-resolution albedo fill rather than surface
detail. See the lunar atlas validation
for the measurements.

**Polar terrain** can be included in a Cache Builder recipe: NASA's LOLA polar grids, 75 to 90° at
both poles, at 120 m or 60 m per pixel. Any equirectangular elevation map is stretched at high latitude -
at 85° its samples sit tens of kilometres apart along a parallel however fine the map is - so the caps are
the only way crater rims near a pole become visible at all. Over a crop from 72 to 90° north the mean
slope the shading reads goes from 0.057 to 0.116 with the caps. Cache Builder includes both caps when
a polar tier is selected, about 189 MiB at 120 m or 688 MiB at 60 m. The caps affect terrain lighting.

The full-size photos and 64 ppd terrain are converted into local tiles for close zoom.
The original TIFF is discarded after conversion. Installed maps work offline.
Photo and Globe Photo can use Vulkan for detailed shadows with a single fixed
16 or 64 ppd lunar elevation map. The larger map can take several seconds to
prepare. The CPU handles requests while the GPU is starting, when the available
memory is insufficient or when the selected layers cannot be accelerated.
Shadow refinement uses a bounded pixel budget by default. Enable **Full-resolution shadows**
to refine every viewport pixel after panning or zooming. This can increase CPU time and memory use.

### Lunar Atlas sources

- **Names and positions** come from the *Gazetteer of Planetary Nomenclature*, maintained by the
  USGS Astrogeology Science Center for the International Astronomical Union Working Group for
  Planetary System Nomenclature, with NASA support. Moon GIS export accessed November 29, 2026.
  [Gazetteer](https://planetarynames.wr.usgs.gov/Page/MOON/target) · [Moon GIS download](https://planetarynames.wr.usgs.gov/GIS_Downloads)
- **Additional crater outlines** use Stuart J. Robbins (Southwest Research Institute), *Moon
  Crater Database v1* (2018), published by the USGS Astrogeology Science Center for NASA's
  Planetary Data System Annex. The overlay uses the circle fits from the catalog.
  [USGS dataset](https://astrogeology.usgs.gov/search/map/moon_crater_database_v1_robbins) · [Robbins (2019)](https://doi.org/10.1029/2018JE005592)
- **Photo and elevation** come from NASA's Scientific Visualization Studio *CGI Moon Kit*
  (Ernie Wright and Noah Petro), using LRO LROC WAC imagery and LRO LOLA elevation.
  [NASA CGI Moon Kit and original files](https://svs.gsfc.nasa.gov/4720/)
- **Polar terrain** uses the *Lunar Orbiter Laser Altimeter Data Record*, NASA's LRO LOLA investigation
  (PI David E. Smith), published as polar-stereographic grids by the PDS Geosciences Node at Washington
  University in St. Louis.
  [LOLA polar elevation archive](https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/)
- **Mare outlines** use NASA/LROC's `LROC_GLOBAL_MARE_180` dataset, credited to the Lunar
  Reconnaissance Orbiter Camera team and Nelson et al. (2014).
  [LROC data](https://data.lroc.im-ldi.com/lroc/view_rdr/SHAPEFILE_LROC_GLOBAL_MARE) · [Nelson et al.](https://www.hou.usra.edu/meetings/lpsc2014/pdf/2861.pdf)

See [third-party notices](THIRD-PARTY-NOTICES.txt) for file links, download checksums, and software credits.

## Options

**Observatory location** uses the active N.I.N.A. profile by default. To plan for another
site, enter its coordinates in decimal degrees and select **Apply location**.
Select **Use N.I.N.A. profile location** to return to the profile location.
**Observatory time zone** sets the Night Planner calendar, chart times and alerts for the active
profile. It defaults to Windows local time. The Lunar Atlas date and time controls use UTC.

**Display palette** offers **N.I.N.A. theme**, **Night vision** and **High contrast**.
N.I.N.A. theme follows the host application, Night vision uses red tones, and High
contrast makes chart elements easier to distinguish.

**Custom chart colours** lets you set the colours for solar altitude, lunar altitude and
the horizon. Select **Restore default colours** to use the palette colours again.

**Custom horizon** uses the active N.I.N.A. profile. Choose one reference object at a time.
The chart shows the horizon along its path, and scrubbing shows the object's azimuth and clearance.

**Deep-sky proximity** uses a circle centred on the catalogue position with the object's
longest dimension as its diameter. Set the clearance from the Moon's limb to the estimated
edge from **1′ to 5°**. Elongated targets can trigger early.

## Build from source

Use Windows, a stable .NET SDK from 10.0.404 through 10.0.499 for development (isolated 10.0.404 for release) as specified in [`global.json`](global.json) and the .NET 8
Windows Desktop Runtime. Install PowerShell 7 for map generation and the
Vulkan terrain bridge. Use Python 3 with pip to obtain the pinned Zig and
wgpu wheels. Core builds the Vulkan-only runtime from pinned sources using
a local Rust toolchain, libclang and GNU assembler. Use Windows tar.exe with
zstd support. For an offline build, point `ATLAS_ORRERY_WHEELS` at the two
wheels, Vulkan-Headers-1.3.296.zip and wgpu_native-release.dll matching the
pinned Core build. Core checks all four digests before use.

In Windows x64 development checkouts, ordinary Debug and Release builds in
Visual Studio or the CLI automatically reuse compatible terrain tools from
Core's read-only store. No launcher is required. To select a different
store, set `UNPHASED_TOOLCHAIN_ROOT` to an absolute path in the shell that
starts the build or IDE. Core otherwise looks in `$HOME/.unphased/toolchains`.
A missing default store allows ordinary downloads. An incomplete or explicitly selected
missing store fails the build. Older Core revisions use isolated restoration.

For independent reproduction from Git, pass `-p:TerrainToolchainMode=Isolated`
to `dotnet build`. Source archives, CI, explicit offline archives, nightly
validation, `UnphasedCoreMode=Release`, staging and packaging always use
isolated terrain inputs. Check the build log for the selected mode and reason.

If a store check fails, use a fresh paired checkout and run
`dotnet build UnphasedNina.slnx -c Release -p:TerrainToolchainMode=Isolated`.
Leave `ATLAS_ORRERY_WHEELS` unset for a fresh archive restore. To regenerate
the four offline inputs, run `./build/Native-Inputs.ps1 -Mode Collect -Directory <new-directory>`
after that build. The matching Core README describes the separate extracted
Zig directory. Verify replacements outside the existing store.

Return to the previous verified store by restoring the shell setting and
omitting the isolation flag. Look for `Terrain: Auto` and the selected store.
A warm build may skip the compiler. Switching modes preserves earlier files
under `src/UnphasedNina/obj/terrain/<configuration>.inputs`. Keep this
directory separate from the shared store and installer contents.

Pillow is needed only to regenerate glyphs. For packaging, follow the
[release checkout instructions](docs/RELEASING.md#build-and-verify) before
cloning. For development clone [Core](https://github.com/zakky2k/unphased-core)
into `../unphased-core`. In a fresh pair, select the matching revision from
the plugin directory with PowerShell.

```powershell
$pin = [xml](Get-Content -Raw UnphasedCore.pin)
git -C ../unphased-core switch --detach $pin.Project.PropertyGroup.UnphasedCoreCommit
```

Keep the unphased-core and unphased-nina-plugin folders
side by side at the revisions linked in the release notes. Run both commands from unphased-nina-plugin.
These commands build Core from source. For the pinned package route use Git checkouts,
check out the exact Core revision in UnphasedCore.pin and add
`-p:UnphasedCoreMode=Release -c Release` to both commands. The first restore
generates the local package. Use a fresh NuGet cache for release verification.

```powershell
dotnet build UnphasedNina.slnx
dotnet test UnphasedNina.slnx --no-build
```

[Contributor guide](CONTRIBUTING.md) · [Maintainer release guide](docs/RELEASING.md)

## Maintenance and disclosure

**zakky2k** maintains the plugin and is responsible for reviewing, testing and approving
changes. Development was assisted by a locally run Qwen3.8-FlashNext model and
ChatGPT/Codex.

## Licence

Unphased Nights is licensed under [MPL-2.0](LICENSE.txt). See
[Third-party notices](THIRD-PARTY-NOTICES.txt) for redistributed code and its licences.
