### The near-field march stops at half a mask pixel

0.11.10.0 walked the first 5 km of each shadow ray at the installed map's own spacing - **60 m** with the finest polar terrain - which is finer than the picture can draw. Measured on the published 60 m caps over the same Hermite ground, with the Sun 12° up so the field is lit and almost no ray stops early:

| Mask pixel | Cost vs the old stride: terrain spacing / **half a pixel** / whole pixel | Shadows recovered, of what a 50 m reference finds | Edge error vs that reference |
| --- | --- | --- | --- |
| 150 m | 2.9× / **2.5×** / 1.7× | 186 / **183** / 159 of 187 | 0.0006 / **0.0014** / 0.0044 (old stride 0.0272) |
| 270 m | 3.0× / **2.2×** / 1.5× | 61 / **52** / 43 of 62 | 0.0005 / **0.0047** / 0.0095 (0.0287) |
| 400 m | 4.0× / **2.0×** / 1.5× | 27 / **21** / 12 of 27 | 0.0001 / **0.0058** / 0.0139 (0.0274) |

- **Half a mask pixel is now the floor**, because it keeps nearly all the recovered shadow and gives back about a third of the cost.
- Where the terrain is mostly in shadow - a polar terminator at a 2° sun - the fine stride is often *cheaper* than the old one, 0.7 to 1.1×, because it reaches full shadow and stops several kilometres sooner.
- Where the cost really is: the near field engages when a shadow-mask pixel is finer than half the march step, about **474 m** with the 64 samples-per-degree elevation map. The zoom readout says where you stand - the fitted disc is 3,474 km across the panel's smaller side, so **3,333 %** is about **104 km** of latitude and a **150 m** mask pixel, and a 300 km crop (about **1,160 %**) is about **430 m**. Both are inside the gate. At 150 m with the Sun near the horizon the fine stride measured **0.9 to 1.1×** the old march, so a redraw that gets several times slower when **Full-resolution shadows** is switched on in a polar scene is mostly that option's own cost: a mask at viewport resolution plus its subpixel edge pass. The 2.9 to 4.0× belongs to sun angles where the terrain is lit.

Full measurements, five marches over the same terrain at three mask pitches and two sun angles: `docs/LUNAR-ATLAS-VALIDATION.md`.
