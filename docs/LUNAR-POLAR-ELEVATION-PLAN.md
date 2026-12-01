# Polar terrain enhancement plan

Status: planned, not implemented. Decided 2026-12-01 after measuring the two full-size colour maps
([validation](LUNAR-ATLAS-VALIDATION.md#what-the-two-full-size-colour-maps-actually-carry)).

## What this is for

Terrain shading near the poles is currently limited by the elevation grid, not the photo. Our best
elevation map is the SVS `ldem_64_uint.tif`, a global cylindrical LOLA grid at 64 samples per degree,
which is **474 m per pixel** along a meridian (30.31 km per degree / 64). The bundled elevation is
16 samples per degree, 1.89 km per pixel. LOLA also publishes the same altimetry gridded in **polar
stereographic** squares, and those reach 120 m, 60 m, 30 m and finer over the caps. That is where the
headroom for sharper terminator shadows and slope relief near the poles is.

Colour is deliberately not part of this plan: see "Deferred" below.

## Verified archive inventory

Directory listing: <https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/>
(file sizes read from that listing on 2026-12-01; ground sampling and geometry from the `.lbl` beside each file).

| File | Cap covered | Map scale | Square | Size | vs 64 ppd grid |
| --- | --- | ---: | ---: | ---: | ---: |
| `ldem_75n_240m.img` / `_75s_` | 75-90 | 240 m/px | 3,812² | 29 MB | 2× finer |
| `ldem_75n_120m.img` / `_75s_` | 75-90 | 120 m/px | 7,624² | 116 MB | 4× finer |
| `ldem_75n_60m.img` / `_75s_` | 75-90 | 60 m/px | 15,248² | 465 MB | 8× finer |
| `ldem_75n_30m.img` / `_75s_` | 75-90 | 30 m/px | 30,496² | 1.86 GB | 16× finer |
| `ldem_80n_80m.img` / `_80s_` | 80-90 | 80 m/px | 7,600² | 115 MB | 6× finer |
| `ldem_85n_40m.img` / `_85s_` | 85-90 | 40 m/px | 7,584² | 115 MB | 12× finer |
| `ldem_875n_10m.img` / `_875s_` | 87.5-90 | 10 m/px | 15,168² | 460 MB | 47× finer |
| `ldac_50n_1000m.img` / `_50s_` | 50-90 | 1 km/px | 2,532² | 12 MB | LOLA **albedo**, not elevation |

Geometry from `ldem_75n_240m.lbl`: `MAP_PROJECTION_TYPE = POLAR STEREOGRAPHIC` on a sphere of
1737.4 km, planetocentric, centred 90° N 0° E, `MAP_SCALE 240 m/pix`, `MAP_RESOLUTION 126.347 pix/deg`,
`MINIMUM_LATITUDE 75`, projection offsets at the square centre. Values are `LSB_INTEGER`, 16 bits,
scaling 0.5 m, i.e. **the same half-metre convention our `ldem_64_uint.tif` reader already assumes**.
The `.img` is bare binary - the PDS3 label is a separate `.lbl`, so no VICAR header to skip.

Recommended first tier: the 120 m pair (`ldem_75n_120m.img`, `ldem_75s_120m.img`, 232 MB fetched for
both poles). It is four times finer than the current grid over the caps, and at 3,812²…7,624² the
conversion stays inside the memory envelope the existing tiled converter already handles. The 60 m pair
(930 MB) is a plausible second tier once the pipeline is proven.

## How it was built

1. **Asset entry.** A `Polar = true` asset carrying URL, pinned SHA-256, cap latitude, projection scale and
   the measured converted size, so the existing free-space arithmetic (`MinimumFreeBytes`, `LocalFreeBytes`)
   applies unchanged and the manual hand-back route works from day one. Two tiers are offered, 120 m and
   60 m, each always both caps together, chosen independently of the elevation grid. Converted sizes are the
   measured ones: 96,929,538 and 100,900,471 bytes at 120 m, 352,171,797 and 368,692,023 at 60 m.
2. **PDS IMG reader.** A small `LolaPolarGrid` beside `LunarRgb48Tiff`: opens the bare `.img`, reads rows by
   seek, exposes `HeightAt(pixelX, pixelY)`. Bounded by one row at a time.
3. **Not resampled.** This said to reproject into equirectangular tiles at conversion time. That was wrong
   and was dropped: at 85 degrees an equirectangular cell is about 11 km wide in longitude, so resampling a
   120 m grid onto those rows would throw away exactly the detail the download was for. The caps are stored
   in their own polar-stereographic tiling and `PolarCap.Pixel` projects the handful of points the shading
   pass asks for, which keeps the resolution and keeps the projection in one place.
4. **Orientation and datum settled by measurement.** `CENTER_LAT`, `CENTER_LONGITUDE` and
   `MAP_PROJECTION_ROTATION` do not say which way round a polar product is. Both caps were converted and
   compared with the plugin's own elevation grid over 2 by 2 degree cells: longitude 180 sits on the near
   edge of the square, giving 0.98 to 1.00 correlation at 76 to 84 degrees with about 100 m of scatter,
   where a mirror, a quarter turn or a half turn reaches 0.11 to 0.74, and a sweep test prints all eight
   hypotheses. The grids are signed half-metres against a 1737.4 km sphere where the caches here are
   unsigned half-metres against 1727.4 km, so ingest adds 20,000 half-metres and refuses anything that would
   wrap; measured against the grid the plugin already uses, the caps land 9 to 23 m off it.
5. **Blend, not paste.** Heights and slope vectors are both cross-faded on absolute latitude, weight zero at
   75 degrees and one at 79, smoothstep between, because the shading pass reads slopes directly and blending
   only the heights would still leave a line in the lighting.
6. **Menu and settings.** Rows under the elevation menu for both tiers with the usual confirm popup, cache
   removal, and a selection file entry `polar-selected.txt` that can also say off; tooltips short and popup
   detailed, per the standing rule, and the LOLA credit line replaces the SVS one for these files.
7. **Tests.** Synthetic polar squares with a known crater prove the projection lands where the mathematics
   say it should, the datum shift is pinned at both ends of the signed range, and a fixture test converts
   the published caps and compares them with the elevation grid the plugin already trusts.
8. **Still open.** The ray-march step floor `LunarShadowRelief.MarchCellKm`, about 947 m, no longer caps what
   a 120 m grid can buy: since 0.11.10.0 the first 5 km of each ray walks at the spacing of the terrain that
   ray is reading. What is left is the stride beyond 5 km, which would need the conservative per-cell-group
   maximum elevations to shorten safely, and a MeLE timing for a sun angle where most rays run to their
   reach limit rather than into full shadow.

## Licence and citation

Fetch, do not bundle, as with every other NASA map here. LROC products carry citation requirements; LOLA
GDR labels name the LRO LOLA team (PI David E. Smith, GSFC), dataset `LRO-L-LOLA-4-GDR-V1.0`. The credit
line for this asset should read NASA/GSFC and the LOLA team rather than the SVS CGI Moon Kit credit used
for the photo maps.

## Deferred, tracked deliberately

The colour upgrade the observer asked about at the same time, kept here so it is not lost:

- **WAC_EMP** (<https://data.lroc.im-ldi.com/lroc/view_rdr/WAC_EMP>) is a seven-band empirical
  normalisation of the LROC WAC mosaic - 137,400 images, January 2010 to January 2013, photometrically
  normalised to 30° incidence, 0° emission, 30° phase, so it is reflectance rather than a photograph and
  wants shading added by us. Its product page states the archive plainly: **64 ppd (~475 m/px) and 152 ppd
  (~200 m/px) for all seven bands, and 304 ppd (~100 m/px) for the 643 nm band only**, in eight
  equirectangular tiles of 60° by 90°, plus **polar-stereographic tiles for 60-90° at 152 ppd for every
  band and at 304 ppd for 643 nm**. So real colour data over the caps exists at 200 m/px and a luminance
  carrier at 100 m/px, and the 3 km albedo fill both current colour maps paste in can be replaced without
  resampling anything, because those caps arrive in the projection the plugin already stores polar data in.
- Sizes as LROC publishes them on their own curated downloads page: the 7-band mosaic **6.4 GB** as a ZIP,
  the 643 nm band at 304 ppd **18.6 GB** as a ZIP. Measured here earlier, one 152 ppd tile is 476 MB as
  `.IMG` and 119 MB as an 8-bit `.TIF`, so three natural-colour bands are of the order of 2.9 GB fetched.
  That is a different class of download from anything in the plugin today and needs its own tier policy:
  band by band, and the polar caps as a separate smaller option from the global tiles.
- Cheaper colour stop-gap from the same LOLA listing: `ldac_50n_1000m.img` / `_50s_`, LOLA albedo at 1 km/px
  over 50-90°, 12 MB per pole. Not colour, but finer than the 3 km fill the SVS maps paste in, and cheap
  enough to test whether the polar photo improves at all.
- Blocked on: download size policy, per-tile fetch versus whole-band fetch, and a human read of NASA and
  LROC redistribution terms before anything is bundled rather than fetched.

## Other ceilings, measured rather than assumed

What else could become a deep-zoom base map, with sizes read from the publishers on 2026-12-01:

| Source | Scale | Coverage | Published size | Verdict |
| --- | --- | --- | ---: | --- |
| LOLA polar DEM, `ldem_875n_10m` | 10 m/px | 87.5-90° | 460 MB per cap | The cheapest way to go deeper: same ingest path we already ship, and it only has to cover the last 2.5° of latitude. |
| LOLA polar DEM, `ldem_75n_30m` | 30 m/px | 75-90° | 1.86 GB per cap | Fine, but 16× the 120 m tier fetched; a 60 m tier already showed only 4% more slope energy than 120 m at a 300 m sampling pitch. |
| LOLA polar DEM, `ldem_45n_100m` / `ldem_60n_60m` | 100 m / 60 m | 45-90° / 60-90° | 1.66 GB / 1.93 GB per cap | Widens the cap to mid-latitudes; overlaps the global grid rather than topping it up. |
| WAC_EMP 643 nm at 304 ppd | ~100 m/px | global + caps | 18.6 GB | Highest-resolution global surface product LROC publishes; one band, so luminance rather than colour. |
| WAC_EMP seven bands at 152 ppd | ~200 m/px | global + caps | 6.4 GB | Real colour to ±90°; the caps are the part that fixes the poles. |
| WAC GLD100 at 100 m/px, 128 and 256 ppd | 100 m spacing | ±79°, LOLA fills the hole | 5.3 GB | A trap for terrain: the publishers say the correlation box is larger than 100 m and "the resolution, in a formal sense, is probably close to 300 meters", with 10-20 m vertical accuracy. Finer spacing than our 64 ppd grid, not necessarily finer relief. |
| LROC NAC polar mosaics (`NAC_POLE_NORTH` / `_SOUTH`) | NAC map-projected on GLD100 | poles | **189.5 GB and 189.3 GB** | The genuine ceiling for the poles, and far past what a plugin should ask anyone to download. |
| Kaguya TC stereo DTMs (USGS Ready-to-Use, version 2.0 released 2026-08-12) | ~50 m, regional | ±70° mostly | per tile | Regional, not global; and LROC publishes its own comparison showing systematic errors against LOLA, so any use needs the same cross-check we ran on the polar caps. |

Our own limit used to apply to all of them: `LunarShadowRelief.MarchCellKm` set one ray-march step for the
whole body, so terrain finer than that step bought slope shading and deeper zoom before it bought finer
long-range cast shadows. Since 0.11.10.0 the first 5 km of each ray walks at the spacing of the terrain that
ray is reading - 120 m where the caps carry the terrain - and that is measured, not assumed, against a 50 m
reference march in
[lunar atlas validation](LUNAR-ATLAS-VALIDATION.md#what-the-march-stride-costs-the-shadow-mask). What still
caps finer terrain is the coarse stride beyond that near field, where shortening the step safely needs
conservative maximum elevations per group of cells rather than a smaller fixed number.

