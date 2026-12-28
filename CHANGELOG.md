# Changelog

## Unphased Nights 1.11.3.0 candidate

- Search for lunar and Martian features in Atlas Display Options. Choose a
  highlight or type a name to centre the globe, even with labels hidden.
  The view fits the estimated feature diameter or zooms in fully for sites.

- Atlas uses Vulkan on Windows for supported lunar photographs, lighting
  and terrain shadows. If the device becomes unavailable, Atlas uses the
  CPU and keeps your acceleration preferences.

- Atlas and the Orrery share the same Vulkan-only runtime build. The Orrery uses CPU rasterisation for overlays.

- The Windows installer includes the native renderer. Optional Atlas image
  sets are distributed separately.
- Added links to the source repository and versioned downloads.

## Unphased Nights 1.11.0.0 Beta

Requires N.I.N.A. 3.2.0.9001 or later on Windows x64. We tested the 1.11 Beta package on nightly 3.3.0.1074. Earlier stable and HF1 RC2 tests used a previous build.

- Replaced the Orrery’s embedded WebView2 viewport with a native renderer. It opens offline, uses Vulkan by default and supports software rendering if GPU startup fails.
- Return from Night Planner to the same Orrery camera and time with playback paused. Switch to Atlas to inspect a supported body at the selected time.
- Explore 14 Atlas workspaces offline with the Medium Moon map, Viking Mars imagery and 12 bundled illustrations or mosaics. Imported caches take priority.

See the 1.11 Beta notes for installation, optional downloads and coverage limits.

## N.I.N.A. 1.10.0.0 Beta and Atlas Server 1.13.0.0

Requires N.I.N.A. 3.2.0.9001 or later. Tested successfully on stable 3.2.0.9001, HF1 RC2 (3.2.1.3002-rc) and nightly 3.3.0.1074.

- Explore Callisto in Globe and Photo views with the Voyager and Galileo
  monochrome mosaic. Detail varies across the map and gaps stay blank.
- Download the mosaic in Atlas Server, preview the cache and export it
  for offline use in N.I.N.A. Choose JPEG, PNG or Deflate.
- Cache Builder samples more of the surface when estimating the size
  of large monochrome maps for Europa, Ganymede and Callisto.

## N.I.N.A. 1.9.0.0 Beta and Atlas Server 1.12.0.0

- Explore Ganymede in Globe and Photo views. Switch between monochrome
  and enhanced colour without moving the camera or changing the time.
- Download the Voyager and Galileo mosaics in Atlas Server. Build the
  monochrome map on its own or add colour where alignment is verified.
  Other areas stay monochrome. Export the cache for offline use in N.I.N.A.

## N.I.N.A. 1.8.0.0 Beta and Atlas Server 1.11.0.0

- Explore Europa in Globe and Photo with the Voyager and Galileo mosaic.
  Choose close-ups of Cilix, Pwyll, Agenor, Rhadamanthys and Yelland.
- Download each site's imagery and stereo relief independently. Build
  and preview the cache in Atlas Server, then import the ZIP into N.I.N.A.
  Heights are relative to each site.
- Manage Catalogues now checks every page of the download queue before
  allowing a catalogue to be removed.

## N.I.N.A. 1.7.0.0 Beta and Atlas Server 1.10.0.0

- Explore Saturn with either Hubble OPAL rotation from 29 August 2025
  and optional methane imagery. The viewing clock moves the observer
  and sunlight while the selected observation stays fixed.
- Inspect simulated rings and mutual shadows, compare the original map
  with the estimated equatorial strip and jump to the Cassini Division
  or Encke gap. Six viewing presets include a shadow study.
- Discover and queue the supported OPAL files in Local Archive. Build
  a cache in Atlas Server and import the ZIP into Saturn Atlas in N.I.N.A.
- Centre the map and fit the workspace on all shared raster viewers.

## N.I.N.A. 1.6.0.0 Beta and Atlas Server 1.9.0.0

- Explore Venus in Globe and Photo using Magellan synthetic colour
  and optional measured elevation. Photo simulates lighting on the
  mapped surface beneath the clouds.
- Select 75 m left-look radar regions in Local Archive and download
  only the selected areas. Include up to 32 regions per cache.
- Select a radar region to centre the globe in either host. Gaps in
  the radar coverage retain the global synthetic colour map.

## N.I.N.A. 1.5.0.0 Beta and Atlas Server 1.8.0.0

- Explore Jupiter in Globe and Photo using either Hubble OPAL rotation
  from 17 April 2018. Changing viewer time keeps the observation fixed.
- Build and export colour maps with optional monochrome methane layers.
  Choose the encoding for each map and import the ZIP in N.I.N.A.
- Read System III west longitude on the oblate disk. Unmapped polar
  regions remain blank. These historical cloud maps have no terrain.

## N.I.N.A. 1.4.0.0 Beta and Atlas Server 1.7.0.0

- Explore Io in Globe or Photo in both hosts. Photo uses the approximate
  sight line to Jupiter and Io's own rotation.
- Build a cache from the historical false-colour Voyager and Galileo mosaic.
  Add optional Tvashtar imagery and local relief, then export the map for
  offline use in N.I.N.A.
- Choose 26 November 1999 or 22 February 2000 to centre on Tvashtar.
  The selected images replace the mosaic only inside their mapped area
  on that UTC date. The elevation model shows relative relief.

## N.I.N.A. 1.3.0.0 Beta and Atlas Server 1.6.0.0

- Explore Enceladus in Atlas Server and N.I.N.A. Download the Cassini ISS
  mosaic and optional elevation data in Local Archive, build a cache and
  export it for offline use in the plugin.
- Use Globe to explore the mosaic or Photo for an approximate view from
  Earth. Photo uses the sight line to Saturn and the rotation of Enceladus.
  Relief is limited to the coverage and resolution of the elevation data.
- Enceladus and Mercury keep separate maps, camera positions and display
  settings. Planner and Orrery remember which Atlas to return to.

## N.I.N.A. 1.2.2.0 Beta and Atlas Server 1.5.2.0

- Rotate Mercury more smoothly or choose Photo to see it from your
  observing site. Adjust brightness and contrast, toggle the grid and
  terrain relief, zoom to 64× and print the view. Saturation stays visible
  and disabled for monochrome imagery.
- Mars now uses the same tone adjustments in both viewers. The plugin
  adds separate Globe and Photo lighting settings and terrain controls.
- Discover catalogues in Atlas Server and queue selected Mercury MDIS
  charts. Cache Builder offers optional contrast matching and edge
  blending for supported imagery on the Moon, Mars and Mercury.
- Mercury now shares storage, retry, preview and build progress controls
  with the other Atlas workspaces.

## N.I.N.A. 1.2.1.0 Beta and Atlas Server 1.5.1.0

- Mercury now shares the other Atlas pages’ encoding and resource controls.
  Its builder processes tiles in parallel within your CPU, memory and
  conversion limits. Options shows active work and cache memory by body.
- Choose JPEG, PNG or Deflate for Mercury imagery. Lossless predictive
  compression preserves native Mercury elevation precision.
- Moon, Mars and Mercury also offer optional lossy predictive compression
  that rounds elevations to the nearest metre. Update both Atlas Server
  and the plugin before sharing caches that use the new encodings.

## N.I.N.A. 1.2.0.0 Beta and Atlas Server 1.5.0.0

- Try the Mercury Atlas pilot. Queue the source mosaic and optional elevation
  data in Atlas Server, build a cache and export it for offline use in N.I.N.A.
  The globe uses the mosaic’s original lighting and supports optional relief.
- Manage Moon and Mars catalogues in Local Archive and choose how dates
  and clocks appear across Atlas, Night Planner and Orrery.
- New observing sites follow the Atlas Server time zone. Orrery adds decade
  and century steps and a wider Time Scrub control in N.I.N.A.

## N.I.N.A. 1.1.0.0 Beta and Atlas Server 1.4.0.0

- Explore the Solar System in the interactive 3D Orrery. Open it from the
  Night Planner dropdown in N.I.N.A. or beside Night Planner in Atlas Server.
- Scrub or play orbital motion, view a target from Earth, and open the Moon
  or Mars in Atlas at the selected time. Planet names and clicks take priority
  over unresolved moons.
- The plugin uses native dockable controls and requires the Microsoft Edge
  WebView2 Runtime for the Orrery viewport.

## N.I.N.A. 1.0.5.0 Beta and Atlas Server 1.3.2.0

- Atlas Server and the Mars Cache Builder preview now use the same smooth zoom
  transitions as the dock. Imagery and terrain keep independent transition ranges.
- A regional layer remains visible within its coverage when its base is absent
  or hidden. Identical transition bounds switch at the selected zoom.

## 0.11.27.0 Beta

- Unphased Atlas manages downloaded source catalogues and saved cache sets
  through the Local Archive and Cache builder pages. Build editable layer
  recipes, preview lighting and registration, deploy a verified set to N.I.N.A.,
  or restore an earlier set from Inventory.
- N.I.N.A. reads saved zoom transitions for imagery and terrain, supports new
  regional imagery and elevation formats, and shows the vector globe in gaps
  when a recipe uses regional imagery over a vector background.
- Local Archive supports per-queue limits, automatic timeout recovery, a
  failover archive drive and regular download entries for the Gazetteer,
  Mare Boundaries, and Landing and Impact Sites overlays.

## 0.11.26.0 Beta

- Atlas photo rendering, terrain lighting and viewport shadows use a compatible
  dedicated GPU by default. Each GPU option can be switched off and a reported
  driver failure switches off the affected option.
- The GPU photo cache grows as you pan and zoom and trims to 75% of the local
  video memory available to N.I.N.A.

## 0.11.25.0 Beta

- Added opt-in GPU projection and blending for zoomed Earth-facing Photo views.
  The renderer reuses visible tiles across pans and zooms and can use GPU photo
  acceleration independently of GPU terrain relief.

## 0.11.24.0 Beta

- Extended the native Kaguya photo to use prepared local JAXA source tiles
  outside Copernicus, with bounded readers and fallback at coverage edges.
- Fixed a large intermediate-zoom delay near the lunar limb by retaining
  each WAC sector's decoded tiles across a wider scanline.

## 0.11.23.0 Beta

- Added an opt-in Copernicus photo from the native JAXA Kaguya Terrain Camera
  mosaic at 7.4 m per sample. The offline cache includes preview levels for
  wider views and keeps the existing Moon Trek and WAC photo choices.

## 0.11.22.0 Beta

- Added optional GPU terrain lighting and full-resolution cast shadows for
  deep-zoom Earth-facing Photo views with the tiled elevation map. The CPU
  renderer remains available during GPU preparation and on unsupported hardware.

## 0.11.21.0 Beta

- Restored physically visible sunlight on crater rims and peaks beyond the geometric
  terminator. Terrain checks extend into a band of up to 15° and deeper night keeps the
  lightweight base photo.

## 0.11.20.0 Beta

- WAC_EMP menus use the active theme foreground and show which tier is active.
  Installed or covered zones no longer offer duplicate downloads.
- Earth-facing Atlas detail is sampled on the daylight side. Fully dark crops use the
  base-photo overview and skip elevation and polar ray marching. Globe photo retains detail
  around the Moon.

## 0.11.19.0 Beta

- Moved Lunar Atlas cache transfer to the plugin Options page. Import activates the
  best installed caches, and the same page can activate an existing collection or open its folder.
- The WAC full-set menu identifies the offline build from downloaded originals.
- **Globe view** opens the vector globe. **Globe photo** shares its camera, uses a light
  preview while rotating, and restores detail after release. **Fit** restores the Earth-facing view.

## 0.11.18.0 Beta

- **Cache transfer** exports all installed Lunar Atlas caches to one folder. Import
  verifies and copies the missing caches offline without rebuilding them or overwriting
  installed files. Cache transfer instructions

## 0.11.17.0 Beta

- **WAC_EMP sector photos → Full set** installs all eight sectors and both polar caps from
  an archive folder or by downloading missing originals in N.I.N.A. Choose 152 ppd colour
  or 304 ppd with brightness detail. Rerunning the job skips completed caches.
- The WAC_EMP PowerShell downloader can create and populate the complete archive from a
  fresh folder. See the WAC_EMP installation guide.

## 0.11.16.0 Beta

- WAC_EMP sector photos use the Atlas download and local-file workflow. Choose a sector and tier
  to verify and convert existing IMG originals, or download the missing originals and build the
  cache inside N.I.N.A. The native converter replays the verified colour and registration settings.

## 0.11.15.0 Beta

- Added **Display mode → Globe view** in Lunar Atlas. Drag to rotate past the limb and explore
  imported WAC sectors. Shift-drag pans and the mouse wheel zooms. The globe displays the photo
  without simulated shadows. **Fit** restores the Earth-facing view and its previous display mode.

## 0.11.14.0 Beta

