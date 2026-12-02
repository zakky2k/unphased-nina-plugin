### The 16K map's converted size is measured, not budgeted

The previous release left one figure estimated - the 16K map's cache was budgeted at 30 MiB on the grounds
that the source TIFF was not kept to re-measure. It is kept, in `assets/nasa`; the conversion test now covers
it and it measures **27,083,230 bytes (25.8 MiB)**. Installing that map from a file you placed asks for
**90 MiB** free instead of 94, and downloading it asks for **268 MiB** instead of 272. The 0.11.8.7 notes were
corrected to match.

### What the two full-size colour maps carry, measured

The two 27,360 × 13,680 colour maps are the same source rendered twice at **399 m per pixel** at the equator,
and above ±70° **neither** contains LROC WAC data: SVS fills those latitudes from a LOLA albedo map at
3032 m per pixel. Reading their scanlines row by row:

| Latitude | Map | Colour spread | Level | Adjacent-pixel step |
| --- | --- | ---: | ---: | ---: |
| 60 to 70 | 2019 8-bit | 8.2 | 168 | 1.92 |
| 60 to 70 | 2025 16-bit | 9.1 | 202 | 0.92 |
| 70 to 80 | 2019 8-bit | 9.0 | 171 | 1.02 |
| 70 to 80 | 2025 16-bit | 8.6 | 205 | **0.05** |
| 80 to 90 | 2019 8-bit | 9.0 | 170 | 0.60 |
| 80 to 90 | 2025 16-bit | 8.0 | 209 | **0.03** |

So the softness at the poles in the 2025 file is in the source, not in the plugin - its polar caps are a
near-constant bright field, twenty times flatter there than the 2019 map, which itself shows resampling
texture from the 3 km fill rather than surface detail. Colour is not what separates them: both sit at 6-12
levels of channel spread; the 2025 map's real advantage is 16-bit depth, which survives a stretch.

This is recorded in `docs/LUNAR-ATLAS-VALIDATION.md`, with a test
(`ComparesTheTwoFullSizeColourMosaics`) that reproduces the table from the published TIFFs.

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 215 panel.
