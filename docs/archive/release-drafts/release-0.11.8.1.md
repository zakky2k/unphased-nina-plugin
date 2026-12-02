### The Base photo menu tells the truth about the bundled map

The first row of the **Base photo** menu still said **Bundled photo · 8,192 × 4,096** after 0.11.8.0 had
made the bundled texture the 4,096 × 2,048 derivative. Read next to the **NASA 2019 8K** download, that
made the download look like it offered nothing — so the copy was wrong in a way that changed a decision.

- The bundled row now takes its dimensions from the code that loads the texture, and a test decodes the
  embedded JPEG and requires that number to match, so the label cannot drift from what ships.
- The **NASA 2019 8K** row had inherited the 16K row's description, which is why nothing in that menu
  explained what the 8K was for. It now says: twice the detail of the bundled map, and the gain shows in
  **deep zoom on paper** rather than on screen.
- Measured in that menu's real use — an A4 landscape page at zoom 3.45, a 2,172 × 1,532 print raster —
  the bundled map and the 8K agree on tone (2.3 levels mean difference, no pixel beyond 24) and differ on
  resolution: mean absolute Laplacian 1.28 against 2.58 in the busiest patch, small craters the bundled
  map smears becoming distinct craters.
- The README map table now lists the bundled photo and elevation map beside the downloads, and describes
  the bundled photo at 4,096 × 2,048.

Nothing about the download itself changed: the 8K stays a 48.3 MiB opt-in that converts to a roughly 7 MB
local JPEG cache.

Install over an existing copy from N.I.N.A.'s plugin installer, or drop the archive into
`%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights`. Tests: 44 core, 210 plugin.