- Added optional **WAC_EMP sector photos** for deep zoom in Lunar Atlas Photo mode. Import selected
  areas from prepared local caches for 152 ppd colour and registered 304 ppd brightness detail.
  The selected base photo covers areas without installed WAC imagery. See the sector runbook.
- Hardened manual `.tiles` imports with archive and decompression limits and PNG checks before
  decoding. A rejected import leaves the existing cache installed.

## 0.11.13.0 Beta

- Added the optional **Copernicus regional photos (test)** menu in Lunar Atlas Photo mode.
  Import a prepared local cache to try WAC colour with 304 ppd brightness detail or the Kaguya
  grayscale photo. One regional choice is active at a time. Existing polar colour and the
  selected base photo still provide coverage around the regional crop.
- Added a centre-on-Copernicus action and up to 19,200% zoom while a regional photo is selected.
  Kaguya retains source lighting. Set Shadow intensity to 0% for the source-photo view.

## 0.11.12.0 Beta

- **North polar colour in Lunar Atlas.** Open **Base photo → WAC_EMP north polar colour** to
  download three LROC bands and install an optional 200 m/pixel colour layer. The confirmation
  shows the source link, storage needed and coverage. The menu also accepts verified local IMG
  files or a prepared cache. The selected base photo fills gaps in WAC coverage.

## 0.11.11.0 Beta

- Added a reusable Lunar Atlas render benchmark. It uses installed
  caches and fixed observing geometry to compare terrain tiers, shadow ray steps and edge sampling.
  It exports matched renders, stage timings and probe counts.
- Added a 152 ppd WAC_EMP polar colour pilot plan for subsequent imagery
  comparisons. This release adds the benchmark and preserves the Atlas's render defaults.

## 0.11.10.1 Beta

### The near-field march stops at half a mask pixel

0.11.10.0 walked the fine stride at the installed map's own spacing - **60 m** with the finest polar tier -
which is finer than the picture can draw. Measured over the same Hermite ground, 15 × 10.5 km on the 60 m
caps, five marches over the same DEM scored against a dense 50 m reference, with the Sun **12° up** so
almost no ray exits early and the cost is honest:

| Mask pixel | Cost against the old stride: terrain spacing / half a pixel / whole pixel | Shadow crossings recovered, of 187 / 62 / 27 | Error against the reference (old stride) |
| --- | --- | --- | --- |
| 150 m | 2.9× / **2.5×** / 1.7× | 186 / **183** / 159 | 0.0006 / **0.0014** / 0.0044 (0.0272) |
| 270 m | 3.0× / **2.2×** / 1.5× | 61 / **52** / 43 | 0.0005 / **0.0047** / 0.0095 (0.0287) |
| 400 m | 4.0× / **2.0×** / 1.5× | 27 / **21** / 12 | 0.0001 / **0.0058** / 0.0139 (0.0274) |

**Half a pixel is the default:** it keeps the shadow detail and gives back about a third of the cost. In
terrain that is mostly in shadow - a polar terminator at a 2° sun - the fine stride is often *cheaper* than
the coarse one, 0.7 to 1.1×, because it reaches full occlusion and stops several kilometres sooner.

One thing that came out of timing a real session, said plainly because it is easy to misattribute: the near
field only engages when a shadow-mask pixel is finer than half the march step - about **474 m** with the 64
samples-per-degree elevation map, since that step comes from the bundled grid's 5,760 columns rather than
the installed one. The zoom readout fixes the ground scale exactly: the fitted disc is 3,474 km across the
panel's smaller side, so at **3,333 %** a crop is about **104 km** of latitude tall and its mask pixel is
about **150 m** - well inside that gate, near field engaged. But at that pitch and a sun within a degree or
two of the horizon, the measured cost of the near field is **0.9 to 1.1 times** the coarse march, because a
fine stride reaches full shadow and stops several kilometres sooner. So a redraw that goes from 5 s to 13 s
with **Full-resolution shadows** switched on there is mostly that option's own cost - a mask at viewport
resolution plus its subpixel edge pass - which 0.11.9.0 paid in the same situation. The 2.9 to 4.0 times
the fine stride can cost belongs to sun angles where the terrain is lit.

## 0.11.10.0 Beta

### The full-resolution shadow march walks its near field at the resolution it is reading

A cast shadow is found by walking a ray towards the Sun and asking what the terrain along it rises above
the Sun's lower limb. That walk stepped at about 950 m wherever you were, which is ten to twenty times
coarser than the polar grids installed in 0.11.9.0: a rim a few hundred metres wide could fall entirely
between two samples, and the refinement pass only searches around samples it already has, so a rim that
was never sampled is never found. Full-resolution shadow masks - the deep-zoom option in Lunar Atlas and
printing - now walk the **first 5 km of each ray at the spacing of the terrain that ray is actually
reading**, and the previous stride resumes beyond 5 km. Nothing beyond that costs more, and the overview
mask is untouched.

The spacing follows the ray's own direction, not its latitude. An equirectangular elevation grid closes up
by cos latitude, so the 64 samples-per-degree map at 85° is **474 m along a meridian but 41 m along a
parallel**: one latitude-derived floor would oversample north-south rays tenfold and still miss east-west
ones. Where a polar cap carries the terrain its pixel spacing is the spacing in every direction, because
polar stereographic does not converge; across the blend band the finer of the two is used, and the step
never goes below 30 m.

Measured against a dense 50 m reference march on the same published 120 m caps, fixed Sun 2° above the
horizon, 7,000 points per area at 150 m spacing over 15 × 10 km:

| Field | Mean error against the reference | Points the reference shadows that the old march left lit | With the near field |
| --- | ---: | ---: | ---: |
| Hermite, 88.6° N 43° E | 0.030 → **0.010** | 154 | **124 recovered** |
| Shackleton, 89.6° S 150° E | 0.020 → **0.002** | 135 | **130 recovered** |

Timed in the same runs, 7,000 points: 39 ms → 45 ms at Hermite and 11 ms → 5 ms at Shackleton, against
370 ms and 23 ms for the 50 m reference itself. A march stops as soon as the Sun is fully covered, so a
finer stride in terrain that is mostly in shadow at a 2° sun is not a slower march; sun angles where most
rays run to their full reach have not been timed, and the numbers are from this desktop CPU, not from
MeLE. The three masks per area, old / near field / reference, are in
lunar atlas validation.

The bound on how far a ray is worth walking also took its maximum from the coarse grid alone, and over the
poles that maximum is kilometres below what the caps hold - 6 km against 17.0 km over the test field - so
rays were being cut off before the terrain that shadows them. It now includes the caps' own recorded
maximum.

## 0.11.9.0 Beta

### Polar terrain: the poles stop being soft

Under the elevation map menu there is a new **Polar terrain** choice: NASA's LOLA polar-stereographic
grids for **75 to 90° at both poles**, in two tiers - **120 m per pixel** (221.7 MiB to download, about
189 MiB of cache) and **60 m** (886.9 MiB, about 688 MiB). It is chosen separately from the elevation
grid, always covers both caps at once, and can be switched off again. Both caps are downloaded and
converted in one operation with a single progress bar.

What it buys, measured over a crop from 72 to 90° north: the mean slope the shading pass reads goes from
**0.057 to 0.116**, the 95th percentile from **0.17 to 0.36**, and the share of pixels steep enough to
catch grazing sunlight from **41% to 63%**. The elevation grid the caps replace there samples about
474 m along a meridian but tens of kilometres along a parallel, which is why the poles were soft at any
zoom. Two hillshades of the same crop, with and without, are in
lunar atlas validation.

What it does not buy: it changes no colour - the photo maps still show an albedo fill past ±70° - and
the ray-march step floor of about 950 m means the finer grid pays off in slope detail and deeper zoom
before it pays off in long cast shadows.

Two things about these products could not be read off their own labels, so they were measured instead:
the caps are signed half-metres against a 1737.4 km sphere where this plugin's caches are unsigned
half-metres against 1727.4 km - converted caps now agree with the elevation grid already in use to
**9 to 23 m** - and the labels do not say which way round a polar grid faces, so both caps were compared
with that grid: the transform the plugin uses correlates at **0.98 to 1.00** at 76 to 84° latitude, where
a mirror or a quarter turn reaches 0.11 to 0.74. Source: NASA/GSFC and the LRO LOLA team.

## 0.11.8.9 Beta

### The colour maps say what each one actually buys

Measured row by row, the two 27,360 × 13,680 maps are the same LROC mosaic rendered twice at 399 m per
pixel - so describing them by bit depth alone hid the only real difference. Each row now says what it
buys: the 2019 mosaic is **measurably crisper wherever the source has data**, and the 2025 mosaic is
**softer but carries colour depth and a wider tonal range**. The numbers are in
lunar atlas validation.

Every colour map's popup also states what they share: all four are renderings of that one mosaic, at
399 m per pixel at the equator, and the mosaic stops at ±70° latitude - near either pole every one of them
shows a low-resolution albedo fill rather than surface detail. That is why the polar caps look soft at any
zoom, and why the next step is elevation rather than more colour.
LUNAR-POLAR-ELEVATION-PLAN.md works out how to bring LOLA's polar
stereographic grids - 120 m per pixel over the caps, against the 474 m the current elevation grid offers
there - into the elevation menu, and keeps the deferred WAC_EMP colour upgrade on the record.

## 0.11.8.8 Beta

### The 16K map's converted size is measured, not budgeted

The previous release left one figure estimated: it budgeted the 16K map's cache at 30 MiB on the grounds
that the source TIFF was not kept to re-measure. It is kept, in `assets/nasa`, and
`ConvertsPublishedNasaSource` now includes it: the cache is **27,083,230 bytes**. Installing that map from a
file you placed asks for 90 MiB free instead of 94, and downloading it asks for 268 MiB instead of 272.

Also recorded in lunar atlas validation:
the two 27,360 × 13,680 colour maps are the same source rendered twice at 399 m per pixel, and above ±70°
**neither** carries LROC WAC data - both are filled from a 3 km albedo map. Measured row by row, the 2025
map's polar caps hold almost no local detail at all, which is why they look soft.

## 0.11.8.7 Beta

### Free space is asked for by route, not per map

Installing the 2025 mosaic from a file already placed in the cache folder asked for **4.0 GiB** free - the
figure tuned for downloading it, where the 2.4 GiB source still has to arrive. That was not measured, and
it read as if the source had to appear twice.

Each map now carries the size its converted cache actually reached, and the two thresholds are computed
from it: a download needs source plus cache plus a quarter again (the 2025 map asks for 3.1 GiB instead of
4.0), while a hand-fetched file is already on the drive, so it only asks for the cache and its scratch
room - **124 MiB** for the 2025 map. The popup says so in the same breath: the conversion writes a 60 MiB
cache beside your file, so allow at least 124 MiB free.

The figures come from caches installed on a real machine, except the 16K one, which is budgeted from an
earlier 27 MiB observation; all are tabled in lunar atlas validation.
The explicit conversion test could not report the 8K and 16K caches at all, because it checked a plain JPEG
cache with the tile reader and failed before printing the size; that check now decodes the JPEG instead.

## 0.11.8.6 Beta

### The hand-back row says what the click will do

Its tooltip read "already in the Unphased folder: verified and installed, no download", which described a
finished state to someone who had not clicked yet. It now says "A copy of this file is already in the
Unphased folder. Click to verify and install, no download."

## 0.11.8.5 Beta

### The manual route says where the file goes, and what happens to it after

The folder the download popup hands over for manual fetching does not exist on a fresh install: it is
created by the first installed map, so the copy asked people to paste a path into File Explorer that was
not there.

- Above the folder box the popup now states the folder may need creating, that the downloaded file goes
  into it, and that the way back is to cancel this window and choose the same map again.
- Once the file is in place the popup changes shape. It drops the source link, the folder box and the
  description paragraph, because someone who put the file there has already done all of that: what is
  left is the exact file that will be read, the free space needed, and the check that runs first.
- The delete question is answered in that text rather than left to the observer. The plugin deletes the
  file you placed as soon as the conversion succeeds, so nothing has to be removed by hand; if the
  fingerprint does not match, nothing is installed and your file stays where it is.

## 0.11.8.4 Beta

### Tooltips name the row; the popup carries the detail

Every map and cache tooltip had grown into a paragraph: name, resolution, download size, free space, what
the cache is converted to and how it is used. Hovering a menu row was reading the confirm dialog twice, and
the one line that mattered got buried.

- Each row tooltip is now a single line: where it comes from, whether a copy is already on disk, or how
  much space an installed cache uses.
- The rows already carry the size in their header (`NASA 2019 8K · 8,192 × 4,096 · 48.3 MiB`), so repeating
  "Download size is 48.3 MiB" underneath said nothing new.
- Source, free space, conversion and usage stay in the confirm popup, which now also opens with the map's
  one-line description - the 8K entry still explains that its gain shows in a deep zoom print, so the
  distinction that stopped being obvious in 0.11.8.0 has not been edited away.
