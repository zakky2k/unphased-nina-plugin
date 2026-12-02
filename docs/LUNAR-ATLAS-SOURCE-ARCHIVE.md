# Lunar Atlas source archive

The Desktop archive is `C:\Users\zakfo\Documents\Lunar Atlas Source Archive`, outside the Git
repository. On another workstation, use that machine's Documents folder or an explicit source
path when running a converter. The plugin uses its own Atlas cache directory.
Keep published filenames and retain detached PDS labels next to the IMG files. Converted caches
belong in the Atlas cache or benchmark work directories. The [WAC_EMP inventory](LUNAR-WAC-EMP-PILOT.md#original-download-archive)
records the seven colour originals already archived and their checksums.

The archive holds the project's published source files and provenance. The download locations
listed here are the public URLs for product documentation and manual retrieval. A local copy
in the archive does not install a map for an Atlas user.

## NASA SVS base photos and global elevation

These TIFFs were published in the [NASA SVS CGI Moon Kit](https://svs.gsfc.nasa.gov/4720).
The table gives paths relative to the archive and SHA-256 checksums of the published files used
by the plugin.

| Archive folder | Original download | Bytes | SHA-256 |
|---|---|---:|---|
| `NASA-SVS/4720/colour` | [lroc_color_poles.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles.tif) | 518,090,428 | `15a6b44b26dc963123ea6e14c4e1e193daa00162d8b40ac36bf3cc0e0740d287` |
| `NASA-SVS/4720/colour` | [lroc_color_16bit_srgb.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_16bit_srgb.tif) | 2,618,490,100 | `4be1ed002f72c2a96ab245af64cf8a84c560d5498a2a7e7e3b568d38e2833752` |
| `NASA-SVS/4720/elevation` | [ldem_16_uint.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/ldem_16_uint.tif) | 33,201,026 | `45a2b32d56e81ed30db07fead8abc842b249b6511219d9ca2c53f81bc2dc5d62` |
| `NASA-SVS/4720/elevation` | [ldem_64_uint.tif](https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/ldem_64_uint.tif) | 530,934,146 expected | `0f40bce8b42864deddb6943a38474879e691d5b20647aa5e54c2612b23106499` expected from plugin pin |

The 16 ppd TIFF was copied from the repository. The two full-resolution colour TIFFs were
provided by the owner and moved from the local `LROC` folder into the SVS folder, their
publishing source.

The 64 ppd TIFF is still pending. The NASA transfer timed out before it finished. Save the
complete original in `NASA-SVS/4720/elevation` and verify it against the byte count and hash above.
The installed Atlas already has its converted 64 ppd cache.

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
