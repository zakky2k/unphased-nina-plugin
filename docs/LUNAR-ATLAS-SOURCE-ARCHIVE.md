# Lunar Atlas source archive

The Desktop archive is `C:\Users\zakfo\Documents\Lunar Atlas Source Archive`, outside the Git
repository. On another workstation, use that machine's Documents folder or an explicit source
path when running a converter. The plugin uses its own Atlas cache directory.
Keep published filenames and retain detached PDS labels next to the IMG files. Converted caches
belong in the Atlas cache or benchmark work directories. The [WAC_EMP pilot inventory](LUNAR-WAC-EMP-PILOT.md#original-download-archive)
records the first seven originals and their checksums. The [full-coverage runbook](LUNAR-WAC-EMP-FULL-COVERAGE.md#prepare-and-test-local-sector-packages)
records the completed set of 40 originals and the local provenance inventory.

The archive holds the project's published source files and provenance. The download locations
listed here are the public URLs for product documentation and manual retrieval. A local copy
in the archive does not install a map for an Atlas user.

## Open the archive viewer

Extract the standalone Windows ZIP and double-click `open-lunar-atlas-archive.cmd`.
The [archive tool guide](../tools/ARCHIVE-DOWNLOADER.md) covers packaging and the
download controls. You can also run the viewer from the repository with Python
3.11 or later.

```powershell
python tools/view-lunar-archive.py
```

The viewer usually opens at `http://127.0.0.1:43721/`. Its **Archive folder** field
defaults to the Lunar Atlas source archive in Documents. Enter another folder
and click **Apply** to save that location. **Refresh** scans the chosen folder
again and keeps the globe orientation and selected region. The default source
also picks up the archive on D: when that overflow folder is present. Use
**Include installed Atlas caches** to see prepared files from the plugin's
local cache alongside the selected archive.

Open **Atlas Cache** separately to compare per-product coverage and build
missing NINA caches using the selected archive. The view accounts for
shared WAC and native Kaguya packages and shows the cache destination.
[Cache build guide](../tools/ARCHIVE-DOWNLOADER.md#build-the-atlas-cache)

Toggle the coverage for **Kaguya · SELENE TC Ortho Map**, WAC sectors, NASA
photo and global elevation maps, LOLA polar maps, and regional overlays. Select
a footprint to see the products, choose between overlapping sources, or
inspect a photo sample. The Moon background is the NASA 2025 map used in the
original coverage globe. Opening the HTML directly shows the photographic globe
and a link to the live viewer. Use the launcher to scan local files and manage
downloads.

Use **Layer Status** to start, stop, resume, or clear a catalogue queue. Manage
the custom queue in **Download queues** beside the globe. Clearing
keeps completed and partial files. Change the region order or turn regions
off to choose the next products. Each row
shows how many of the full catalogue are downloaded, chosen, queued, or
downloading. Fully archived rows have a disabled **Downloaded** button.

Empty blue outlines show available footprints. Light amber fill shows tiles
selected by a regional queue or the **Custom downloads** list. Darker fill in
the layer colour shows complete source products. Use **Preview region priorities**
to check the regional selections before starting a queue. Mint outlines show
active transfers. Select a globe tile to see its coordinates in **Tile
selection** above the globe, or choose a queue entry to centre and outline it in
lavender. Drag the divider to adjust the space between the globe and queues. Filter
the list to see queued or chosen tiles, and drag waiting entries to set
their order. In tile selection mode, drag across footprints to add
them to the custom queue. To select a full
polar band, open **Select tiles to download** for **Kaguya · SELENE TC Ortho Map**, enable
**Select polar latitude bands (51°–90°)**, and click the band on either pole.
**Band coverage** offers the full 120-tile ring or the 60 tiles on the
**Earth-facing side**, between 90° W and 90° E. The details show how many
tiles in that coverage are chosen and downloaded.
[Archive tool guide](../tools/ARCHIVE-DOWNLOADER.md#inspect-tiles-and-build-a-custom-queue)

For a batch of both near-side caps, set **Polar preset coverage** to
**Earth-facing side of both poles** with the polar region enabled. The preset
covers 60°–90° north and south. Kaguya prepared tiles are managed separately
from the source coverage shown here.

## Copernicus Preview

The archive preview covers 23.83° W to 16.33° W and 7.27° N to 11.97° N,
centred on Copernicus. It uses verified 152 ppd RGB and 304 ppd red WAC_EMP
windows from sector E300N3150, and references the six original Kaguya
products that overlap the footprint. The WAC windows and their JSON sidecars
live under `Previews/Copernicus`. The two retired WAC and Moon Trek pilot
packages are separate from the native Kaguya rendering cache.
[IAU Gazetteer](https://planetarynames.wr.usgs.gov/Feature/1296)

## NASA SVS base photos and global elevation

These TIFFs were published in the [NASA SVS CGI Moon Kit](https://svs.gsfc.nasa.gov/4720).
The table gives paths relative to the archive and SHA-256 checksums of the published files used
by the plugin.

| Archive folder | Original download | Bytes | SHA-256 |
|---|---|---:|---|
| `NASA-SVS/4720/colour` | [lroc_color_poles.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles.tif) | 518,090,428 | `15a6b44b26dc963123ea6e14c4e1e193daa00162d8b40ac36bf3cc0e0740d287` |
| `NASA-SVS/4720/colour` | [lroc_color_16bit_srgb.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_16bit_srgb.tif) | 2,618,490,100 | `4be1ed002f72c2a96ab245af64cf8a84c560d5498a2a7e7e3b568d38e2833752` |
| `NASA-SVS/4720/colour` | [lroc_color_poles_8k.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles_8k.tif) | 50,641,970 | `4af8b0cd4d50c30851359d98e7e72040240dd8d03256b58b345b5b76e9edb4ef` |
| `NASA-SVS/4720/colour` | [lroc_color_poles_16k.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles_16k.tif) | 187,004,094 | `dbff4356479764d89f9fd7722140043eeddbc2cafbad4dec5950858e2df77ac54` |
| `NASA-SVS/4720/elevation` | [ldem_16_uint.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/ldem_16_uint.tif) | 33,201,026 | `45a2b32d56e81ed30db07fead8abc842b249b6511219d9ca2c53f81bc2dc5d62` |
| `NASA-SVS/4720/elevation` | [ldem_64_uint.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/ldem_64_uint.tif) | 530,934,146 | `0f40bce8b42864deddb6943a38474879e691d5b20647aa5e54c2612b23106499` |

The 16 ppd TIFF was copied from the repository. The two full-resolution colour TIFFs were
provided by the owner and moved from the local `LROC` folder into the SVS folder, their
publishing source. The 8K and 16K polar colour maps joined them on 2 December 2026, moved out
of the Strata workspace `nasa-full` folder; both hash-match the values the plugin pins in
`THIRD-PARTY-NOTICES.txt`, and the workspace copies were then removed.

The 64 ppd TIFF was moved from the repository's `artifacts` folder into `NASA-SVS/4720/elevation`
on 2 December 2026. Its archived size and SHA-256 match the plugin pin.
The archive copy was rechecked on 3 December 2026. It matches the same pin,
and the 64 ppd Atlas elevation cache is installed separately.

## LOLA PDS polar elevation

The original grids and detached labels are copied from the local LOLA working directory.
The IMG checksums match the plugin pins. The LBL checksums below were measured on the archived
copies. All files are published in the [PDS LOLA polar IMG directory](https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/).

| Archive folder | Original filename | Bytes | SHA-256 |
|---|---|---:|---|
| `LOLA/PDS/polar/120m` | `ldem_75n_120m.img` | 116,250,752 | `75c4f50576e763761dbcc73638d1eb65a3c3c73a54127fc8b5e1672829cf7fb1` |
| `LOLA/PDS/polar/120m` | `ldem_75n_120m.lbl` | 4,918 | `58ff3ddda471f707bc7536f394554e39fa631d93643c5f230a39acf4ef1d0e20` |
| `LOLA/PDS/polar/120m` | `ldem_75s_120m.img` | 116,250,752 | `ae3afc3c75c33d43666ca06c83ca08f0b12ef03b7d36d2d791d972730794391b` |
| `LOLA/PDS/polar/120m` | `ldem_75s_120m.lbl` | 4,991 | `5c59b16ec8a610792b1776fa082e409c8cc9f6743757710d14876ef366acd99a` |
| `LOLA/PDS/polar/60m` | `ldem_75n_60m.img` | 465,003,008 | `16412a3729955825284306010bfcb015f0d3bc716c34160eb2d6efc134162776` |
| `LOLA/PDS/polar/60m` | `ldem_75n_60m.lbl` | 4,918 | `8462a2bb6f4700fed2dd5040a255a3b0fc1f8a1ab3e8a4270667bdd08c5883c9` |
| `LOLA/PDS/polar/60m` | `ldem_75s_60m.img` | 465,003,008 | `d6d65d69c81af3936cc667ced1c0bb1dcd2486f8bbb6215ede0645177dac6ce2` |
| `LOLA/PDS/polar/60m` | `ldem_75s_60m.lbl` | 4,991 | `012070ba153284dbbe106df602c6f7c3e005438f044644d36662b62630658dac` |

## WAC_EMP inputs for the next comparisons

These original files have arrived. Their measured byte counts and SHA-256 hashes are in the WAC_EMP inventory.

| Archive folder | Direct PDS download |
|---|---|
| `LROC/WAC_EMP/south-152` | [WAC_EMP_566NM_P900S0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_P900S0000_152P.IMG) |
| `LROC/WAC_EMP/south-152` | [WAC_EMP_415NM_P900S0000_152P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_P900S0000_152P.IMG) |
| `LROC/WAC_EMP/north-304` | [WAC_EMP_643NM_P900N0000_304P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_P900N0000_304P.IMG) |

On 3 December 2026, both south-polar 152 ppd files matched their Downloads
copies. Each is 346,890,624 bytes. The archived blue (415 nm) SHA-256 is
`9c2b29d509c9ce113cd3f81d0c00ba840e8e4d2289eaa919f9aebef3ee2a9972`
and the green (566 nm) digest is
`3790178f0ad063e9113bba07e4977f45ec89d2bac38510ce5c7ef73ef4106b00`.

## Equatorial and mid-latitude options

The [full-coverage checklist](LUNAR-WAC-EMP-FULL-COVERAGE.md#download-checklist) links each
follow-on original and gives its archive folder and verified byte count.

[WAC_EMP](https://data.lroc.im-ldi.com/lroc/view_rdr/WAC_EMP) covers 60°S to 60°N with eight
equirectangular tiles per band. Use the four longitude sectors below in both latitude halves.
The polar source already archived at 304 ppd uses the separate `P900N0000` grid for 60–90°N.

| Longitude, east-positive | 0–60°N tile | 0–60°S tile |
|---|---|---|
| 0–90°E | `E300N0450` | `E300S0450` |
| 90–180°E | `E300N1350` | `E300S1350` |
| 180–270°E | `E300N2250` | `E300S2250` |
| 270–360°E | `E300N3150` | `E300S3150` |

For 152 ppd RGB, fetch `WAC_EMP_{643,566,415}NM_<tile>_152P.IMG` per region. The same
152 ppd grid is available in all seven bands. The 304 ppd tier uses `643NM` alone. Full
mid-latitude coverage is 24 RGB IMG files (about 11 GiB), plus eight red IMG files (about
15 GiB) if adding the 304 ppd layer. Estimates use the [152 ppd](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_643NM_E300N3150_152P)
and [304 ppd](https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_EMP_643NM_E300N3150_304P)
Copernicus sector products. Use this same sector first for a matched-view benchmark.

The original IMG preserves calibrated samples and PDS metadata for ingest. The sampled 152 ppd
plain TIF and PYR.TIF both have 13,680 × 9,120 8-bit grayscale base images. The sampled pyramid
adds 256 × 256 block storage and reduced-resolution views of the same imagery. Use it for
viewport reads or quick visual checks. An offline Atlas layer can build its own tile pyramid
from the calibrated originals and keep the selected NASA photo as a fallback.

Beyond WAC, the [Kaguya TC mosaics](https://www.hou.usra.edu/meetings/lpsc2014/pdf/2268.pdf)
provide near-global monochrome imagery sampled at 7.4 m/pixel. The original source includes
3° tiles with gaps, and a complete 16-bit mosaic grid is about 2 TB. The
[Moon Trek tile service](https://trek.nasa.gov/tiles/Moon/EQ/Kaguya_TCortho_Mosaic_Global_4096ppd/1.0.0/WMTSCapabilities.xml)
serves up to about 21 m/pixel at the equator and provides an inexpensive regional preview.
The [native Kaguya intake](LUNAR-KAGUYA-ROLLOUT.md) keeps the JAXA originals and labels
under `JAXA/Kaguya/TC-Ortho-v2.0` with the published longitude folders.
[Controlled LROC NAC mosaics](https://data.lroc.im-ldi.com/lroc/view_rdr/SHAPEFILE_CONTROLLED_MOSAICS)
provide finer photographic detail at specific targets. Keep photographic sources separate from
the [SLDEM2015 512 ppd terrain](https://pgda.gsfc.nasa.gov/products/54) test so changes in
simulated slopes and shadows can be attributed to the elevation grid.
