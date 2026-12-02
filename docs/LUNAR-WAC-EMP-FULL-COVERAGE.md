# WAC_EMP full-coverage download and validation plan

WAC_EMP adds colour and optional finer brightness detail across all eight equatorial sectors
and both polar caps. The Copernicus comparisons led to the WAC_EMP coverage below. Kaguya
remains a separate regional test.

## First-time installation

Open **Lunar Atlas → Photo → Base photo → WAC_EMP sector photos → Full set**. Choose
**304 ppd · colour + brightness detail** for the most detail or **152 ppd · colour** for a
smaller install. The 304 ppd option already includes the 152 ppd colour. A fresh install
requires up to 30.56 GiB of originals at 304 ppd (40 files) or 13.09 GiB at 152 ppd (30 files).
The full 304 ppd test produced 4.14 GiB of installed caches. The confirmation includes a
conservative allowance for free space while building.

### Let N.I.N.A. download and build

Choose **Download and build full set…** and review the transfer and free-space estimate before
confirming. N.I.N.A. reuses originals in the standard local locations and downloads any missing
bands from LROC. It verifies each original, applies the measured registration for those files,
and builds the offline image tiles one sector at a time. Any original already on your PC stays
in place. Temporary downloads are removed when the sector job ends. The Atlas uses the installed
tiles at deep zoom and renders the view for the selected date and lighting on demand.

Click **Base photo** again while the job runs to cancel. Completed sectors stay available. Run
the same action again to continue with the sectors that still need a cache. A sector whose
download was interrupted fetches its missing originals again.

### Import a collection you downloaded yourself

1. Use a matching repository checkout or extract the release’s **Source code (zip)**. The
   downloader reads the product catalogue included in that source tree. Run it from the
   source folder in PowerShell 7.

   ```powershell
   pwsh -NoProfile -File .\tools\Get-WacEmpSources.ps1 -All
   ```

2. The script creates the complete hierarchy under
   `Documents\Lunar Atlas Source Archive\LROC\WAC_EMP`, including
   `equatorial\E300N3150` and the other seven sector folders, `north-152`, `south-152`,
   `north-304` and `south-304`. Use `-Archive 'D:\Lunar Maps\WAC_EMP'` for another location.
   Add `-ColourOnly` to `-All` for the 152 ppd set, `-ListOnly` to check what is left,
   or `-LayoutOnly` to create the directories for files you download by hand. Keep each
   original `.IMG` filename. Rerunning the download skips verified originals and resumes
   partial transfers.
3. Back in the corresponding **Full set** tier in N.I.N.A., choose **Build full set from
   downloaded files…**, select the `WAC_EMP` root containing `equatorial` and the polar folders, and
   confirm once. The Atlas lists any missing or wrong-size originals for sectors it still needs
   to build. Once the layout check passes, it verifies the originals and builds each cache from
   that folder offline, and activates the installed WAC sectors when finished. The originals
   stay in the archive. For prebuilt caches, use the [cache transfer options](LUNAR-ATLAS-CACHE-TRANSFER.md).

### Install one sector

Under **WAC_EMP sector photos**, choose a coverage area and a tier. Use **Download and build
cache…** to fetch missing originals, or put the named files in the sector's default Documents
archive subfolders and choose **Verify and build cache…**. The sector menu also accepts named
originals directly in `%LOCALAPPDATA%\Unphased\lunar-atlas`. To create the standard archive
folders for manual placement, run `-All -LayoutOnly`. Use the full-set folder picker to
import from a custom archive root.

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

For an archive that already contains the original polar pilot files, the earlier
`-Remaining` mode still checks the 33 follow-on files sequentially.

```powershell
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Remaining -ListOnly
pwsh -NoProfile -File tools/Get-WacEmpSources.ps1 -Remaining
```

`-ListOnly` reads local names, lengths and completed headers and makes no network requests.
`-Remaining` checks all eight equatorial sectors and the south 304 ppd polar product. It reports
and skips completed files, resumes partial transfers, and continues to other files if one fails.
Rerun the same command to retry the failures. Run one downloader at a time against the archive.

