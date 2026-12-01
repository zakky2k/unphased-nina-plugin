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

## How it would be built

1. **Asset entry.** A `polar-elevation` asset kind carrying URL, pinned SHA-256, cap latitude, projection
   scale and the measured converted size, so the existing free-space arithmetic
   (`MinimumFreeBytes`, `LocalFreeBytes`) applies unchanged and the manual hand-back route works from day
   one.
2. **PDS IMG reader.** A small `LolaPolarGrid` beside `LunarRgb48Tiff`: opens the bare `.img`, reads rows by
   seek, exposes `HeightAt(pixelX, pixelY)`. Bounded by one row at a time.
3. **Reproject at conversion time.** For each output tile row in the cap, map equirectangular (lat, lon) to
   stereographic `x = ρ sin(lon)`, `y = -ρ cos(lon)` with `ρ = 2R tan((90 - |lat|)/2)` around the square
   centre, bilinear sample, convert to the half-metre DN the cache already stores. No full-frame image in
   memory: the existing `LunarRasterCache.Convert` banding drives the loop.
4. **Blend, not paste.** A latitude ramp over roughly 70-75° where the cap grid meets the 64 ppd grid, so a
   relief break does not appear as a hard line in the shading. Which ramp shape, and whether it blends
   heights or blends the two shading results, is the one open design question - prototype and compare
   rendered crops rather than deciding on paper.
5. **Menu and settings.** An extra row under **Elevation map** ("LOLA polar 120 m, both caps") with the
   usual confirm popup, cache removal, and a selection file entry; tooltips short and popup detailed, per
   the standing rule.
6. **Tests.** A synthetic polar square with a known crater profile to prove the reprojection lands where
   the projection mathematics say it should; a hash-gate test reusing the hand-back pattern; a render test
   comparing the same polar crop with and without the cap grid, so the visible gain is on record rather than
   assumed.

## Licence and citation

Fetch, do not bundle, as with every other NASA map here. LROC products carry citation requirements; LOLA
GDR labels name the LRO LOLA team (PI David E. Smith, GSFC), dataset `LRO-L-LOLA-4-GDR-V1.0`. The credit
line for this asset should read NASA/GSFC and the LOLA team rather than the SVS CGI Moon Kit credit used
for the photo maps.

## Deferred, tracked deliberately

The colour upgrade the observer asked about at the same time, kept here so it is not lost:

- **WAC_EMP** (<https://data.lroc.im-ldi.com/lroc/view_rdr/WAC_EMP>) is a seven-band empirical
  normalisation of the LROC WAC mosaic, global to ±90°, archived at 152 px/degree (~200 m/px, half our
  current colour detail) with **polar-stereographic tiles for 60-90°** - real colour data over the caps,
  replacing the 3 km albedo fill both current colour maps use. It also carries the 643 nm band at
  304 px/degree (~100 m/px), which is a luminance carrier: a pan-sharpened cache could pair the finer band
  with the coarser colour.
- One 152 px/degree tile measured 476 MB as `.IMG` and 119 MB as 8-bit `.TIF`, so three natural-colour bands
  are of the order of 2.9 GB fetched. That is a different class of download from anything in the plugin
  today and needs its own discussion about tiers.
- Cheaper colour stop-gap from the same LOLA listing: `ldac_50n_1000m.img` / `_50s_`, LOLA albedo at 1 km/px
  over 50-90°, 12 MB per pole. Not colour, but finer than the 3 km fill the SVS maps paste in, and cheap
  enough to test whether the polar photo improves at all.
- Blocked on: download size policy, per-tile fetch versus whole-band fetch, and a human read of NASA and
  LROC redistribution terms before anything is bundled rather than fetched.