- The Robbins overlay rows were trimmed on the same rule; its download and removal popups already carried
  every number.

## 0.11.8.3 Beta

### A map you fetched yourself can be handed back

The download popup has always offered the source link for the larger NASA maps, but nothing ever read a
file you placed in that folder: existence was judged only on the converted cache, and pressing Download
re-fetched the whole thing. That made the 2.4 GiB mosaic awkward on a slow link.

- If the published file name is already sitting in the cache folder, the map's menu row changes: instead
  of a download it offers to **verify and install** what is there, and its tooltip says so.
- The popup names the exact file it found, and warns that it is discarded once the conversion succeeds -
  the one part of this that removes something you put there yourself.
- Nothing is trusted on its file name. The pinned **SHA-256** is checked across the whole file first, and
  a mismatch installs nothing, leaves the file alone and says "That file did not match". The byte-length
  check runs before hashing, so a placeholder is rejected immediately rather than after a minute.
- Conversion reuses the existing local pipeline, so the tiled mosaics and the JPEG caches come out
  identical to a downloaded install.

## 0.11.8.2 Beta

### The download popup hands over its two values properly

The popup that offers a large NASA download tells you to fetch the file yourself and tells you which
folder it wants. It gave you the folder as a label, which cannot be selected, so the manual route asked
for a path to be retyped.

- The source link and the local folder are both read-only text boxes now: click-drag, Ctrl+A, Ctrl+C.
- Each has a small copy button beside it, drawn rather than an icon font so it looks the same on the
  MeLE, and each button has its own one-line tooltip.
- The button answers with a tick for a moment, because a silent copy is indistinguishable from a broken
  one. If another process is holding the clipboard, the button selects the text instead so Ctrl+C still
  works; that path is exercised by the test, since the clipboard belongs to the desktop and is not
  always available.
- Glyph ink falls back to a neutral colour when a theme brush turns out to be fully transparent, which
  is what hid the glyph in the first render.

## 0.11.8.1 Beta

### The Base photo menu tells the truth about the bundled map

- Its first row still read **Bundled photo · 8,192 × 4,096** after 0.11.8.0 had made the bundled map
  4,096 × 2,048 — which made the 8K download look like it offered nothing. The row now takes its
  number from the texture that actually ships, so it cannot go stale again.
- The **NASA 2019 8K** row had inherited the 16K row's wording. It now says what it buys: twice the
  detail of the bundled map, and that shows in **deep zoom on paper** rather than on screen.
- Measured in real print geometry (A4 landscape at zoom 3.45, a 2,172 × 1,532 page): the two maps agree
  on tone to within 2.3 levels on average with no pixel beyond 24, and the 8K carries **twice the edge
  detail** in the busiest area — small craters the bundled map smears.
- The README's map table now lists the bundled photo and elevation alongside the downloads.

## 0.11.8.0 Beta

### The download is 7 MB smaller and the photo view holds 75 MB less memory

Nothing you see has moved. What changed is what the plugin carries.

- **The bundled photo texture is now the 4K NASA map** - 4,096 × 2,048, 1.4 MB instead of 7.4 MB. The
  panel never samples more than 1,536 pixels across the disc and a whole-disc print about 2,200, so the
  smaller map already holds more than those paths read. Deep zoom on paper is where the extra detail
  helps, and **the 8K mosaic is now a download** in the Base photo menu next to 16K: fetched once,
  converted, cached, exactly like the other upgrades. The bundled map is regenerated from the same
  pinned NASA source; a Copernicus crop rendered from the two maps differs by 2.3 levels on average,
  with most pixels within one level.
- **The photorealistic sprites ship as a JPEG plus a separate alpha plane** - 0.73 MB instead of 1.8 MB,
  because a PNG of photographs stores the alpha inside every pixel. The PNG stays the master artwork in
  the repository and the plugin reassembles the same sheet when it loads. Rendered glyph sheets differ
  by 0.04 levels on average, two pixels in the whole sheet by more than eight.
- Decoded, the photo view now keeps a 25 MB buffer for the life of the process rather than 101 MB.

## 0.11.7.3 Beta

### Fit full disk moved down to the buttons

The button now sits under the preview, in the same row as **Print** and **Cancel**, on the left of
them - where a press is easy to find after looking at the sheet, rather than in the preview's caption
line. It does exactly what it did before.

## 0.11.7.2 Beta

### The print preview can fit the whole disk, and the flat Atlas prints as drawn

- **Fit full disk** sits in the **Print preview** header of the Atlas print popup. It is the zoom
  group's **Fit** button doing the same thing: zoom back to one, centring reset. The preview redraws,
  the page follows, and the Atlas panel behind the popup is fitted too - the print crop has always
  been the live view, so the button changes the view rather than keeping a separate print-only crop.
- **A flat Atlas print opens on 0 % brightness.** The Atlas' own grey fills are the tones it prints
  in, so it now goes to paper exactly as drawn unless you raise it. A photograph still opens on
  **+12 %**, because a photo prints darker than a glowing screen.

## 0.11.7.1 Beta

### Names on both sides of the terminator, and the print page can turn

- **The label allowance is counted per side.** At **All** overlay detail the lit half of the disc and
  the unlit half each get **150 names**, instead of both halves sharing one allowance of 130. On a
  half-lit disc the map now draws 150 lit names whether or not the night-side names are switched on,
  and the night side adds its own on top. Up to the 70 % stop the allowance is what it always was;
  it stays a flat count that does not follow zoom, and the unnamed rims still come from the outline
  floor, so they keep populating as you zoom in.
- **Paper orientation in the print options.** The Atlas print popup now offers **Landscape** or
  **Portrait**. The preview turns with the choice, and because the crop follows the sheet, portrait
  shows more moon above and below rather than a rotated moon. The planner print keeps its single
  layout.
- **0 % is back in the brightness choice.** The popup reads **0% / +12% / +25%**, and **+12%** is
  still what a photograph opens on. 0% prints the tones exactly as drawn.

## 0.11.7.0 Beta

### Two smaller label sizes in the Lunar Atlas

- **Label size** in **Lunar Atlas → Options** now runs over **eight stops, 0 to 7**. The two new
  smallest draw names 8 and 9 units across (10 and 12 for the selected feature), for the deep-zoom
  views where the lettering is the crowding thing. Every size from the third stop onwards draws the
  size it always drew, so the old first stop is now the third and the old top is 7.
- A size you had already chosen moves up two stops on the first start, so the map draws what it
  drew before. A profile that never touched the slider starts on the new smallest size.

## 0.11.6.1 Beta

### The label switch got its label

- **Lunar Atlas → Options** now reads **High contrast labels** beside the switch, next to
  **Label size**. The toggle style draws only `ON` or `OFF` and ignores text set on the
  control itself, so the choice arrived as a bare switch with nothing to say what it
  switches. It is named the way every other option in that row is: words beside the
  control, not on it.

## 0.11.6.0 Beta

### Reworked print pipeline

- Print the **Night Planner** chart in an ink-saving white-paper style by default or
  use the screen colors. Both views include a legend and the relevant timestamps
  and observing details.
- **Lunar Atlas** re-renders for the selected paper, keeping the view center and scale
  while revealing more terrain where the page has room. The print popup previews the
  page in A4 landscape with **+12%** (default) or **+25%** brightness. The selected
  shadow intensity is applied after brightening to preserve the night side and cast
  shadows.
- Set **Label size** and **High-contrast labels** in **Lunar Atlas → Options**. The map,
  preview and print use the same style. Level 0 keeps the standard text and box
  dimensions. Levels 1–5 add 10% text size per step with compact padding. High
  contrast is optional at every size and uses black text on solid white.

## 0.11.5.3 Beta

- Lunar Atlas print options show a live A4 landscape preview for the current view.
  The preview updates with the brightness choice and the six-stop label slider.
  Level 0 uses the map's usual labels. Levels 1–5 add 10% per step and use black
  text on white labels for monochrome printing.

## 0.11.5.2 Beta

- Lunar Atlas prints apply the selected **Shadow intensity** after brightening the ground.
  The night side and terrain cast shadows remain visible at +25% and +50%, including
  when larger labels are selected.
- The Atlas renders to the printable map area. It preserves the view's center and
  scale and extends the framing where the paper has room for more terrain.

## 0.11.5.1 Beta

- The print lightening is now a **gain that matches the percentage it offers**. The curve it used
  before lifted the dark end of the picture far more than the bright end - a "+25 %" printout moved a
  shadowed tone by over half again while the lit terrain next to it barely moved - which is what made
  the terminator and the dark side of the moon print flat. Now every tone on the ground, the shading
  included, rises by exactly the chosen amount, so the day/night difference keeps the proportion the
  shadow slider set and only the already-white highlands run out of room at the top.
- The lettering, outlines and grid are still drawn back on top untouched, so brightening the page
  never softens a line or a label. Both **Photo** and **Atlas** keep the choice: the photograph was the
  original request in 0.11.3.0, and 0.11.5.0 added the flat map, whose grey fills print dark the same
  way.

## 0.11.5.0 Beta

- **Print options** now offer the brightness choice in **Atlas** mode as well as **Photo**, and the flat
  map starts at +25 % like the photograph does - test prints came out darker than the screen in both
  modes. What gets lightened is the ground the picture stands on: the photograph in Photo mode, the
  disk and mare fills and the terrain shadow in Atlas mode. The crater outlines, grid, markers and
  lettering are redrawn on top at full contrast, so a lighter page never means a softer line or a
  muddier label.

## 0.11.4.0 Beta

- **Overlay details** in the Lunar Atlas now adds names before it adds anonymous outlines. To **70 %**
  the outline floor follows the label floor exactly: every crater the slider lets in is also named, so
  the change is visible in both layers at once, and a crater whose name will not fit is not drawn at
  all. From **80 %** the outline floor falls away below it, filling in rims that stay unnamed at 80,
  90 and 100 %, and each of those three stops adds its own share rather than 90 % and 100 % looking
  the same. Nothing that an earlier stop showed ever disappears again.
- The label allowance, which used to reach its ceiling at the middle stop, now climbs with the slider
  the whole way - that ceiling is why the stops above it appeared to add outlines only.
- The **Robbins crater overlay**, when installed and switched on, joins at the same point: 80 %, 90 %
  and everything at 100 %.
- Feature labels are the last thing drawn, after every crater rim and marker. Each crater used to be
  drawn complete in catalogue order, which let the rim of one crater paint itself straight across the
  name of another - the crossed-out labels near Newton and Short.

## 0.11.3.0 Beta

- Both views now ask what the paper should get before the printer dialog opens.
- **Photo brightness on paper** offers *Print as on screen*, *Lighten by 25 %* or *Lighten by 50 %*.
  A photograph under the lunar overlays starts at 25 %, because paper is lit by the room rather than
  from behind and a printed moon was coming out darker than the one on screen. Only the photograph is
  lightened: the grid, outlines, relief shadow and labels are drawn again on top at full contrast, so
  the terrain opens up without the lettering going grey. The atlas map mode and the night chart have
  no photograph to lighten, so they are not offered it.
- **Label override - increase size and contrast of the feature labels** draws the atlas feature
  labels, and the night chart's labels, slightly larger, with the padding, hair-thin border and solid
  background the chart chips use, sitting above the crater outlines rather than sinking into the
  picture. On the atlas the enlargement follows the squeeze from the screen to the page, so a
  zoomed-in view - where labels really do come out too small - gets larger ones, while a fit view
  that already prints them big enough gets none.
- Nothing about either view changes on screen: there is no new brightness slider, and the print
  choices apply to the picture the printer is handed.

## 0.11.2.0 Beta

- **Night Planner** and **Lunar Atlas** print. In the planner, **Print** offers the chart on a
  white background or in the colours you see on screen; either page carries the chart window, the
  observatory, sunset and sunrise, the darkness and moonless figures, the Moon's illumination at
  midnight, and the time marker when one is set. The legend moves off the chart and sits below it.
  The white page re-draws for paper - white canvas, black text, a dark Moon, twilight bands as
  light grey steps, overlay tracks from the light palette - while the chart on screen keeps the
  colours you picked.
- In the Atlas, **Print** sits beside **Copy** in the console and puts the view as displayed on
  paper: the photo or map surface, the relief layer, the crater and landing overlay, your pan and
  zoom, the console readouts and a legend. Empty space beside the disk is trimmed rather than
  printed as margin.
- When the drawing does not fit the chosen paper, the message says so instead of blaming the
  printer, and a printer that will not report its paper no longer takes the plugin down with it.

## 0.11.1.0 Beta

- Removed the optional 3 × 3 filtered elevation map, its local builder, and its Atlas
  controls. With the v0.11.0.0 ray-march refinement, the remaining visual benefit was
  limited to some extreme-zoom shadows, and render times were similar. A saved
  selection for the filtered map now falls back to the best installed elevation map.

