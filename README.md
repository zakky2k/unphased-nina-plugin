# Unphased Nights

**Visualise darkness, twilight and moonlight with altitude overlays for the Moon, planets and deep-sky targets across consecutive nights in a single interactive astronomical chart.**

**[Download the Windows plugin ZIP · v0.11.13.0 Beta](https://github.com/zakky2k/unphased-nina-plugin/releases/download/v0.11.13.0/UnphasedNina.0.11.13.0.zip)**

Requires N.I.N.A. **3.2.0.9001 or newer**. This beta is available as a manual install.

1. Close N.I.N.A. and extract the ZIP directly into
   `%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights\`.
2. Check that `UnphasedNina.dll` sits directly inside that folder, then reopen N.I.N.A.
3. In **Imaging**, use the Unphased Nights button in the Info bar - the badge with the moon,
   horizon and star - to open the planner.

[All releases](https://github.com/zakky2k/unphased-nina-plugin/releases) · [Changelog](CHANGELOG.md) · [Build and test](#build-from-source)

## Three perspectives in one view of the night.

### Lunar and planetary phases

<img src="assets/pillars/lunar-phases.svg" width="64" height="64" alt="A crescent Moon with its trajectory across the horizon">

Explore the altitude curves and phases of the Moon, Mercury and Venus on the selected night.
Identify dark imaging windows when the Moon is below the horizon.
Use Lunar Atlas to examine the visible lunar surface at its calculated phase, with photorealistic
surface detail and high-definition dynamic terrain shadows.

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

Groups you have never toggled collapse automatically if the dock is narrower than 640 DIP
or shorter than 400 DIP, or if the primary display is below 1,080 DIP in effective height.
You can reopen any group, and your saved choices take precedence over the automatic defaults.
The header wraps onto additional rows as needed.

Drag a group by its title to reorder it or move it to the top, bottom, left or right inside the Unphased panel.
The layout previews while you hold the mouse button. Release inside a highlighted dock to save, or press **Esc**
to restore the starting layout. The chevron opens or closes the group.

## Planner controls

- **Overlays** start with the Moon enabled. Use **All** or **Reset** in each group. **Targets → All** preserves enabled targets and fills open slots in list order, up to 10. You can keep additional targets saved.
- **Glyph style** offers photorealistic artwork for the Sun, Moon, planets and deep-sky object types. The Moon's shading follows the observing site and time, with simulated warming near the horizon in Photorealistic mode.
- **Lunar occultations** is experimental and starts off each session. Enable it to mark predicted events for displayed planets and single stars. **Deep-sky proximity** estimates close passes for displayed targets with a catalogue size. **Find next** searches enabled alerts up to 90 days ahead and jumps to the event. Hover over a marker for timing details.
- **Print** offers the chart on a white background or in the colours you see on screen. Either page carries the chart window, the site, sunset and sunrise, darkness and moonless figures, the Moon's illumination at midnight, the time marker when one is set, and a legend below the chart. A **label override** in the print options draws the chart lettering slightly larger for paper.

## Lunar Atlas

Choose **Lunar Atlas** from the leftmost menu in the Unphased dock. The view opens at the
chart's scrubbed instant, or at the current time when the chart has no marker. Use the same calendar to
pick a UTC date, then edit the UTC time (to the minute) or step it by an hour with the time scrub arrows. **Now** sets
both to the current instant. Use the zoom buttons or scroll over the disk to zoom, and drag to pan.
**Fit** restores the centered view. The **Options** group after **Lunar Console** holds the
display mode, orientation, map menus, sliders and toggles. The night palette gives the Moon
a red tint. The surface, lighting and relief work offline.

**Globe view** and **Globe photo** rotate the Moon and follow the same selected UTC
date and time as Photo. The terminator and existing terrain shadows follow the Moon
during rotation. Atlas recalculates terrain shadows for the new view when it settles.
Use **Shadow intensity** in either globe mode.

For optional deep-zoom WAC_EMP colour and brightness detail, open **Base photo →
WAC_EMP sector photos**. You can install one area or use **Full set** for all eight sectors
and both polar caps. [WAC_EMP first-time installation](docs/LUNAR-WAC-EMP-FULL-COVERAGE.md#first-time-installation)

To copy all prebuilt Atlas caches to another N.I.N.A. installation, open **Lunar Atlas
Caches** on the plugin’s Options page. [Cache transfer instructions](docs/LUNAR-ATLAS-CACHE-TRANSFER.md)
To inspect downloaded map coverage and overlays, open the [archive viewer](tools/README.md#archive-viewer).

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

**Atlas** draws an offline vector map with mare outlines and named features. **Photo** renders the
bundled 4,096 × 2,048 NASA color map and redraws the visible area after a zoom or pan, so craters
stay sharp when zoomed in. Both show the Moon's
apparent topocentric RA/Dec and offer **Overlay Details** and a lunar grid. Hover for lunar coordinates
or click a feature for its location and size.

The bundled map includes 8,965 named natural features and 66 curated landing, crash and impact sites.
The optional **Robbins crater overlay** downloads a 92 MiB USGS archive after confirmation and
caches the crater positions and diameters locally (about 16.5 MiB). Zoom in to see additional outlines in Atlas
or Photo, raise **Overlay Details** for smaller craters, and click an unnamed crater for its
Robbins catalog ID. The overlay works offline after installation and can be removed from
the **Overlays** menu. **Base photo** and **Elevation map** compare NASA downloads
by resolution and size. Choose a map to see its source and required free space before
downloading. You can switch between installed maps, return to the bundled maps, or remove
individual caches from the same menus. The selected elevation map applies to both views.
If you fetch a map yourself, the cache folder may not exist yet, since it only appears with the first
installed map: create it, put the file in it under its published NASA name, then choose that map again.
The menu offers to check its SHA-256 and install it instead of downloading it again, and removes the
file you placed once the conversion succeeds.

| Menu | Map | Resolution | Download | Installed cache |
| --- | --- | --- | --- | --- |
| Base photo | Bundled photo | 4,096 × 2,048 | ships with the plugin | – |
| Base photo | NASA 2019 8K | 8,192 × 4,096 | 48.3 MiB | 7.3 MiB |
| Base photo | NASA 2019 16K | 16,384 × 8,192 | 178.3 MiB | 25.8 MiB |
| Base photo | NASA 2019 RGB 8-bit TIFF | 27,360 × 13,680 | 494.1 MiB | 75.2 MiB |
| Base photo | NASA 2025 RGB 16-bit TIFF | 27,360 × 13,680 | 2.4 GiB | 59.8 MiB |
| Elevation map | Bundled elevation | 1,024 × 512 | ships with the plugin | – |
| Elevation map | NASA LOLA 16 ppd | 5,760 × 2,880 | 31.7 MiB | 28.2 MiB |
| Elevation map | NASA LOLA 64 ppd | 23,040 × 11,520 | 506.3 MiB | 439.4 MiB |

A download needs the source and the converted cache on the drive at the same time, so it asks for both
plus a quarter again; a file you fetched yourself is already on the drive, so installing it only asks for
room for the cache it produces — about 124 MiB for the 2.4 GiB 2025 mosaic rather than the 3.1 GiB a
download asks for.

The bundled photo already carries more than the screen or a whole-disc print samples; the 8K map
doubles it, and that gain shows in deep zoom on paper.

The four NASA colour maps are all renderings of the same LROC mosaic, 399 m per pixel at the equator, so
they differ in processing rather than resolution: the 2019 maps are measurably crisper wherever the mosaic
has data, and the 2025 map carries deeper colour and a wider tonal range. That mosaic stops at ±70°
latitude, so near either pole every colour map shows a low-resolution albedo fill rather than surface
detail. See [lunar atlas validation](docs/LUNAR-ATLAS-VALIDATION.md#what-the-two-full-size-colour-maps-actually-carry)
for the measurements.

**Polar terrain** is a separate choice under the elevation menu: NASA's LOLA polar grids, 75 to 90° at
both poles, at 120 m or 60 m per pixel. Any equirectangular elevation map is stretched at high latitude -
at 85° its samples sit tens of kilometres apart along a parallel however fine the map is - so the caps are
the only way crater rims near a pole become visible at all. Over a crop from 72 to 90° north the mean
slope the shading reads goes from 0.057 to 0.116 once they are installed. Both caps install and remove
together, about 189 MiB of cache at 120 m and 688 MiB at 60 m, they are independent of the selected
elevation map, and they can be switched off again. They change no colour: past ±70° the photo maps still
show an albedo fill.

The full-size photos and 64 ppd terrain are converted into local tiles for close zoom.
The original TIFF is discarded after conversion. Installed maps work offline.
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

Use Windows, the .NET 10 SDK specified in [`global.json`](global.json) and the .NET 8
Windows Desktop Runtime. Run both commands from the repository root.

```powershell
dotnet build UnphasedNina.slnx
dotnet test UnphasedNina.slnx
```

[Contributor guide](CONTRIBUTING.md) · [Repository tools](tools/README.md) · [Maintainer release guide](docs/RELEASING.md)

## Maintenance and disclosure

**zakky2k** maintains the plugin and is responsible for reviewing, testing and approving
changes. Development was assisted by a locally run Qwen3.8-FlashNext model and
ChatGPT/Codex.

## Licence

Unphased Nights is licensed under [MPL-2.0](LICENSE.txt). See
[Third-party notices](THIRD-PARTY-NOTICES.txt) for redistributed code and its licences.
