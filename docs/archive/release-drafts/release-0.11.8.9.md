### The colour maps now say what each one actually buys

The two full-size colour maps turned out to be the same LROC mosaic rendered twice, both at **399 m per
pixel** at the equator - so the menu separating them by bit depth alone hid the only real difference. The
rows now say what each buys, and the measurements are in the validation notes:

- **The 2019 mosaic is measurably crisper** wherever the mosaic has data. Averaged over the full maps, the
  step between neighbouring pixels is 2.3-3.1 levels at mid-latitudes against 1.9-2.6 for the 2025 map, and
  1.0-1.1 in the 70-90° caps against 0.03-0.05.
- **The 2025 mosaic is softer but holds colour**: 16-bit depth and a wider tonal range, which is what
  survives a stretch. Colour spread itself is similar in both, 6-12 levels.

Every colour map's popup also states what all four share: the mosaic stops at **±70° latitude**, so near
either pole every one of them shows a low-resolution albedo fill rather than surface detail. That is why the
polar caps look soft at any zoom and on any of the maps - nothing in the download choices can fix it,
because the source mosaic is not there.

### The next step is elevation, not more colour

`docs/LUNAR-POLAR-ELEVATION-PLAN.md` records the route that can sharpen the poles: LOLA's polar
stereographic grids, which reach **120 m per pixel** over the caps where the elevation grid in use today
offers 474 m, with the file format, reprojection, seam blend and test plan written out. The WAC_EMP colour
upgrade - real colour data to ±90°, around 2.9 GB fetched - is written into the same document as a deferred
option, together with a 12 MB per pole albedo stop-gap, so it is tracked rather than dropped.

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 215 panel.