## 0.11.0.0 Beta

- Lunar Atlas reduces visible ribbing along long shadows from sharp peaks at deep
  zoom. Balanced and **Full-resolution shadows** both use the fix once a ray-march
  step spans at least two shadow-mask pixels. The full-disc preview skips the extra
  samples. The fix works with the existing prefiltered elevation map.
- In [`LunarShadowRelief.cs`](src/UnphasedNina/Features/atlas/LunarShadowRelief.cs),
  `CastOcclusion` uses the normal ray spacing to find the strongest sampled
  obstruction. For a partially shadowed pixel, it samples up to two half-steps
  around that obstruction, within the original ray bounds, before computing how
  much of the Sun is blocked. This reduces the repeated edge error when the
  strongest obstruction falls between regular samples.
- Standalone crops of Mons Piton, Mons Pico and Tycho showed weaker ribbing and
  no measured slowdown on the test machine. Short-period variation along one
  section of Piton's shadow edge fell by about 67% with the existing prefiltered
  map. Some fine ribbing remains at extreme zoom.

## 0.10.3.0 Beta

- Lunar Atlas can build a **pre-filtered copy** of the 64 ppd elevation map on your
  machine, in which every height is replaced by the mean of its 3 x 3 neighbourhood, a
  [1 2 1] / 4 average applied once. Deep zooming carries far less of the fine parallel
  ribbing inside long cast shadows with it selected, and it costs nothing per frame
  because the work happens once, when the file is built. The download prompt offers to
  build it, ticked, and **Elevation map** can rebuild it at any time; the file name says
  what the filter is, so a different kernel can sit beside it. A copy written by an
  earlier build is renamed rather than rebuilt.
- Sunlit crater rims and ridges just past the terminator are drawn whether or not
  **Full-resolution shadows** is on. The grazing pass turned out to cost nothing: 2915 ms
  against 2685 ms for a 512 crop mask, and 8365 against 8272 at 1024, so it is no longer
  tied to that option.
- **Options → Lunar Atlas Defaults** now holds the values that **Reset All** restores, as
  three sliders and five switches instead of a paragraph describing them. The Atlas also
  keeps the settings you left it at, across reopening the dock and across restarting
  N.I.N.A.; only the button moves them, and it leaves the mode, the orientation, the
  overlay layers and the maps you chose alone.
- Fix: the **Glyph style** and **Observatory time zone** dropdowns wrote their entries in
  black, so the text sat invisible on the dark chrome.

## 0.10.2.2 Beta

- Lunar Atlas shows sunlit crater rims and ridges up to about 2° beyond the
  smooth-sphere terminator when **Full-resolution shadows** is enabled. The detailed
  pass uses the elevation map to check which slopes face the Sun and whether intervening
  terrain blocks the light. The detailed shadow mask blends across the geometric
  terminator, and zoomed Photo mode fades in slope lighting across the same boundary.
- Without **Full-resolution shadows**, the terminator edge is now a smooth feather about
  three pixels wide rather than a single half-lit pixel, and that extra sampling is only
  paid for by the pixels close to the edge.
- Repair the plugin description: the opening Night Planner bullet no longer breaks off
  mid-sentence, two lists gain the blank line every other list has, "four styles of
  artwork" replaces "4 types of artwork", and the dock-size paragraph names the plugin in
  full. The write-up is now 7-bit ASCII - plain apostrophes, a plain x - because it is
  the one string that leaves the assembly: out of MSBuild into the manifest, published as
  a release asset and reviewed as a diff in somebody else's repository before N.I.N.A.
  reads it back, and any hop that guesses the encoding wrong turns a curly apostrophe
  into mojibake. PillarIdentityTests now refuses a non-ASCII character in it.

## 0.10.2.1 Beta

- Rename the plugin to **Unphased Nights**. The panel in N.I.N.A.'s Imaging tab, the
  caption above its Options, the plugin list and the store title all read one string, so
  the name changes in every place at once. Saved settings and a saved dock layout carry
  over; the panel keeps the layout key it was first saved under.
- The panel takes its own mark onto the show/hide button N.I.N.A. puts in the Imaging tab header,
  replacing the stock puzzle piece with the shapes the artwork is made of: the round badge outline,
  a full moon drawn as a thin ring with its lit right side, the altitude sweep rising from the lower
  corners through the moon's centre, a jagged horizon with its mirrored reflection, and a star. It is
  a flat vector, so N.I.N.A.'s theme colours it - brighter while the panel is open, dimmed while it is
  hidden. It is not the listing image, which stays a bitmap.
- Rewrite the plugin description: Display, Observatory, and Calculations and Ephemeris,
  as bullets. This text is plain text and markdown only, always shown last on the Options
  page, and is the same text the store page uses. The Options page itself is unchanged.

## 0.10.1.2 Beta

- Performance comparison identifies the Desktop as Ryzen 9 9950X3D + RTX 4090 and
  the MeLE as a Quieter 4C with an Intel N100 and 16 GB of RAM. Imported measurements
  and tested build information remain available.
- Remove the standalone benchmark runner, scripts and packaging assets from this
  release.

## 0.10.1.1 Beta

- Package the original 13 Unphased performance workloads as a separate Windows
  benchmark download. The runner records the installed plugin build and hashes.
- Import MeLE and Desktop results into the Performance comparison table in N.I.N.A.
  Options to compare timing, CPU time and sampled process memory.

## 0.10.1.0 Beta

- The Night Planner and Lunar Atlas controls share a wrapping toolbar with a mode
  selector at the front. Groups collapse independently. The Planner's Glyph style
  selector and Chart Elements presets remain reachable when their groups are closed.
  Untouched groups start collapsed in small docks, and saved choices take precedence.
- Lunar Atlas groups the display mode, map sources, orientation, sliders and toggles
  under Options. Reset All restores Atlas display and colour defaults while keeping
  the selected photo and elevation maps. The default is Invert night on, 20% overlay
  detail and 70% shadow intensity.
- Display Palette contains the Atlas surface, mare, overlay and grid colour pickers
  and their own reset action. N.I.N.A. Options has separate defaults for Night Planner
  and Lunar Atlas. Menus and map choices have more specific tooltips.
- Interactive resize previews reduce repeated chart and map redraws during docking
  and window resizing. Options now describes Lunar Atlas and reports the MeLE Quieter
  4C test configuration and separately measured render, pan and resize benchmarks.
  The plugin icon has a brighter, larger Moon and a yellow altitude curve.

## 0.10.0.0 Beta

- Lunar Atlas keeps its last rendered view while the next preview is prepared. The
  default shadow refinement is limited to 360,000 pixels and reuses cached coverage
  during nearby pans. Full-resolution shadows are available on request from the toolbar.
  Elevation loading uses row buffers, and the dense Robbins layer reuses rendered coverage
  when panning at the same zoom.
- Photo contrast preserves the transparency at the lunar limb. Landings have an
  independent toggle, and hiding the selected site clears the console target.
- Planner requests cancel superseded calculations and use a bounded rolling window and
  night cache. A per-profile observatory time zone sets the planner calendar, chart and
  lunar alerts. It defaults to Windows local time. Atlas date and time controls use UTC.
- The bundled lunar map is reproducible from pinned source archives and the curated
  site table. Windows CI validates the bundle, tests and installer. Atlas tests use
  isolated cache directories and can load explicit fixtures for performance checks.

## 0.9.3.0 Beta (in development, unreleased)

- **Every block on the panel folds away.** All six header clusters — DATE, ZOOM, TIME SCRUB,
  DISPLAY PALETTE, ATLAS COLOURS and LUNAR CONSOLE — and both night-planner blocks, **Overlays**
  and **Chart elements**, now carry a small chevron beside their caption. One click closes the
  block to its caption row: the frame, the name, the status readout and the chevron stay — a
  closed DATE still says how many nights, a closed LUNAR CONSOLE still gives its selenographic
  position to click-copy — and the controls step out. The chevron points down open, right
  closed, and lights up in the theme colour under the mouse. Each block remembers its own
  state in settings.json; a group you have never toggled falls back to a screen-size default,
  expanded at 1080 DIP of height and above, collapsed below — so a laptop opens to the compact
  header by itself. (1080 counts DIP, not pixels: a physically-1080 panel under 125 % scaling
  has 864 DIP of room and counts as low resolution — the cramped case this exists for.)

- **Overlay Details opens at 30 %, not 50 %** — three slider steps up from Off, where the
  labels start doing their job without crowding the disc at full detail.

## 0.9.2.0 Beta

- **A spacing rule for buttons, and the toolbar sliders get a shared home.** Every header button
  now gives its word 5 px of room a side — measured on screen as the comfortable figure; the
  first cut at 10 px read a touch too airy. The room rides on the label as a margin rather than on
  the button as `Padding` — pixel-measuring the live dock proved N.I.N.A.'s theme button template
  ignores `Padding` entirely (3, 8 and 10 px all rendered identical widths), while no template can
  ignore its own content. Concretely: the six modifier buttons (‹ ›, − +, < hr, hr >)
  drop their fixed 48 DIP boxes and share one width, fitted by the reference pair `< hr` /
  `hr >`; the Now/Tonight button sets the action shape and **Fit** — the zoom reset, renamed from
  *Fix* because fit is what it does — follows its width; the palette trio sizes off
  `Enhanced`, and the console Copy button carries the same margin. In the atlas toolbar the **Overlay Details** and
  **Shadow intensity** sliders (plus **Contrast**, when Photo mode opens it) now sit together
  in one framed box wearing the same faint 2 DIP group frame as the header clusters; the
  **Shadows** label reads **Shadow intensity**, and that slider carries a readout to its right -
  the percentage, with **Off** at 0% and **Full** at 100%. For the print release: the printer
  button is planned to sit directly above the console's Copy button, at the same dimensions.

- **The console's status row tidied up.** The cursor readout box is now a fixed 115 DIP —
  measured once from the widest coordinate the format can ever print ("90.00°S 180.00°W")
  plus a 5 DIP buffer — so it stops resizing under the pointer. The four overlay toggles
  moved onto that same status row, starting 5 DIP past the box's right border, and the Copy
  button moved back up to stand beside the PHASE box. A new `docs/atlas-findings.md` logs
  the atlas dataset corrections (SLIM at Shioli crater, 13.3°S, not 2.5°S) and the rebuild
  and layout gotchas found along the way.

## 0.9.1.3 Beta

- **The Moon's human footprint: every landing, crash and impact site.** A new embedded layer —
  66 sites from NASA's NSSDCA anthropogenic-impacts table (cross-checked against LROC's
  featured-site pages) — rides the existing overlay pipeline, in the overlay colour, with the
  same night-side rules as every other label. It covers all six Apollo landings, the Surveyors
  and Rangers, the Soviet Luna programme through Luna 25, SMART-1, LCROSS, GRAIL, Kaguya/Okina,
  Lunar Prospector, LADEE, the Chang'e and Chandrayaan sites (both Vikrams), Beresheet,
  SLIM, Odysseus, Hakuto-R, Blue Ghost and Athena, plus the Apollo S-IVB and LM-ascent impact
  craters. Unlike crater names, sites carry **no zoom floor**: they are named dots on the
  whole-disc view, first in line for the label budget, and clicking one puts it in TARGET with
  its coordinates. One console toggle, **Landings**, switches the layer; turning it off also
  clears a site selection it owned. The six IAU-named "landing station" features that used to
  hide in the crater list at high zoom are folded into the new layer with correct positions.

- **The whole console in one copy.** The cursor readout in the console's status box is
  selectable again (it is a read-only text box like the figures now), and a small **Copy**
  button in the console's control row puts the entire console on the clipboard as one block —
  date and time, the Moon's RA/Dec/Alt/Az, the target, the phase line and the cursor position —
  since dragging a selection across separate boxes is not how text boxes work.

- **A LUNAR CONSOLE sits in the header beside the atlas colour seat.** The readouts that used
  to run along the bottom of the disc moved up: one more group in the same style — red all-caps
  caption, theme-brush frame, status box — with three outlined sub-boxes. **COORDS** shows the
  Moon's RA and Dec plus its altitude and azimuth above your site's horizon; **TARGET** names
  the selected feature with its kind, position and diameter, and prompts "Click atlas to
  select" until you click the disc; **PHASE** gives the lit percentage with the named phase
  (New Moon, Waxing Crescent … Waning Crescent), the age since new moon, the distance from
  Earth and how wide the Moon looks in arcminutes. The console's status box carries the
  cursor's selenographic position — kept after the pointer leaves so you can copy it — and
  since that string is all it ever holds, the box stops just past the text instead of
  stretching the group. The **Grid**, **Night labels** and **Invert night** toggles sit unboxed
  in the console's control row beside the readouts they drive: the atlas toolbar now holds no
  checkbox at all, and the grid choice is remembered across sessions like its two siblings.

