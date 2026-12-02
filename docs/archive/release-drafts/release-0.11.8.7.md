### Free space is asked for by route, not per map

Installing the 2025 mosaic from a file you fetched yourself asked for **4.0 GiB** free - the number tuned
for downloading it, where the 2.4 GiB source still has to arrive. On the hand-back route that file is
already on the drive, so the figure read as if the source had to appear twice. It was never measured.

Each map now records the size its converted cache actually reached, and both thresholds are computed from
that:

| Map | Source | Installed cache | Free space to download | Free space from a file you placed |
| --- | ---: | ---: | ---: | ---: |
| NASA 2019 8K | 48.3 MiB | 7.3 MiB | 120 MiB | 71 MiB |
| NASA 2019 16K | 178.3 MiB | 25.8 MiB | 268 MiB | 90 MiB |
| NASA 2019 RGB 8-bit | 494.1 MiB | 75.2 MiB | 712 MiB | 139 MiB |
| NASA 2025 RGB 16-bit | 2.4 GiB | 59.8 MiB | 3.1 GiB | **124 MiB** |
| NASA LOLA 16 ppd | 31.7 MiB | 28.2 MiB | 124 MiB | 92 MiB |
| NASA LOLA 64 ppd | 506.3 MiB | 439.4 MiB | 1.2 GiB | 549 MiB |

The popup says what the number is for: *"The conversion writes a 60 MiB offline cache beside it, so allow at
least 124 MiB free on this drive. The source file is already counted, so it is not asked for again."*

Sizes come from caches converted by this repository from the published NASA sources. The full table and how
to re-measure it are in `docs/LUNAR-ATLAS-VALIDATION.md`. One explicit test was quietly broken while
measuring: it verified the 8K and 16K caches with the tile reader, which cannot open a plain JPEG, so it
failed before it could report the size.

*Corrected after release: the 16K row was published as a 30 MiB budget and measures 25.8 MiB, so the 0.11.8.8
figures above are the measured ones.*

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 215 panel.
