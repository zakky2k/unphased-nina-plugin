### Polar terrain: the poles stop being soft

Any lat/lon elevation map is stretched near a pole: at 85° its samples sit about 474 m apart along a meridian but tens of kilometres apart along a parallel, so the poles were soft at any zoom and no colour map can change that. **Lunar Atlas can now install NASA's LOLA polar grids** - 75 to 90° at **both** poles, at **120 m or 60 m per pixel** - and blends them into the terrain it shades.

- Choose it under the elevation map menu: **LOLA polar 120 m** (221.7 MiB to download, about 189 MiB of cache) or **LOLA polar 60 m** (886.9 MiB, about 688 MiB). Both caps always install together, the choice is independent of your elevation map, and it can be switched off again.
- What it buys, measured over a crop from 72 to 90° north with everything else identical: the mean slope the shading reads goes from **0.057 to 0.116**, the 95th percentile from **0.17 to 0.36**, and pixels steep enough to catch grazing sunlight from **41% to 63%**. Crater rims, floors and small craters appear where the same crop was a blur.
- The blend is a ramp, not a paste: heights and slopes cross-fade over 75 to 79°, and measured band by band the change climbs smoothly with no line at the boundary.
- What it does not buy: it changes no colour - past ±70° the photo maps still show a low-resolution albedo fill - and the shadow ray-march step floor of about 950 m means the finer grid pays off first in slope detail and deeper zoom, not in longer cast shadows.
- Source: NASA/GSFC and the LRO LOLA team (PI David E. Smith), Lunar Orbiter Laser Altimeter Data Record, PDS Geosciences Node. Two things those files do not state in their labels - the datum offset and which way round a polar grid faces - were measured against the elevation grid this plugin already uses: the caps land 9 to 23 m off it, and the transform in use correlates at 0.98 to 1.00 where a mirror or quarter turn reaches 0.11 to 0.74.

Full measurements, including two hillshades of the same crop with and without the caps: `docs/LUNAR-ATLAS-VALIDATION.md`.