- **Console text is selectable, and COORDS reads like a spreadsheet.** Every figure in the
  console — captions, labels, values and the cursor position — is a read-only text box, so
  it can be highlighted, copied with Ctrl+C and pasted anywhere. RA and Alt share one label
  column and Dec and Az the next, each value starting at the same x with the same gap: RA over
  Alt, Dec over Az, values lined up in columns.

- **The header row lines up again, and the status text is red again.** Every group's status box
  now hangs from its own frame's bottom border, so when the console makes the row taller it is
  empty space that grows between a group's buttons and their readout — all six readouts keep one
  shared bottom line, and they are plain status text in the caption red, exactly like the four
  planner groups had before the console joined. **Horizon Up is the atlas default**, so a fresh
  atlas tab shows the Moon turned the way it hangs in your own sky at the profile site and scrub
  time; *Lunar North Up* stays one click away and rotates the disc to the Moon's own rotation
  axis. The console also keeps the same 12 DIP gap from ATLAS COLOURS as every other pair of
  groups.

- **The header now reads as five groups.** Each cluster — DATE, ZOOM, TIME SCRUB, DISPLAY
  PALETTE and ATLAS COLOURS — is surrounded by a thick blue line, and each group's status box
  is trimmed level with its own buttons instead of trailing empty space. The clusters size
  themselves to their content: `Now` and `Fix` carry 5 DIP either side of the word and share
  one width, the palette trio is sized off `Enhanced` (labels now `Default` / `Night` /
  `Enhanced`), and every content row is the same 34 DIP so all five status boxes sit at the
  same height. The time scrub shows `HH:mm` — no seconds or milliseconds on screen — while the
  scrub keeps its full precision internally. Below ~300 DIP of header the frames drop
  out, the same courtesy the colour seat already extends to a very narrow dock.

- **The frames and the night mode now speak N.I.N.A.'s language.** The group frames are no
  longer a fixed blue: they are painted from your N.I.N.A. theme's *Button background* element,
  the same colour the buttons themselves wear. Choosing the Night palette swaps in that
  palette's own alternate — a deep red — and the panel's buttons follow it, so in the night
  scheme the header turns red to match its chart while the status readouts keep their red and
  the lunar disc keeps its colours. The ATLAS COLOURS group now carries the same 12 DIP gap as
  the other four. In the night-vision atlas, the label chips flip to the grammar the shaded
  half always used: a dark red/near-black chip behind pale, reddish-white letters — the exact
  tone the old light chips already showed over the red disc.

## 0.9.1.2 Beta (in development, unreleased)

- The new Lunar Atlas panel draws the Moon as it appears from your observing site at the
  selected time, entirely offline: an Atlas view of named craters, mountains and maria from
  IAU/USGS map data, and a Photo view textured with NASA's pre-rendered Lunar Reconnaissance
  Orbiter mosaic. Scroll to zoom, drag to pan, choose Lunar North Up or Horizon Up, and click
  a feature for its name and coordinates.
- One shadow mask drives both views. The geometric terminator has a narrow antialiased
  edge. Terrain shadows use the NASA elevation map, lunar curvature and the apparent
  size of the Sun. The Shadow slider adjusts both effects together from 0% (an evenly
  lit disc) to 100% in 10% steps. When zoomed, both views refine terrain shadows
  at the visible viewport's resolution and supersample sharp edges.
- Photo uses local slope orientation to brighten sun-facing crater walls and
  darken walls facing away. The Shadow slider fades that lighting together with
  phase and cast shadows. Fully occluded areas render black at 100%.
- One Overlay Details slider controls feature names and outlines in both views, in
  10% steps. A Night labels switch keeps names and
  outlines readable past the terminator.
- Photo view has downloadable NASA map menus with resolutions, sizes, and source links.
  Choose the 16K photo, either full-size 2019 or 2025 TIFF, or the 16 or 64 ppd elevation map.
  Full-size photos and 64 ppd terrain are cached locally as tiles. Installed maps can be
  selected or removed from the same menus.
- Terrain shadow marching is decoupled from the elevation sample density: the 64 ppd map still
  reads heights at full detail while the sun rays advance on a coarser grid, so refined shadows
  with the largest maps render about four times faster. The zoom limit now rises with the
  installed map resolution, up to 48×.
- The 2025 full 16-bit photo is automatically balanced on load to match the 2019 mosaic, fixing
  its washed-out, over-bright look without re-downloading anything. A new Contrast slider in the
  Photo toolbar (50–150% in 5% steps) stretches the photo tones live while you drag; names,
  outlines and terrain shading are unaffected.
- Two labelled colour pickers, **Overlay** and **Grid**, sit in the shared header in the spare
  space beside the DISPLAY PALETTE cluster - styled like the options-page swatches (a solid
  rectangle that opens the colour dialog and always shows the current choice), with a readout
  box repeating both hex values. They appear only on the Lunar Atlas tab, and hide when the
  panel is too narrow to seat them beside the palette rather than costing the disc a header row.
  Default black on the sunlit side; with **Invert night** on (the default) the lunar night side
  draws the complement.
  in the Lunar Atlas toolbar and set the overlay colour (names, outlines, markers) and the grid
  colour, in both views. Both default to black on the sunlit side, and an "Invert night" switch
  (on by default) draws them in the opposite colour past the terminator, so labels and grid stay
  readable on the shaded half. Label backings always oppose the text; choices are saved with
  the plugin settings.
- The bundled IAU/USGS Gazetteer includes 8,971 named features, including small and lettered
  craters. An optional Robbins overlay adds zoom-dependent outlines and click-to-inspect catalog
  IDs for smaller craters in both views. The options page lists the Lunar Atlas data sources.

## 0.9.0.0 Beta

- The custom horizon scrub readout shows the reference object's azimuth, altitude and clearance.
- The Photorealistic glyph style adds artwork for the Sun, Moon, planets and deep-sky object types.
- The Moon's illuminated limb follows the observing site and time. Photorealistic Moon glyphs warm from yellow to orange to red as the Moon approaches the horizon.
- Experimental lunar occultation alerts predict when the Moon covers a displayed planet or star.
- The occultation switch starts off each session and stays in sync between Options and the chart. Find next searches ahead for an event and jumps to its night.
- Optional deep-sky proximity alerts flag close Moon passes for displayed targets with a catalogue size. The clearance from the estimated target edge is adjustable from 1′ to 300′ (5°).
- Up to ten deep-sky targets can be displayed at once. The planet and target sections have All and Reset buttons, and named diffuse targets can use their catalogue object's glyph.
- The Planets group starts with the Moon enabled. The Targets heading shows the number of active slots, and catalogue lookups fall back to the crosshair if they time out or return ambiguous matches.

## 0.8.3.0 Beta

- The date picker keeps the requested date while the chart loads and shows a message when no night is available.
- Background updates respect the latest date and zoom. The planner extends its window at the same calendar distance across daylight-saving changes.
- Planner updates run on the UI thread, and queued callbacks are dropped when N.I.N.A. shuts down.

## 0.8.2.0 Beta

- The repository homepage now links directly to the manual installer.
- Source, tests, build scripts, and artwork have dedicated directories at the repository root. The root solution builds and tests both the plugin and the astronomy core.
- This build loads its featured icon and changelog from their new public locations.

## 0.8.1.0 Beta

- The plugin can start before a N.I.N.A. profile is active and recover when it becomes available.
- Unreadable or invalid global settings fall back to defaults. A failed save keeps the in-memory settings and leaves the existing file in place.
- Nights without astronomical darkness are labelled explicitly in the summary.
- The installer includes the full MPL-2.0 licence. Release packaging checks the archive contents, checksum and source revision.

## 0.8.0.0 Beta

- Clear Horizon is the new plugin artwork. Its crescent Moon sits at the peak of
  the altitude curve above a custom horizon. A simplified Windows icon is
  available in ten sizes for the standalone desktop edition.

- The planner's Overlays box adds independent switches for the seven observable planets
  and for saved targets imported from N.I.N.A.'s Framing Assistant. Targets are saved with
  the active profile. Curve visibility is a session preference.
- The scrub marker offers Basic symbols, Phase discs and Detailed illustrations for the
  Moon and planets. Phase is the default. Mercury and Venus use their illumination at
  the selected hour. Detailed artwork follows the night-vision palette.
- Enabled planet switches show a preview of the selected glyph style beside their names.
- Chart elements independently controls altitude curves, scrub glyphs and scrub names
  for the Sun, Moon, selected planets and selected deep-sky targets. Each rise and set
  label has its own switch. All and None toggle the optional chart layers together.
  Default restores the preset saved in the plugin’s Options.
- The opt-in Custom horizon layer shades below the active N.I.N.A. profile’s horizon,
  projected along a selectable object’s azimuth across the visible time window.
- The night summary identifies sunset and sunrise and shows total astronomical
  darkness and moonless darkness. With a custom horizon, it also shows how much of
  each interval the reference object spends above the obstruction line.
- Enabled Framing Assistant targets show a glyph beside their switch and on the chart's
  scrub line. If Framing Assistant omits the object type, Unphased looks it up in N.I.N.A.'s
  catalog for both new and saved targets. Unmatched coordinates use the crosshair.
- Scrub name labels use their curve's color and dash pattern. Mouse scrubbing follows
  the pointer smoothly. Measure drag shows the latest drawing timings. The buttons
  still step by an hour.
- Descriptive text in Options can be selected and copied.

## Unreleased — round 13: the settings lead the page, and the pillars move to the end

The review asked for three things: the pillars heading above **Options**, **Lunar conditions** renamed **Lunar phases**
and moved first, and **Multi night planning** renamed **Multi night visualization**. Two landed as asked; the first one
turned out to be impossible, and what it revealed changed the layout. Suite stays at **108**. Deployed into the live
plugin folder and launched; the 0.7.0.0 archive is untouched and there is no new tag.

- **N.I.N.A. owns the strip above its "Options" caption.** Capturing the real page showed that the big **Options** heading
  is drawn by the host, not by this plugin — the plugin template render contains no such text — and the only plugin-supplied
  prose above it is the manifest's short description. A plugin cannot place markup there; the only route would be walking
  N.I.N.A.'s visual tree and re-parenting our block, which breaks the moment the host changes its settings page. So the
  block moved the other way: **Observatory location → Display palette → Custom chart colours** now come first under Options,
  then the three perspectives, then About.
- **The manifest line says what the plugin does.** The slogan "Visualise the night. Plan your imaging." was retired and the
  short description is now "Visualise darkness, twilight and moonlight across consecutive nights in a single interactive
  astronomical chart." — 112 of the 256 characters the schema allows. The same sentence used to be repeated at the top of the
  options page; it is no longer on the page at all, and both the slogan and the sentence are on the retired-word list for
  that page, so the page cannot say twice what the header above it already said.
- **Lunar phases leads; the titles were normalised.** Pillar order is now **Lunar phases**, **Astronomical darkness**,
  **Multi-night visualisation**, with the Moon's body reading "Explore the dynamic phases of the Moon along with its
  altitude and illumination." The review wrote "Lunar Phases" and "Multi night visualization"; sentence case and the
  British spelling already used across the plugin were kept, and the wording is pinned by a test that also asserts the order
  on the rendered page. The old titles are retired words.
- **The drawings moved with their names.** `assets/pillars/lunar-conditions.svg` → `lunar-phases.svg` and
  `multi-night-planning.svg` → `multi-night-visualisation.svg`; the geometry is unchanged, stroke for stroke, and still
  compared against the XAML.
- **State of this build.** 108 tests, 0 failures. The page was rendered at 860 DIP (860 × 1225) and looked at, and the
  picture band for the pillars is now cut at the heading's actual position instead of at the top of the page, because the
  block moved. `UnphasedNina.dll` 105,984 B, sha256 `5ED67D03132701BD…`, copied into the live plugin folder; N.I.N.A. was
  restarted and is waiting at its profile dialog, so the load of the new assembly is not yet confirmed on a running host.

## Unreleased — round 12: the three pillars are the front page, and the drawings are ours

The review asked for the plugin's purpose to be the centrepiece rather than a list of features: three pillars —
**Astronomical darkness**, **Lunar conditions**, **Multi-night planning** — each with its own line drawing, its own
sentence and its own italic line, sitting **above the settings** so a first-time visitor learns what the plugin is before
being handed a form. Suite 100 → **108**. Not deployed (N.I.N.A. was running), not packaged, not re-tagged — the live
0.7.0.0 archive is untouched.

- **One identity, three surfaces.** The tagline, the lede, the three titles, the three bodies, the three taglines and the
  three drawings are the same words and the same geometry on the options page, in `Plugin.props` (which is what N.I.N.A.
  shows on its plugin page and in the store listing), in `README.md`, and in `assets/pillars/*.svg`. `PillarIdentityTests`
  fails if any of the four drifts, including a check that the store listing still opens with the tagline and that the
  page's order is lede → pillars → settings.
