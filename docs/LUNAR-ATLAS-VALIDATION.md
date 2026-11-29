# Lunar Atlas validation

The atlas uses Astronomy Engine 2.1.19 and the NASA CGI Moon Kit maps. The renderer
projects a perspective sphere, with east longitude increasing to the right in Lunar
North Up. It lights the color map with the Sun direction in the Moon's body-fixed
frame at the light-time-adjusted instant. Horizon Up projects the observer's
geometric zenith onto the disk and eases toward lunar north within half a degree
of the zenith or nadir. It uses the profile elevation with the profile coordinates.
A plugin location override uses sea level because the override has no elevation field.

## JPL Horizons comparison

The reference is the Horizons observer table for target `301`, center `coord@399`,
DE441, lunar frame MOON_ME, airless apparent azimuth and elevation, and quantities
`4,10,14,15,16,17`. Coordinates are east longitude, latitude and elevation in km.

- Prague at 14.4378°, 50.0755°, 0.250 km.
- Sydney at 151.2093°, −33.8688°, 0.050 km.

All four instants were checked at both sites. The table gives the absolute maxima
across the two sites at each instant. Illumination is in percentage points. Each
position angle is east of true-of-date celestial north, and the zenith reference
was derived from the Horizons airless azimuth and elevation.

| UTC in January 2026 | View | Illumination | Sub-observer longitude / latitude | Sub-solar longitude / latitude | Bright-limb PA | Lunar pole PA | Zenith PA |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 19, 18:00 | Thin crescent | 0.0010 | 0.0012° / 0.0002° | 0.0044° / 0.0002° | 0.0056° | 0.0019° | 0.0036° |
| 26, 06:00 | First quarter | 0.0045 | 0.0012° / 0.0004° | 0.0062° / 0.0016° | 0.0027° | 0.0014° | 0.0010° |
| 27, 12:00 | Copernicus sunrise | 0.0044 | 0.0014° / 0.0009° | 0.0064° / 0.0020° | 0.0059° | 0.0021° | 0.0006° |
| 31, 18:00 | Near full | 0.0015 | 0.0011° / 0.0018° | 0.0068° / 0.0022° | 0.0124° | 0.0041° | 0.0023° |

The largest difference is the near-full bright-limb position angle at Sydney.
The Sun projection is shorter near full Moon, so the angle is more sensitive to
small vector differences. The reference illumination fraction uses smooth-sphere geometry.

Run `dotnet test UnphasedNina.slnx -c Release --filter FullyQualifiedName~LunarAtlasGeometryTests`
for the stored comparisons. The explicit WPF test
`RenderPhasesAndCopernicusAtSunrise` writes both hemispheres and a relief-off/relief-on
comparison at Copernicus. The maps use matching north-up, east-right grids. The
near-full renders show Mare Crisium and Tycho on the expected sides after applying
the different horizon rotations. At Copernicus, the reduced elevation map shows
terrain shadows near the geometric terminator. Both modes composite the same mask.
The terminator is antialiased over approximately one mask pixel. The surface relief
uses local slopes and marches toward the Sun over the curved surface for up to 210 km.
The model estimates partial terrain shadow using the apparent solar disc and uses
a reference sphere for the limb. Detail is limited by the elevation grid and the
mask's maximum resolution.

Photo computes slope reflectance relative to level terrain at the same location.
Sun-facing and opposing slopes change brightness while level terrain keeps its
original brightness. At 0%, the slider shows the unshaded Photo texture.
At 100%, the shared mask puts fully occluded terrain and the lunar night side at black.