Use the original PDS `.IMG` files in this table and preserve their published names. The
[project source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md) contains all 40 originals. The
Copernicus pilot used partial byte ranges. Sector installations use the full files.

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
download list for WAC_EMP colour plus red detail. The 64 ppd elevation original is a separate
item recorded in the [source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md#nasa-svs-base-photos-and-global-elevation).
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

The reports for all eight sectors are now in `artifacts/wac-emp-full/registration`. All eight
relative fits passed held-out checks. Their median residuals after correction were 0.08–0.20
152 ppd pixels. Against the 2019 NASA photo, all eight sectors had nominal median correlations
of 0.76–0.82. Residual shifts relative to the NASA texture were about half a 152 ppd pixel.
The absolute comparison with that texture is recorded in `sector-alignment-nasa.json`.

The first seam preflight compared opposing edge samples with nearby one-pixel steps in
eight-pixel strips. At the 0° meridian north of the equator and across the equator from
270–360°E, all checked pairs had valid samples. The median absolute step at the boundary
was 0.97–1.01 times the nearby step for the 152 ppd RGB bands and 0.99–1.20 times for
304 ppd red. The signed median remained within 0.00004 reflectance units. These checks
found no large brightness jump in the two raw boundaries. The converted, registered
seams still need a rendered check. Metrics are in
`artifacts/wac-emp-full/registration/initial-boundary-check.json`.

## Prepare and test local sector packages

To recheck the first-time 304 ppd import from the original archive, run the explicit
test below. It builds and validates the ten caches in a temporary directory, then checks
that a repeated import skips them.

```powershell
$env:UNPHASED_WAC_SOURCE_ARCHIVE = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarPolarPhotoTests.BuildsTheFullWacSetFromOneArchiveFolder'
```

On 2026-12-02, all 33 follow-on originals passed the local size and PDS product-ID checks. All ten
152 ppd colour packages and ten registered 304 ppd companion packages were prepared.
The originals stay in the [local source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md).

The 152 ppd sector converter uses one colour transform across all packages. It reads the published
IMGs as memory-mapped inputs and writes PNG tiles with a data-validity mask. Each archive records
the original product IDs, URLs, sizes and measured SHA-256 values. A measured hash is a replay
record. Compare it with a trusted expected digest where one is available. The local inventory
`artifacts/wac-emp-full/source-provenance.json` lists all 40 originals and 20 packages. The ten
152 ppd packages total 1.26 GiB, and the ten 304 ppd packages total 4.56 GiB. You can install by
area, and each 304 ppd package includes its area's colour so it can be used on its own.

For equatorial 304 ppd, the converter fits the red-band shift on alternating survey windows and
gates it on independent windows. The Copernicus sector's median held-out residual fell from 0.59
to 0.11 pixels on the 152 ppd grid. The fine red band's high-pass component transfers small-scale
brightness detail while preserving the 152 ppd colour and large-scale brightness. The detail fades
at sector edges and the underlying colour is used where fine red is invalid. The polar converter fits longitude-varying shifts in
latitude rings and checks separate longitudes. Rings at 64°, 68°, 72° and 76° passed in both caps. Higher
rings lacked reliable matches, so those areas use the native 152 ppd colour as the source. An
independent orientation comparison at ±65° against the NASA base gave median high-pass correlation
of 0.552 north and 0.579 south for the label orientation. Other rotations and mirrors were at most
0.013. The comparison is stored in `artifacts/wac-emp-full/registration/polar-orientation-nasa.json`.

After conversion, all eight longitude joins and four equatorial joins had a zero median brightness
step on the 8-bit tiles. Their mean absolute steps were 0.95–1.06 times the nearby interior steps.
The checks around ±60° found both shared data and stretches with missing edge pixels in the polar
products. The renderer feathers exposed edges to the base photo. Metrics are in
`artifacts/wac-emp-full/registration/converted-152-seams.json`.

The eight-scene render replay in `artifacts/wac-emp-full/benchmark-aaad1a84` used fixed 720 × 480
crops at about 100 m per projected pixel. Comparing 304 to 152 ppd at Copernicus gave 1.95× mean
horizontal adjacent-pixel contrast and a mean brightness change of −0.08 levels on the 8-bit
scale. The north-polar crop at 74° gave 1.36×. Hermite A gave 1.03× where native 152 ppd supplies
the source detail. These are rendered texture measurements. The full release-candidate replay
in `artifacts/wac-emp-full/benchmark-all-810bc8b5` imported all 20 packages and passed the same
eight scenes. The harness outputs paired photos, slope lighting, shadow composites and coverage
masks.

Run the converter from the repository root. Change `--sector` to another published product code
from the table above or to `P900N0000` / `P900S0000`. Polar 304 ppd performs its own registration.

```powershell
$wacArchive = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP'
$wacOutput = 'artifacts/wac-emp-full/overlays'
python tools/prepare-wac-emp-sector.py --archive $wacArchive --sector E300N3150 --ppd 152 --out $wacOutput
python tools/check-wac-emp-sector-registration.py --archive $wacArchive --sector E300N3150 --out artifacts/wac-emp-full/registration/E300N3150.json
python tools/prepare-wac-emp-sector.py --archive $wacArchive --sector E300N3150 --ppd 304 --registration artifacts/wac-emp-full/registration/E300N3150.json --out $wacOutput
```

In N.I.N.A. 0.11.16.0 Beta or later, open **Lunar Atlas → Photo → Base photo → WAC_EMP sector photos** and
select a coverage area and pitch. The sector menu looks for the published `.IMG` filenames in the
Documents source archive under `LROC/WAC_EMP`, and in `%LOCALAPPDATA%\Unphased\lunar-atlas`.
Choose **Verify and build cache** when the originals are present, or **Download and build cache**
to fetch missing files from LROC PDS. The confirmation lists the required files, transfer size and
free space. Existing originals stay in place. The native converter uses the measured hashes and
registration from `LunarWacRecipes.json`, then checks the staged cache before activating it.
See [first-time installation](#first-time-installation) for the full-set workflow.

In 0.11.15.0 and earlier sector builds, **Import local cache** accepted the prepared files under
`artifacts/wac-emp-full/overlays`. The filenames follow `wac-emp-<lowercase sector code>-<pitch>.tiles`,
using the codes in the download checklist and `p900n0000` / `p900s0000` for the caps. Those packages
are still fixtures for the renderer benchmark. Selecting a 304 ppd package also supplies 152 ppd colour
for the area. The renderer prefers the 304 ppd package where present and uses installed 152 ppd colour,
the existing north overlay, or the selected NASA photo for gaps. An explicitly selected Copernicus
photo still takes precedence around Copernicus. The sector layer activates at deep zoom and can be
turned off from the same menu while keeping its cached files.

Run the [sector benchmark plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-sector-plan.json)
to import the named archives into scratch space through the production importer and compare the selected
NASA photo, 152 ppd colour and best installed WAC tier at fixed geometry and illumination. Prepare
all 20 packages before invoking the full plan. A smaller replay can list just the packages used
by its scenes in `WacSectors`.

```powershell
$env:UNPHASED_LUNAR_BENCH_PLAN = (Resolve-Path tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-sector-plan.json).Path
$env:UNPHASED_LUNAR_BENCH_OVERLAYS = (Resolve-Path artifacts/wac-emp-full/overlays).Path
$env:UNPHASED_LUNAR_BENCH_OUTPUT = Join-Path $PWD ('artifacts/wac-emp-full/benchmark-' + [Guid]::NewGuid().ToString('N'))
dotnet test tests/UnphasedNina.Tests -c Release --filter 'FullyQualifiedName=UnphasedNina.Tests.Features.atlas.LunarRenderBenchmark.RenderLunarBenchmark'
```

## Explore the far side

Choose **Display mode → Globe view** for vector maps or **Globe photo** for the WAC layer.
Drag to rotate, Shift-drag to pan and scroll to zoom. **Fit** returns to the Earth-facing view
for the selected site and instant and restores the previous Atlas or Photo mode. Both globe
modes show the entire visible hemisphere without simulated shadows.

For a far-side test, open **Base photo → WAC_EMP sector photos → 0–60°N, 90–180°E → 304 ppd** and
build the cache in N.I.N.A. In 0.11.15.0, use `wac-emp-e300n1350-304.tiles` from
`artifacts/wac-emp-full/overlays` in the import dialog. Rotate to about 20°N, 140°E and zoom in so
the Atlas uses the WAC layer. The base photo fills uninstalled areas and supplies
the overview. The globe uses the same optional cache settings as Photo mode.