- **The drawings are drawn, not borrowed.** No icon library, no image file: each is a `Canvas` of 64 × 64 units with
  three or four `Path` strokes — 2-unit stroke, rounded caps and joins, foreground taken from `PrimaryBrush` so it follows
  the theme and the night palette — shown in a 48 × 48 `Viewbox`. A test reads the XAML itself and fails on `<Image>`, on a
  `pack://` URI and on the name of any icon set. The same path data is in the SVGs, compared stroke for stroke.
- **One name per thing.** The palettes are **N.I.N.A. theme**, **Night vision** and **High contrast** in the description,
  the README, the options page buttons and the panel's readout (`palette: N.I.N.A. theme`). The panel's *buttons* stay
  `default` / `night` / `enhanced`, because 86 DIP does not hold the full name; their tooltips lead with the full name and
  say the button is short because the row is narrow. This is a decision, and it is open for a round 13 layout that makes
  the row wide enough to drop it.
- **The settings are called what the panel calls them**: Observatory location with **Apply location** and **Use N.I.N.A.
  profile location**; Display palette; Custom chart colours for **solar altitude**, **lunar altitude** and **horizon**;
  **Restore default colours**. The round-8 names ("Apply site", "Panel night mode", "Sun path") are retired and a test
  fails if one comes back.
- **State of this build.** 108 tests, 0 failures. The page was rendered off-screen at 860 DIP — 860 × 1259 — and looked
  at, and the three drawings were rendered again at 64 DIP on their own and looked at; the drawing check counts 1,241
  painted pixels, which is honest but not generous, so a thinner stroke would trip it. Deploying to the live plugin folder
  is still pending: N.I.N.A. was running and the copy is refused while it is.

## 0.7.0.0 — round 11: one control-group grammar for the header, and the round 10 that led to it

Two layout rounds, landed in **one commit** because the second rewrote the first's file: round 10 un-crowded the header,
round 11 replaced it with a template. Suite 97 → **100**, rendered at 1200 / 900 / 620 DIP and looked at, then deployed
into a running N.I.N.A. and reviewed there. **Not packaged, not re-tagged** — see "State of this build" at the end.

- **Round 10 first: three rows, `reset zoom` between `-` and `+`, buttons that match.** The review said "all controls
  crowded into the left side"; the header became three rows and the palette got a bounding box. That round's lesson is
  the reason round 11 exists: the buttons were given **`MinWidth`**, and a minimum is a floor, not an equaliser — three
  buttons asking for different amounts came out three different widths and looked mis-set by hand.
- **Round 11: the header is now four identical clusters** — DATE, ZOOM, TIME SCRUB, DISPLAY PALETTE — each
  *modifier / central control / modifier*, with its own readout in a thin outlined box directly beneath its own buttons.
  `1 night` sits under the zoom buttons, `off` under the hour buttons, `palette: N.I.N.A.` under the palettes; the long
  scrub sentence is gone, the box just says `off` or `08:00`. The agreed numbers: modifier **48**, central **126**,
  palette trio **86**, height **32**, 4 between buttons, 12 between clusters, status box **26** tall, 1 outline,
  2 corners. Every width is an explicit **`Width`**, never a minimum, so equal buttons are actually equal.
- **The grammar lives in a control, not in copy-paste** (`Features/planner/ControlGroup.cs`). `ControlGroup` is a
  `HeaderedContentControl` — caption, content, status box — and the cluster template is defined once. It is a *container
  control* on purpose: nothing in it touches the buttons inside, because a `Style` on a `Button` replaces N.I.N.A.'s
  implicit template and the button loses its chrome. That rule survived two rounds of temptation.
- **Two WPF findings worth their own paragraph.** (1) An *implicit* `<Style TargetType="ControlGroup">` in the plugin
  dictionary only reaches the visual tree through the resource chain, which exists inside N.I.N.A. and does **not** exist
  when a test or the render smoke pulls the data template out and hosts it alone — so the groups rendered template-less
  and the tests saw zero buttons. The style is keyed and applied explicitly on each group; the same template works both
  ways. (2) The outline around the active palette is a `Border` **around** each palette button (a Border has no chrome
  to lose) and it toggles `BorderBrush`, never `BorderThickness`, so choosing a scheme never shifts anything. For that
  to work the brush must be owned by the style: a local `BorderBrush` attribute outranks a style trigger and outlined all
  three at once. Debugging it took a probe, because the test window had no theme brushes at all, an unresolved
  `{DynamicResource}` in a trigger setter looks exactly like a trigger that never fired — the wiring host now seeds the
  same stand-in brushes the render smoke uses.
- **Narrow docks wrap, they do not squeeze.** The four clusters ask for about 1140 DIP in a row, so they sit in a
  `WrapPanel`: at 900 the palette drops to a second line, at 620 the header is 2×2 and nothing is clipped. A test counts
  the wrap rather than trusting the picture.
- **The render smoke grew.** Three widths instead of two, and its stand-in `ButtonForegroundBrush` is now dark: the host
  has no N.I.N.A. button chrome, WPF paints light-grey boxes, and light text on light grey made the labels unreadable in
  the pictures. The previews show the layout, not the live colours.

**State of this build.** Rounds 10 and 11 are **deployed and reviewed**, not released: the plugin folder now holds a
**Release** build — `UnphasedNina.dll` **87,040 B** (SHA256 `5FE7E49D…`), `UnphasedCore.dll` **24,064 B** (`8E4EA47A…`) —
loaded by a running N.I.N.A. (PID 25416) whose module list names both files out of the plugin folder, with the usual
1,153-byte banner-only log. The published `v0.7.0.0` archive is untouched and its checksum
`7da5fd24…` still describes the code as it was at `235205f` — **it no longer matches `main`**, which is why the
catalogue entry stays parked and nothing was re-tagged.

Next: the plugin's own page — the three pillars as the centrepiece, three purpose-drawn vector icons, and the agreed
copy — across the options page, the README and future documentation.


## 0.7.0.0 — round 9: buttons with a size of their own, and a wheel that scrolls

The two round-8 loose ends, plus the move. Suite 92 → 97, and the panel was rendered in-process and
looked at again (crops at 620 DIP, plus a busy-state render).

- **The panel buttons are fixed size, with the symbol inside** (`unphased-nina-plugin`, this round).
  Round 8 agreed "min height 30, semibold 14, tooltip on everything" and the review came back with
  "symbols < > + - used as the size of the button instead of design we agreed": the symbol buttons
  only carried `Padding`, so the glyph decided how big the button was. They now carry `MinHeight`
  30 and `MinWidth` 40 (44 where the word is longer) and a centred 14-DIP semibold glyph. **No
  `Style` on any of them**: a `Style` on a `Button` replaces N.I.N.A.'s implicit template and the
  button loses its chrome — the size has to come from attributes. The new panel test walks every
  button in the real template and fails on `ActualHeight`, not on the attribute, because an
  attribute the chrome then ignores is exactly the failure that was seen.
- **The wheel scrolls the panel; Shift + wheel scrubs the chart** (same commit). The chart used to
  take every wheel message, and it is the tallest thing in the panel, so the page could not be
  scrolled with the pointer over it and a wheel aimed at scrolling silently moved the hour marker.
  Bare wheel messages are now left unhandled so they keep bubbling to N.I.N.A.'s scroll viewer. The
  modifier rule lives in `NightChartControl.TakeWheelScrub`, which takes the modifier keys as a
  value — `Keyboard.Modifiers` reads the live keyboard and a test cannot hold Shift down for it.
- **Whether "computing..." is ever actually visible, measured.** Rendered on purpose while
  `Planner.Busy` was up, so the readout is confirmed to draw next to the status line; the honest
  answer is that paging sideways past the edge (31 nights → 41) holds `Busy` for **46 ms** on this
  machine, and the cold first window for **186 ms**. Paging is a blink; the readout is for the first
  open and for slow machines, not for the arrow keys.
- **Every source file now opens with the licence notice it already claims.** The plugin has said MPL-2.0 since
  0.6.1.0 — in the manifest, in `Plugin.props`, in LICENSE.txt — but MPL states that notice per file, and no source
  file carried it. 39 `.cs`/`.xaml` files (everything outside `obj`/`bin`/`artifacts`/`TestResults`/`.vs`/`vendor`)
  now open with the licence's own two-line Exhibit A wording, the same two lines N.I.N.A. puts on every one of its
  sources, so nothing is invented and the plugin reads like the codebase it sits inside; XAML takes it as a comment
  above the root element. `LicenceHeaderTests` walks the tree and fails on any file that arrives without it, insists
  the walk found at least 38 files (a walk that quietly finds nothing would otherwise pass), and keeps
  `build/vendor/` out of the walk — unmodified third-party code carrying its own licence.

