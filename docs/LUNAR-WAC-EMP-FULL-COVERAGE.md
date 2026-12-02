# WAC_EMP full-coverage download and validation plan

The user approved the Copernicus views in N.I.N.A. Continue with WAC_EMP colour and 304 ppd
brightness detail across the Moon. Park Kaguya after the useful regional test. The published
Atlas still has north polar colour and the opt-in Copernicus test. Wider coverage is planned work.

## Download checklist

The local WAC_EMP archive contains `WAC_EMP_Download_Checklist.html`. Open it from File Explorer
in a regular browser. It provides the LROC product pages as well as direct IMG links.
The [PowerShell downloader](../tools/Get-WacEmpSources.ps1) is also available for a direct
transfer into the archive. From the repository root, run:

```powershell
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Sector E300N3150
```

Add `-CheckOnly` to verify the PDS header and byte count with an 8 KiB request per file.
Completed downloads retain their published filenames. The script prints a SHA-256 after
checking the file length and product ID, and rerunning the same command resumes partial files.

After the current downloader exits, run the remaining sectors sequentially:

```powershell
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Remaining -ListOnly
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Remaining
```

`-ListOnly` reads local names, lengths and completed headers and makes no network requests.
`-Remaining` checks all eight equatorial sectors and the south 304 ppd polar product. It reports
and skips completed files, resumes partial transfers, and continues to other files if one fails.
Rerun the same command to retry the failures. Run one downloader at a time against the archive.

Use the original PDS `.IMG` files in this table and preserve their published names. The three
north 152 ppd bands, three south 152 ppd bands and north 304 ppd red are already in the
[local source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md). Copernicus used partial byte ranges.
Acquire the original files below before preparing the full sector.

| Coverage | Sector folder | 152 ppd red | 152 ppd green | 152 ppd blue | 304 ppd detail |
|---|---|---|---|---|---|
| 0–60°N, 270–360°E | `E300N3150` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N3150_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300N3150_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300N3150_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N3150_304P.IMG) |
| 0–60°N, 0–90°E | `E300N0450` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N0450_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300N0450_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300N0450_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N0450_304P.IMG) |
| 0–60°S, 270–360°E | `E300S3150` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S3150_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300S3150_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300S3150_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S3150_304P.IMG) |
| 0–60°S, 0–90°E | `E300S0450` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S0450_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300S0450_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300S0450_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S0450_304P.IMG) |
| 0–60°N, 90–180°E | `E300N1350` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N1350_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300N1350_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300N1350_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N1350_304P.IMG) |
| 0–60°N, 180–270°E | `E300N2250` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N2250_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300N2250_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300N2250_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300N2250_304P.IMG) |
| 0–60°S, 90–180°E | `E300S1350` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S1350_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300S1350_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300S1350_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S1350_304P.IMG) |
| 0–60°S, 180–270°E | `E300S2250` | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S2250_152P.IMG) | [Green IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_566NM_E300S2250_152P.IMG) | [Blue IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_415NM_E300S2250_152P.IMG) | [Red IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_E300S2250_304P.IMG) |

Save each row in `LROC/WAC_EMP/equatorial/<sector folder>` under the local archive. Start with
`E300N3150` for Copernicus. Those four originals allow a full-sector converter and application
test while the rest download. Give the three other near-side sectors priority after it.
For the southern cap, save
[WAC_EMP_643NM_P900S0000_304P.IMG](https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/WAC_EMP_643NM_P900S0000_304P.IMG)
in `LROC/WAC_EMP/south-304`.

| Remaining product group | Files | Expected bytes per file |
|---|---:|---:|
| Eight equatorial and mid-latitude RGB sectors | 24 | 499,101,120 |
| Eight equatorial and mid-latitude red-detail sectors | 8 | 1,996,295,040 |
| South polar red detail | 1 | 1,394,200,920 |
| **Total** | **33** | **29,342,988,120 bytes combined (27.33 GiB)** |

A PDS range survey confirmed each of these 33 product IDs and byte counts. The raw label windows
and manifest are in `artifacts/wac-emp-full/survey`. Measure and record full-file SHA-256 after
download. The size of an archive file alone does not verify its content. This is the complete
download list for WAC_EMP colour plus red detail. The pending 64 ppd elevation original is
a separate archive item. The experiment already has a converted 64 ppd elevation cache.
These products provide full geographic tile coverage. Invalid pixels can still occur and use
the existing imagery fallback.

The four `E300N3150` originals are now archived. Their lengths and embedded product IDs passed
local validation, and the downloader skipped all four on replay. The recorded SHA-256 values are
below. After this batch, 29 files totaling 24.07 GiB remain.

