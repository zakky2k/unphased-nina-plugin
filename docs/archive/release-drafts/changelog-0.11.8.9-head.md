## 0.11.8.9 Beta

### The colour maps say what each one actually buys

Measured row by row, the two 27,360 × 13,680 maps are the same LROC mosaic rendered twice at 399 m per
pixel - so describing them by bit depth alone hid the only real difference. Each row now says what it
buys: the 2019 mosaic is **measurably crisper wherever the source has data**, and the 2025 mosaic is
**softer but carries colour depth and a wider tonal range**. The numbers are in
[lunar atlas validation](docs/LUNAR-ATLAS-VALIDATION.md#what-the-two-full-size-colour-maps-actually-carry).

Every colour map's popup also states what they share: all four are renderings of that one mosaic, at
399 m per pixel at the equator, and the mosaic stops at ±70° latitude - near either pole every one of them
shows a low-resolution albedo fill rather than surface detail. That is why the polar caps look soft at any
zoom, and why the next step is elevation rather than more colour.
[LUNAR-POLAR-ELEVATION-PLAN.md](docs/LUNAR-POLAR-ELEVATION-PLAN.md) works out how to bring LOLA's polar
stereographic grids - 120 m per pixel over the caps, against the 474 m the current elevation grid offers
there - into the elevation menu, and keeps the deferred WAC_EMP colour upgrade on the record.