**State of this build.** Packaged and published as a GitHub release: tag `v0.7.0.0`, `Build-Release.ps1 -Channel Beta`,
`UnphasedNina.0.7.0.0.zip` (154,585 bytes) whose SHA256 `7da5fd2421f93b54d540a7460a8e6eb43bbf2258b6b456be2bb5186e602c0d1f`
was re-checked by downloading the asset back out of the release. Install by unzipping it into
`%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Night Planner\`; there is no N.I.N.A. listing yet.

**Not in the plugin catalogue, deliberately.** The catalogue manifest is written and passes the catalogue's own
validation (schema, plus its own re-hash of the hosted archive — 482 of 482 manifests valid with this one added, landing
in the Beta index), and is kept at `catalogue/manifest.0.7.0.0.json`. It is not submitted because being listed means a
pull request into N.I.N.A.'s manifest repository, reviewed and merged by a maintainer, once per version — and there are
UI refinements and a next phase still wanted before asking strangers to install this. Nothing depends on the catalogue:
it holds JSON, never code, and the archive always comes from this repository.

Next: the remaining UI items from the visual rounds (the moon glyph crowding its chip in the night palette, the calendar
at other panel widths), then the next phase.

## 0.7.0.0 — a calendar, a taller chart, three palettes, and no Refresh button

Round 8, straight from the 0.6.2.0 visual review. Seven commits, one per item, suite green after
each (57 → 92 tests). Everything here has been rendered in-process and looked at; **none of it has
been looked at inside a running N.I.N.A. yet**, which is the first thing to do before shipping.

- **The arrow keys work from anywhere in the panel** (`851b735`). The chart used to handle them in
  `OnKeyDown`, a bubbling event, so they only worked while the chart itself held keyboard focus —
  which only a click on the chart gave it — and Up/Down were not handled at all, so WPF's
  directional navigation walked focus into the night list, which then spent Left/Right on its own
  selection. A `PreviewKeyDown` handler on the panel root sees every key aimed at anything inside
  the panel before any child does, and consuming it there also stops the focus walk. Text fields
  keep their keys, because the caret owns Left/Right/Up/Down.
- **The options page stops writing half-typed sites** (`f970fdf`). The two lat/lon boxes used to
  write straight into the stored pair, so a half-entered pair sat in the settings while
  `EffectiveSite()` quietly carried on using the profile — no message, and no way to see which box
  was wrong. They now edit drafts behind an **Apply/Reset** pair, arrive pre-filled with whatever is
  in effect, keep Apply disabled until the pair is usable, and clamp an impossible pair to what a
  sphere holds and say so. N.I.N.A.'s own `UnitTextBox` carries the degree unit (it needs an explicit
  width: its template sizes itself to its content). The three hex boxes and their separate Pick
  buttons collapse into one button whose content **is the swatch**, with the exact value in the
  tooltip.
- **The plugin shows its own icon** (`4120ea7`). `FeaturedImageURL` now points at
  `assets/unphased-256.png`, and one property covers both places the review pointed at: N.I.N.A.
  draws it at 25 px in the plugin list and 150 px on the plugin's settings page, read off the DLL
  rather than from `manifest.json`.
- **A calendar replaces the night list** (`3a35bcf`). A list is a poor way to answer "what is the
  sky doing on the 3rd", and the rows were spending height the chart needed. The header carries a
  stock WPF `DatePicker` — the same control the target-planning and night-summary plugins use, so
  N.I.N.A. themes it for free — and the figures that used to be read off a row now sit in **three
  chips** under the caption: which night, how long it is dark, and where the Moon is. Those chips
  describe the highlighted night, not the span the chart is zoomed into, which meant filtering the
  payload's samples to `NightStart..NightEnd`: a payload's samples cover the whole noon-to-noon
  frame.
- **The chart is 320 DIP tall and reads altitudes off both edges** (`6394dd3`). It had been asking
  for 260 DIP while its own canvas is 320 units tall, so every altitude arrived squashed to 0.81 of
  what it claimed and the three twilight depths had to share the last quarter of the panel. Rules
  now step every 15° across the whole window, with numbers every 30° plus each twilight depth,
  printed on **both** edges from one shared plan, so the two sides can never disagree. A number that
  cannot be given its own room is dropped rather than pushed into its neighbour — which is why at
  the panel's shortest height the ladder shows 90° and 60° and nothing below.
- **Three palettes instead of a night switch** (`20fbffd`). One switch could only be on or off, and
  on meant the red of N.I.N.A.'s own night mode, so there was no way to be high-contrast without
  borrowing a look someone might not want. The chart now offers **Default** (the user's N.I.N.A.
  theme), **Night** (the red set, panel included) and **Enhanced** — a navy set whose sun, moon and
  horizon are separated by hue rather than brightness, which is what a red-green viewer needs:
  measured contrast against the plot is sun 10.31:1, moon 11.05:1, horizon 9.27:1, ink 16.82:1. The
  three buttons sit in the panel header with a small readout beside them, and Enhanced is chart-only
  on purpose: the panel keeps the user's own N.I.N.A. chrome.
  **The night-mode flag in an old settings file is read once and then written out of the file**, so
  a panel that used to come up red at every launch now comes up as the theme and stays as you left
  it. The palette choice itself is deliberately not remembered between runs.
- **The window of nights grows by itself, and Refresh is gone** (`ccc93a6`). The panel opens
  holding twenty nights ahead and ten behind, and as the calendar comes within two nights of either
  end it asks for **ten more** on that side on a background thread — calculating only the nights
  beyond what it already holds, because the nights it has are kept. A date far outside the window
  re-anchors the window on the night that was picked instead of paging twenty times to reach it.
  That left the Refresh button with nothing to do, so it and its command are gone; a small
  "computing..." readout on the status line says what the panel is doing while it waits.

**Suite now 92 passing.** The new coverage is a fixture that drives the real calculator on the
planner's own background path — window shape, growing at both edges, the nights being reused rather
than recomputed (asserted by object identity), and re-anchoring — plus a deterministic WPF host so
panels can be built in more than one fixture, and a drawing-inspection test that reaches `OnRender`
from a test-local subclass, because WPF has no way to ask a control what it drew.

**Still rough, and unproven:**
- **Not yet applied: the agreed button design.** The plan asked for buttons with a minimum height of 30 DIP, a width
  around 34–44 DIP, 14 DIP semibold text and word labels. The `<` `>` (night) and `-` `+` (zoom) buttons only set a
  padding, so the symbol itself decides how big the button is. Left for the next revision.
- The in-process PNGs are still the only rendered evidence: they are built without N.I.N.A.'s theme dictionaries, so
  in them the button labels are barely visible and the `DatePicker` shows its light stock chrome — they prove
  geometry, not the live theme.
- The `DatePicker` is stock: night mode does not restyle it, and its drop-down keeps N.I.N.A.'s own
  look. The Xceed control N.I.N.A's own calendar uses was rejected — it drags in a licensed
  dependency for one field.
- Whether the "computing..." readout appears is pinned at the markup level (its style triggers on
  the same flag the compute path sets) and by the flag's announcements; seeing it blink in the live
  panel has not been done.
- The test suite writes the plugin's **live** settings file when it exercises the options page, so
  re-check any picked colours and the site override before starting the app after a test run.
- 0.7.0.0 is the build deployed in N.I.N.A.'s plugin folder, but `Build-Release.ps1` has not been
  run for this version and there are still no hosted screenshots, so the store listing keeps the
  image URL only.

## 0.6.2.0 — the listing text, the release archive, and what the catalogue actually checks

Nothing about the chart changed. This round was about being publishable, and it turned up that most
of the metadata N.I.N.A. uses for a store listing was still the template's.

- **Where the listing text comes from.** N.I.N.A. reads a plugin's identity off the assembly:
  `AssemblyTitle` → name, `AssemblyCompany` → author, **`AssemblyFileVersion`** → version,
  `AssemblyDescription` → the one-line description, and `[AssemblyMetadata]` entries for licence,
  homepage, repository, changelog, tags and long description (`PluginBase.cs`). NuGet's
  `<Authors>`/`<Copyright>` are never read. So `Plugin.props` now carries real values: the stale
  `RepositoryUrl` (`github.com/zakky2k/unphased`, a repository that does not exist) is now
  `github.com/zakky2k/AstroScripts`, `ChangelogUrl` points at this file's raw URL (checked: HTTP
  200), nine tags, a one-sentence description and a multi-paragraph long description — which matters
  more than it looks, because the store page renders the long description and **never renders a
  README**. Screenshot and featured-image URLs are deliberately left empty: there are no hosted
  screenshots yet and a made-up URL would only 404 in the listing.
- **The release path has now been run for the first time.** `Build-Release.ps1 -Tag v0.6.1.0
  -Repository zakky2k/AstroScripts -Channel Beta` built Release, ran the suite, and wrote
  `artifacts/release/UnphasedNina.0.6.1.0.zip` (UnphasedNina.dll, UnphasedCore.dll, astronomy.dll,
  LICENSE.txt, the .pdb) plus a manifest with `Type: ARCHIVE`, a SHA256 checksum and the beta
  channel; `Verify-ReleaseArtifacts.ps1` then re-checked the checksum, the URL and that the version
  matches the tag. Previously this folder had never existed, and without `-Repository`/`-Tag` the
  packaging quietly emits `https://example.invalid/releases/...`, which the catalogue CI would
  reject.
- **A hole in the repository, found by trying to publish it**: the whole of `UnphasedNina/build/` —
  `Plugin.targets` (which is what `StagePlugin`/`DeployPlugin`/`PackagePlugin` live in), the
  packaging and verification scripts, and `build/vendor/` with the schema and `CreateManifest.ps1` —
  was **never committed**, because the parent repository's `.gitignore` ignores `build/` for web
  tooling and that pattern matches at any depth. The release path above only worked because those
  files exist on this machine; a fresh clone could not have built or packaged the plugin at all.
  `git ls-files` shows zero tracked files under that folder; the ignore now carves out
  `nina-plugin/UnphasedNina/build/` specifically and the tooling is committed.
- **Two facts about that CI worth knowing before submitting**: the catalogue is
  `isbeorn/nina.plugin.manifests`, JSON only (the binaries stay here), and its validator
  **downloads `Installer.URL` and re-hashes the bytes**. So the GitHub release has to exist, and be
  byte-identical afterwards, before the manifest PR goes in. Submission layout for this plugin:
  `manifests/U/Unphased Night Planner/3.2.0.9001/0.6.2.0/manifest.json`.
- **New tests (suite now 57 passing).** `PluginPublishingTests` builds the store manifest out of the
  built assembly and validates it against the schema N.I.N.A. itself uses — the same
  `PluginManifest.Schema` that decides whether a plugin appears in the list at all — using the
  schema file vendored unmodified under `build/vendor/`. It also fails on text that breaks the
  limits (name ≤ 50, short description ≤ 256, long description ≤ 10 000, ≤ 20 tags of ≤ 30
  characters), on anything still saying "A NINA plugin.", and on a changelog URL that is not this
  repository's. `TeardownReleasesTheSettingsSingletonSoReloadingThePluginStartsFresh` covers the
  unload case that the settings singleton makes possible: after `Teardown` the singleton is gone, a
  reload against a different profile service gets a live object of its own, and the disposed one no
  longer listens to the old service.
- **`THIRD-PARTY-NOTICES.txt`** now sits next to LICENSE.txt and ships in the archive, because
  `astronomy.dll` is redistributed: Astronomy Engine 2.1.19 by Don Cross, MIT, read off the
  package's own `.nuspec` rather than assumed. The README was still the plugin template's and
  described a NINA 3.3/.NET 10 plugin, which this is not; it now describes the real install folder,
  the real requirements, the release flow and the disclosure the catalogue asks for (AI-assisted
  development, named human maintainer).
- **The single-night axis question, answered with pictures rather than an opinion.** One night,
  Prague, 24 Nov 2026, rendered twice at 760×300: noon→noon as it ships, and sunset (16:02) →
  sunrise (07:37, 935 minutes). The night-anchored version fills the width with the part that
  matters and the curves come out right from the same samples — but it is **not** just a different
  anchor: the clock row is hard-coded to noon (`NightChartControl.cs:198`,
  `$"{(12 + min / 60) % 24:00}:00"`) and the gridlines step from the frame start rather than
  snapping to whole hours, so the second frame's labels claim 12:00 at what is really 16:02. The
  series themselves are fine because `XAt` works off `Payload.FrameNoon`, which is `init`-only, so
  the experiment needed a copy of the payload. No shipping axis behaviour was changed; the
  experiment fixture was temporary and is gone. **Decision, after looking at both frames: keep
  noon → noon** — the one-night panel stays consistent with the multi-night frames and with the
  scrub convention. If this is ever revisited, the label/gridline/scrub work above is the price.
- 0.6.1.0, as deployed, started cleanly: two launches today produced log files with **no ERROR
  lines** at all. The colour fix is now **confirmed by the user** ("the color picker is working"), so what
  remains is presentation only — the swatch is decorative and the hex box is doing too much work.

- **0.6.2.0 is deployed** (six files now, `THIRD-PARTY-NOTICES.txt` among them, every one SHA256-identical to the
  staging folder; `ProductVersion 0.6.2.0+8cdcce1`). N.I.N.A. was restarted against it and wrote no log file, which is
  the quietest signature available — and worth knowing, because **N.I.N.A. does not log a successful plug-in load at the
  default log level**: healthy sessions leave a 1,153-byte file with only the version banner and one `NINALogWatcher`
  warning, while the 0.6.0.0 crash left the `TargetParameterCountException` line and the abandoned 3.3-targeted builds
  left `Failed to load plugin … version 1.0.0.0 / requires a minimum version of 3.3.0.1060`. "No news" is the good
  news; a human still has to see the panel.
- Still rough: the catalogue submission itself (no GitHub release, no manifest PR) and therefore no
real `Installer.URL`; per-file MPL-2.0 headers are missing from the plugin's own sources; the suite still writes the live settings
file; NUnit warns that the marshalling fixture's `Timeout` attribute is obsolete (it wants
`CancelAfter`); and no hosted screenshots exist for the listing. The visual round on 0.6.2.0 has now happened and its
findings are planned out rather than left vague — the two real defects it turned up are that **Up/Down arrows move
keyboard focus out of the chart into the night list and Left/Right then stop working** (the chart's `OnKeyDown` has no
Up/Down case, so WPF's directional navigation takes over, and nothing sets `IsTabStop`, so Tab cannot get back — the
chart recovers only by clicking it), and that **paging past the edge of the computed window silently snaps the selection
back to the middle** instead of computing more nights, which a test currently pins. Both are fixed in the round-8 plan in
`HANDOFF.md`, together with the button sizing, the two-sided altitude labels and the Options-page rough edges.
- **The plugin icon is now set** (item 1.b of that review, settled before any of the other round-8 work): the desktop
  icon's 256 px frame, re-encoded as `assets/unphased-256.png` (256×256, transparent corners) and referenced from the
  `FeaturedImageURL` assembly metadata, which is the one value N.I.N.A. draws both in the plugin list (25 px) and on the
  plugin's settings page (150 px) — it replaces the default jigsaw in both places. It ships in the DLL, so it becomes
  visible on the **next deploy**, not the deployed 0.6.2.0. Two honest caveats: the URL points into this repository and
  must stay there, and N.I.N.A. shows a blank rather than the jigsaw if the image ever goes missing. Panel screenshots
  for the store page are still not hosted, so `ScreenshotURL`/`AltScreenshotURL` remain empty.

## 0.6.1.0 — 0.6.0.0 crashed N.I.N.A. on start-up, and this is the fix

- **0.6.0.0 would not start.** On launch N.I.N.A. offered the "unhandled exception, should it
  recover" dialog, and after recovering the options page was there but the panel had no
  chart. The log held one useful line: `System.Reflection.TargetParameterCountException:
  Parameter count mismatch`, raised inside `System.Windows.Threading.ExceptionWrapper` with
  **no plugin frame anywhere in the stack**, which is why it looked like an application fault
  rather than a plugin one.
- The cause was the bounded dispatch added in 0.6.0.0. Asking `Dispatcher.Invoke` for both a
  return value and a timeout routes the call through reflection with an argument list, and a
  delegate that takes no arguments comes back as `TargetParameterCountException` — thrown on
  the interface thread, inside whatever was pumping at the time. The repair is
  `ui.Invoke(action)` with nothing else: WPF has **no** `Invoke(Action, priority)` overload, so
  writing `ui.Invoke(action, DispatcherPriority.Normal)` re-binds the same call to
  `Invoke(Delegate, priority, params object[])` — it looked plain, compiled, and crashed the
  test host with the identical exception. Guarding against a dispatcher that has stopped
  processing is now a check up front rather than a deadline, so a settings change arriving
  while N.I.N.A. closes still cannot hang it.