| Original | SHA-256 |
|---|---|
| `WAC_EMP_643NM_E300N3150_152P.IMG` | `8790c49a1a58d6d30e65cad7055d7542fce48295d2bc3351ecf9b5dbe64ee1e2` |
| `WAC_EMP_566NM_E300N3150_152P.IMG` | `03e7a3a4ee4b9dd9eaddfa022d682ac58da0ceb38d610a7ce08ce19594368653` |
| `WAC_EMP_415NM_E300N3150_152P.IMG` | `35a9bd052c76c8077f4425aebb9cde66e8ea6617709d400512d553b146d3aa7a` |
| `WAC_EMP_643NM_E300N3150_304P.IMG` | `b211219cb41aa23572435763a470ff2a94e77a1876383d1a7dc74d5007762908` |

## Registration and seams

1. Read each PDS label and unify pixel-centre conventions. Use the equirectangular transforms
   for the eight sectors and the separate polar stereographic transforms for the caps.
   The 33-label survey found matching geometry for the three 152 ppd bands within each
   sector. It also found that the 152 ppd equirectangular offsets differ by one source pixel
   per axis from the centres implied by their stated bounds. The 304 ppd labels match those
   bounds within rounding. Test both 152 ppd interpretations against real features before
   choosing one. This can explain part of a relative shift.
2. Measure signed-gradient correlation between 152 and 304 ppd red on fixed valid support,
   then refine only well-supported interior peaks. The two Copernicus windows gave about
   (−1.34, −1.54) in 152 ppd column and row units. A new spot check on the archived north
   cap had strong matches at 72°N, 75°N and 78°N, with peak correlation of 0.75–0.82.
   The fractional offsets across those paired windows ranged from −1.78 to −0.61 columns
   and −1.74 to −0.22 rows. Windows at 81°N and higher were weaker, with peaks below 0.38.
   The values describe fine sampling positions relative to the label transform. They do
   not support a single correction for the cap or for the Moon. Replay with
   `tools/check-wac-emp-polar-red-registration.py`. The current result is
   `artifacts/wac-emp-full/north-polar-red-registration.json`.
3. Fit one sector transform first and retain spatially separate validation windows. Check
   absolute alignment with controlled imagery or terrain features. If residuals vary by
   location, use a smooth correction only where held-out features support it. Where data
   are sparse or a match is ambiguous, keep 152 ppd colour. Confirm the southern polar
   orientation independently of the relative alignment between its two WAC resolutions.
4. Check rendered boundaries at the four longitude seams, the equator and both polar
   transitions. Assess geometry, brightness, and valid-pixel fallback together. Add
   304 ppd detail as controlled brightness modulation of the 152 ppd colour. Evaluate
   the same views with the detail off and on, including a change in simulated Sun angle.
5. Keep the end-user choice optional in the same N.I.N.A. plugin. Prepare per-sector
   tiled caches and read visible tiles at the required level instead of decoding a
   full-resolution globe. Measure conversion time, working storage, installed cache
   size and first-pan cost before setting the download dialog estimates. Preserve the
   existing base photo for missing or uninstalled areas and keep terrain independent.

## Initial registration on the full-sector originals

The archive had three complete sectors when this pass started. Each sector was measured
in nine geographic windows with two half-window measurements each. All 18 matches per
sector had peak correlation above 0.60 and an interior subpixel fit. This pass compares
red at 152 and 304 ppd. The RGB companions are checked for matching label geometry.

| Sector | Median residual with PDS-labelled origin, 152 ppd pixels | Median residual with stated-bounds origin | Zero-shift correlation, label → bounds |
|---|---:|---:|---:|
| `E300N3150` (Copernicus) | (−1.46, −1.54) | (−0.46, −0.54) | 0.181 → 0.711 |
| `E300N0450` | (−1.57, −1.57) | (−0.57, −0.57) | 0.269 → 0.717 |
| `E300S3150` | (−1.55, −1.55) | (−0.55, −0.55) | 0.203 → 0.734 |

Using pixel centres derived from the stated bounds removes one pixel of median offset
along each axis. A residual remains and varies by window. The measurements confirm a
relative shift between WAC resolutions. The next check is absolute alignment against
controlled reference features and the seams between assembled tiles.

Use the full-sector originals in the archive and replay a single sector with:

```powershell
$archive = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'
python tools/check-wac-emp-sector-registration.py --archive $archive --sector E300N3150 --out artifacts/wac-emp-full/registration/E300N3150.json
```

The three reports are in `artifacts/wac-emp-full/registration`. No source downloads are needed
to replay these three sectors, and partial download files are excluded.