- [JPL Horizons manual](https://ssd.jpl.nasa.gov/horizons/manual.html)
- [NASA CGI Moon Kit](https://svs.gsfc.nasa.gov/4720/)
- [NASA Artemis II observations of the lunar terminator](https://science.nasa.gov/feature/artemis-ii-preliminary-lunar-science-report/)
- [USGS Gazetteer of Planetary Nomenclature, Copernicus](https://planetarynames.wr.usgs.gov/Feature/1296)

## Package and Windows rendering

| Measurement | Bytes |
| --- | ---: |
| Verified v0.9.0.0 Beta baseline ZIP | 2,112,634 |
| Release ZIP with Atlas and Photo views | 3,703,932 |
| Release ZIP with the bundled 8K color texture | 11,033,518 |
| Compressed increase for the 8K color texture | 7,329,586 |
| 0.9.1.1 terminator candidate ZIP | 11,047,333 |
| Compressed increase since before Lunar Atlas | 8,934,699 |
| Embedded vector map as installed | 136,698 |
| Embedded color + elevation + vector assets as installed | 8,897,942 |

The Release archive passed schema, checksum, version, licence and file-list checks.
Packaging rejected a deliberately oversized test archive before it could be written
to the release output. The size gate now allows the atlas to add at most 10.5 MB,
which the 0.9.1.1 candidate meets with 1.57 MB of headroom. The ZIP compresses
the JPEG only slightly, so the archive grows by roughly the texture size.

The Windows WPF harness exercised the shared calendar and header, mode handoff,
a 260-DIP dock, viewport resize, zoom and fit, rapid time changes, the night
palette, and live profile and override updates. It checked Copernicus selection
and surface coordinates in both projections and verified the Photo viewport redraw.
At a 992 × 740 pixel viewport
on an AMD Ryzen 9 9950X3D, the explicit
`ProfileAtlasPanAndZoom` test made 120 software raster captures of pan and zoom
transforms using the cached bitmap with overlays displayed. Median time was
20.85 ms and p95 was 22.88 ms,
within the 33.3 ms frame budget in this harness. Warm 1,536-pixel phase renders
took 13–142 ms on the same CPU, with the first crescent taking 66 ms including
asset decode. The machine reports WPF tier 2, NVIDIA RTX 4090 and AMD Radeon
Graphics. End-to-end frame pacing inside N.I.N.A. on an integrated-GPU system
remains to be measured.

The 0.9.1.1 shadow tests check a one-pixel transition at two mask sizes on flat
terrain, a synthetic ridge on the Sun-facing side, and 0%, 50% and 100% opacity
without rebuilding the Photo surface. In the visual smoke run, four 768-pixel
terrain masks took 270–334 ms to generate on the worker thread. A strength change
reuses the completed mask.

Zoomed views use the disk mask during interaction and render a viewport-resolution
crop after input settles. The crop supersamples high-contrast edges and replaces
the preview within its bounds. `RenderHighZoomShadows` compares both masks over
the same Photo crop. With the installed 16K photo and 5,760 × 2,880 elevation
grid, the 1,130 × 697 refined mask took about 1.4 seconds on the worker thread.

Run the atlas smoke tests in a separate `dotnet test` invocation from
`RenderThePanelAtTwoWidths`, which creates its WPF application on a dedicated thread.

The bundled vector data contains 4,599 named features from the IAU/USGS gazetteer
and 463 generalized mare polygons from the LROC WAC boundary product. Run
`tools/prepare-lunar-atlas.py` with the Moon center-point KMZ, the 180° mare
shapefile ZIP, and the destination `assets/lunar-map.tsv.gz` to regenerate it.
The Atlas view uses approximate crater rings and preserves phase and libration.

Photo works offline with the embedded texture. The optional 16K color and elevation
downloads require an explicit confirmation. The bundled texture source is
the NASA SVS 4720 `lroc_color_poles_8k.tif`, 50,641,970 bytes with SHA-256
4AF8B0CD4D50C30851359D98E7E72040240DD8D03256B58B345B5B76E9EDB4EF. It is encoded
without resampling at JPEG quality 90 with 4:4:4 chroma to `assets/lroc_color_8k.jpg`,
7,790,543 bytes with SHA-256
2DEC6A93B89F55FD3C6CB457BAB80CC8A4D1012B1015359B0D00C3DB99FA2C05, and embedded in
the plugin. `tools/prepare-lunar-photo.py` pins the source hash and regenerates the
derivative. The explicit smoke test `VerifyAndRenderBundledPhotoTexture` checks the
embedded copy's hash and 8,192 × 4,096 size and exports a Copernicus crop to
`photo-crop-8k.png`; the crop shows finer markings on the lit terrain than the former
2K texture. Decoded, the texture is one 100.7 MB RGB buffer held by the renderer's
cache for the process lifetime. Both views use the bundled elevation grid by default
and refresh their shared shadow mask after a detail map is installed or removed.