- `PlannerThreadMarshallingTests` reproduces the shape of the failure: a colour change from a
  worker thread onto a dispatcher running its real message loop. Against the 0.6.0.0 call it
  fails with that same `TargetParameterCountException`; against this build the announcement
  arrives on the interface thread. Suite: **52 passing**.
- Two rules the harness taught, both of which cost a hung test run before being written down:
  the test process may hold exactly **one** `System.Windows.Application`, and `CompositionTests`
  owns it; and a hand-pushed `DispatcherFrame` pushes at Normal, so an exit item queued below
  that floor leaves the frame waiting for ever.
- Sharpened from 0.6.0.0: the suite does use the same path the live application uses,
  `%LOCALAPPDATA%\NINA\PluginSettings\<id>\settings.json`, so treat a suite run as something
  that can touch picked colours — the tests that change colours do reset them, and in these
  runs the live file kept its earlier stamp and empty colours, so re-pick a colour after a
  suite run rather than trusting it survived.

Still rough: the marshalling fixture ends on a five-second watchdog, which is where most of the
suite's wall time now goes; the single settings object is still one the plugin creates itself,
so unloading the plugin without `Teardown` leaving the old instance behind has not been
exercised inside a running application; the colour and `-` button fixes are proven by tests and
by the rendered frames, but not yet by eye in the panel. And the "is it loaded" check I can run
from here is weak — a running N.I.N.A. with no log file and no `Unphased*` entry in its module
list is what the previous launch looked like, so the confirmation that matters is the panel
actually drawing a chart.

## 0.6.0.0 — picked colours arrive, the minus button works, and nothing lies on the floor

- **A colour picked on the options page now repaints the chart, without an Apply button.**
  The wiring was live all along; there were two settings objects. N.I.N.A. composes a
  plugin's manifest at `PluginLoader.cs:356` and its dockable panels separately at `:464`,
  and `GetContainer` (`:491`) builds a **new** `CompositionContainer` for each call — so
  `[PartCreationPolicy(Shared)]` gave the options page one `PluginSettings` and the panel
  another. Both write the same `settings.json`, and the panel's copy (all three colours
  empty) was written last, which is why the file read
  `{"sunColor":"","moonColor":"","horizonColor":""}` seconds after a pick. The plugin now
  asks for the object itself through `PluginSettings.For`, so the manifest and the panel
  hold the same instance. Side effect, for the better: the night-mode checkbox on the
  options page reaches the panel too, which it never did before.
- **The `-` button un-greys.** A WPF button's enabled state is the AND of its own
  `IsEnabled` and its command's `CanExecute`, so the binding added in 0.5.0.0 was still
  being overridden by the command's predicate, and a dockable pane does not reliably
  re-query commands anyway. The zoom commands now always allow execution, the binding is
  the only thing that greys a button, and clicking past an end of the range is a no-op
  rather than a refusal.
- **The sun and moon tracks stop at the bottom of the chart.** The data was already cut —
  the polyline is split into runs where a track leaves the window — but the renderer began a
  new figure only at the very first point of the whole string, so the pen joined the runs
  with a straight line across every gap. On a one-night Prague frame that was **518 pixels**
  of sun colour hugging the bottom edge, which reads as the sun sitting on the floor for
  hours. Each run is now its own figure; re-rendered frames measure 0–2 pixels of track
  colour along the bottom edge.
- A settings change or a finished calculation that reaches the panel while N.I.N.A. is
  closing can no longer hang the application: the dispatch onto the interface thread has a
  two-second deadline and falls back to the calling thread instead of waiting on a
  dispatcher that will never run again. (Kept as history: the deadline was the right idea and
  the way it was asked for crashed the application — see 0.6.1.0.)

Still rough: the single settings object is one the plugin creates itself, so unloading the
plugin without calling `Teardown` would leave the old instance behind — reload has not been
exercised inside the running application; the colour fix is proven by the file and by tests,
but its effect on the live panel has to be confirmed by eye; the test suite still writes the
real plugin options file, so running it clears any colours picked in the live app; scrubbing
to the hour of a moonrise or moonset puts the phase glyph on top of that chip; N.I.N.A.'s own
button bodies keep the application's colours in night mode; a week on a narrow panel drops
roughly every other horizon label; a single-night frame is anchored at local noon; the mouse
wheel over the chart steals panel scrolling.

## 0.5.0.0 — colours you can set, and a night mode that stays in the panel

- The **horizon is green** by default. Its old colour came from the theme's own red, which
  put it on top of the red moon track and made it read as one more curve. Night mode keeps
  a red horizon, because there everything else is red too.
- The moon's phase is written **once**, on the scrub line. The static glyph and the
  `NN% moon at NN°` chip that used to sit at the highest point of the moon's track are
  gone; the phase now reads in the scrub line's own readout
  (`13:00  sun +20°  moon +5°  23% moon`) and the glyph on the marker is larger. Where the
  moon's phase matters is the hour being looked at, not one hour chosen by the ephemeris.
- **Zoom buttons know their own limits.** The enabled state comes from the view model
  rather than from the commands: in a dockable pane nothing re-queried the `-` button after
  `+` had been clicked, so it stayed greyed and the frame could only ever grow.
- **The window is deeper ahead than behind** — 10 nights back, 20 forward, where it was 10
  either side. Planning looks forward, and a week-long frame picked near the old end of the
  window had nothing left to stitch from, which showed up as blank space on the right.
- The **options page has colour pickers** for the sun path, the moon path and the horizon.
  Each row shows a swatch of what the chart actually paints right now (a picked colour, or
  what the current scheme resolves to), a hex field that can be typed exactly, and `Pick`
  for the colour dialog. An empty field means follow the palette. **Reset colours to
  defaults** clears all three: sun and moon go back to the live N.I.N.A. theme brushes, the
  horizon back to green. The picked values are stored with the other plugin options.
- The panel has a **night button** (`night: off` / `night: on`, the same setting as the
  checkbox in the options). It puts the values of N.I.N.A.'s own red "Dark" scheme into the
  panel's resource dictionary, and WPF stops its colour lookup there — so the panel, its
  text and the chart go night-red while every other tab keeps the user's palette. The
  app-wide version of this is still N.I.N.A.'s own eye button in the title bar.

Still rough: the colour dialog has never been opened inside the running app (it is a WinForms
`ColorDialog`, the only thing in the plugin that needs WinForms); scrubbing to the hour of a moonrise or moonset
puts the phase glyph on top of that chip; the plugin can recolour what it draws, but not N.I.N.A.'s own button
style —
those styles bound the palette when the application started, so the button bodies keep the
app's colours and only their labels follow the night scheme; the chart keeps its own reds
in night mode rather than the theme's darker ones, because they were reviewed for
legibility; the test suite writes the real plugin options file, so running it clears any
colours picked in the live app; a week on a narrow panel still drops roughly every other
horizon label; a single-night frame is anchored at local noon; the mouse wheel over the
chart still steals panel scrolling.

## 0.4.0.0 — a floor under the sky, and a week in one frame

- The altitude window runs **+90° down to −24°**. The −90 floor was never asked for and
  bought nothing: nothing on the chart happens below about −30°, and it squeezed the
  twilight bands and the sun's winter dip into the bottom tenth of the panel. −24° keeps
  the three twilight lines (−6 / −12 / −18°) far enough apart to label at panel height
  and clear of the clock row. The zenith is unchanged, so a high summer moon still
  lands where it belongs.
- **Zoom, from one night to a week.** `-` / `+` in the header, with the frame written
  between them. A wider frame is built in the plugin by stitching consecutive nights of
  the computed window into one payload (`NightFrame.For`): each slice is cut at its *own*
  local noon, so daylight saving transitions fall where they belong, and a duplicated
  moonrise/moonset at a seam is dropped. If a night dropped out of the window entirely
  (polar day or night), the stitch stops rather than bridging the hole. The clock grid
  thins as the frame widens — 4 h, then 8 h, then 12 h — or the times merge into a band.
- **Nothing draws past the edge of the frame.** The sun and moon curves are cut at both
  ends at the interpolated crossing, and twilight shading is clamped to the canvas.
  Before this a one-night chart drew 48 hours of curve and colour off the right-hand end
  of the panel, because WPF does not clip what `OnRender` paints.
- Every night in a zoomed frame gets its **own sunset / sunrise labels**, read off the
  plotted curve where it crosses the horizon rather than from the selected night's pair,
  so a label never sits where no curve crosses.
- The scrub marker's moon dot is the **same phase glyph** the peak of the night carries,
  so dragging across the chart also shows what the moon looked like at that hour. It
  sits on a small dark disc so it stays readable when a label is underneath it, and is
  left off entirely when the moon is below the plotted window — the readout still names
  its altitude.
- **Labels step around each other.** A chip that would land on one already drawn is left
  out, clock labels never slide off their own gridline, and the degrees column keeps its
  corner of the panel.

Still rough: a week on a narrow panel drops roughly every other horizon label — legible,
but less informative than zooming in; rows near the end of the computed window have
fewer nights after them, so their zoomed frame is blank on the right; a single-night
frame is anchored at local noon, so daylight occupies both ends of the panel (worth
comparing with how the desktop planner anchors its one-night view); the mouse wheel over
the chart still steals panel scrolling; zoom is covered by automated tests but has not
yet been driven by hand in the running app.

## 0.3.0.0 — the whole sky back, and a scrub marker

- The altitude window is **±90° again**. The +80 / -32 window introduced in 0.2.0.0
  made the twilight bands roomier, but it cut high moons out of the chart and pressed
  the deep half of the night against the bottom edge. The degree labels are close
  together as a result; what keeps them readable is the chips and the walk that pushes
  a crowded label down, not a shortened axis.
- The sun and moon curves now **stop where they leave the chart** instead of running
  flat along the bottom edge. A curve that goes out and comes back is drawn as separate
  runs, joined at the edge at the interpolated crossing point — a flat line along an
  edge looked like a feature of the sky.
- `sunset` / `sunrise` labels hang **under** the horizon, mirroring `moonrise` /
  `moonset` above it, so the two sets of words no longer compete for the same pixels.
- The fixed vertical marker lines are **gone** (the sunset/sunrise solids and the
  moonrise/moonset dashes). They were the verticals that looked meaningful but were not.
- In their place, an **hour-by-hour scrub marker**: click or drag on the chart, scroll
  the wheel over it, press ← / → (or Home / End, Escape to clear), or use the new
  `< hr` `hr >` `off` buttons in the header. It snaps to whole hours and prints the clock
  time with the real sun and moon altitudes at that instant, plus a dot on each curve.
  Stepping can never walk it off the panel, and it stays put when you change night, so
  the same clock hour can be compared across nights.

Still rough: the scrub input itself (drag, wheel, arrow keys) is not covered by the
automated tests — only the snapping, clamping and the readout are — and the readout chip
can land on top of the right-hand degree labels when the marker is near the right edge.

## 0.2.0.0 — chart readability pass

Nothing new is computed; the chart is made legible at panel size.

- Chart text a couple of points larger (labels 10, markers 11, illumination readout 12,
  tip 13) and the moon phase glyph 50 % bigger.
- Every label is now a chip: a tight rounded box with near-black backing and a hairline
  edge in the label's own colour, so words stay readable over the bright daylight band.
- `moonrise` / `moonset` are labelled at the horizon, where the moon actually crosses it.
- The 0° horizon gets its own heavier, brighter line, and each altitude line
  (0 / -6 / -12 / -18°) carries its degrees on the right, never stacked on each other.
- Twilight shading merged into one rectangle per stretch of band instead of one per
  sample: the faint vertical seams that read as meaningless lines across the daylight
  parts are gone. Hour gridlines every 4 hours rather than every 2.
- Altitude window narrowed from ±90° to +80 / -32: empty sky used to occupy two thirds
  of the panel, which is what squeezed the twilight bands and their labels together.
  (Reverted in 0.3.0.0: it also cut off high moons and flattened the deep night.)

## 0.1.0.0 — very early beta

First build that runs inside N.I.N.A.: a dockable **Unphased Night Planner** panel
(Image page → the puzzle-piece button in the Info bar) drawing the selected night
from N.I.N.A.'s own astronomy.

- Dockable panel with a Tonight / step-by-one-night header, a window of nights below
  the chart, and the selected row kept in sync with what the chart shows.
- Hand-drawn chart: sun altitude curve, moon track across the whole frame, the
  standard 0 / -6 / -12 / -18° twilight bands painted as background colour,
  labelled sunset/sunrise and moonrise/moonset, and a moon phase glyph — lit limb
  plus terminator, mirrored for the observer's hemisphere — at the moon's highest
  point of that night, labelled with its illumination.
- The time scale adapts to the panel: two nights side by side while they stay
  legible, otherwise one noon-to-noon night stretched to the full width.
- The astronomy is a C# port (`UnphasedCore`), checked against the web planner's
  Prague / summer / Sydney fixtures.
