# WAC_EMP north polar colour pilot - handoff

Started 2026-12-01. Last updated 2026-12-02 after the independent registration check and Desktop replay.

Working the plan in [LUNAR-WAC-EMP-PILOT.md](LUNAR-WAC-EMP-PILOT.md): pilot 152 ppd WAC_EMP polar
colour through the render harness with terrain and shadows held fixed. That plan is the spec; this
file records what has actually been measured and built so far, and what is still open. A new
session can pick up from here without re-deriving anything.

Repo: `C:/Users/zakfo/Documents/unphased-nina-plugin`. Nothing in this pilot is committed yet.
Artifacts live in `artifacts/wac-emp-north-152/` (gitignored).

## Continuation after the review

- The three canonical files were verified against the hashes below. The earlier origin search is
  diagnostic only. Its peak choices clustered at the search limits even under wrong orientations.
  The new conversion uses edge-coordinate origin **4655.0, 4655.0** from the label offsets with the
  measured north orientation. Python and C# now use the same half-pixel convention for WAC samples.
  The independent reference results below leave cross-product registration at subpixel accuracy unverified.
- The converter now stores 8-bit sRGB with an explicit RGB validity mask. The renderer blends sources
  in linear light and preserves the exact base result at zero contribution. A north-only cache is
  excluded from the south. The benchmark records the overlay manifest, same-base differences, and
  contribution over on-disc pixels. It times photo rendering separately from diagnostic collection.
- The [pilot plan](../tests/UnphasedNina.Tests/Features/atlas/lunar-wac-emp-pilot-plan.json) now defines
  the two Hermite views, a 70°N transition crop and the Copernicus control.
- Conversion completed to 361 tiles and 92,834,000 bytes. The overlap contributed 359,771 matched
  samples. Six focused tests passed, including a tested tile boundary, missing tap and opposite
  hemisphere. The matched real-data run completed in `artifacts/wac-emp-north-152/benchmark`.
- The grazing Hermite pair completed. WAC contributes to 284,246 of 324,903 visible pixels
  (87.5%). The preview is `artifacts/wac-emp-north-152/hermite-first-look.png`. Both variants
  share the same shadow mask.

### Matched Desktop results

| Scene | On-disc pixels with some WAC colour | Median photo + slope, base → overlay |
|---|---:|---:|
| Hermite A, grazing Sun | 87.49% | 339 → 368 ms |
| Hermite A, higher Sun | 65.08% | 469 → 540 ms |
| 70°N transition | 60.06% | 293 → 443 ms |
| Copernicus control | 0% | 98 → 100 ms |

The WAC images show additional structure in the unlit layer. It is still visible in some lit ground
in the final composites, with a much smaller overall effect once the shadows are applied. Holes
remain prominent in the contribution map near the limb. The transition crop shows a broad change
in texture across the ramp and no sharp latitude seam at contact-sheet scale. Both Hermite dates
use different observer angles, so the coverage percentages describe their visible crops. They
are separate from the valid fraction of any latitude band in the original source.

Verified decoded Copernicus photo, slope and composite PNGs are pixel-identical. The harness asserts
zero-weight photo pixels match in every scene and reuses the same cast-shadow mask within each pair.
Durations omit export and coverage diagnostics. Payload hashes and summary metrics are in
`artifacts/wac-emp-north-152/pilot-audit.json`. The two comparison sheets are
`comparison-photo.png` and `comparison-fine-edges.png` under the same directory.

The documented converter command replayed from fresh state into `cache-replay`. All 361 PNG tile
payloads matched, and the replay sidecar matched the benchmark's captured sidecar apart from the
write time. Use `cache-replay` to reproduce these results. The exploratory `cache` directory was
updated during the run and its present sidecar points to a different origin. The benchmark kept
its input isolated in scratch. The full Release suite passed 44 core and 258 plugin tests.

### Independent north registration and Desktop replay

The independent check is complete. It found a repeatable local row offset in two NAC windows and
insufficient evidence for a single cap-wide correction. Keep the PDS-derived edge-coordinate origin
at **(4655.0, 4655.0)** for the Desktop pilot. The location-dependent offsets and Hermite A's limited
usable overlap leave subpixel agreement open. See the [method and replay commands](LUNAR-WAC-EMP-PILOT.md#independent-registration).

| Test patch | NAC at 66.9 m/px, (column, row) | NAC at 33.4 m/px, (column, row) | Chang’e-2 at 66.9 m/px, (column, row) |
|---|---:|---:|---:|
| 86.26° N, 133° E | (+0.19, −0.17) | (+0.23, +0.03) | (−0.54, −1.06) |
| 86.06° N, 171° E | (−0.36, +0.72) | Unstable fit | (−0.39, −0.39), weak |
| 87.56° N, 214° E | (−0.50, +0.95) | (−0.35, +0.95) | Peak at search limit |
| 87.46° N, 252° E | (−0.06, +0.90) | (−0.05, +1.16) | Peak at search limit |
| Hermite A | Insufficient overlap | Insufficient overlap | Insufficient overlap |

These are WAC pixels to add to the origin, at 200 m per pixel. The table shows the 17-pixel
high-pass edge result for representative sites. The JSON reports include all eight windows,
both edge filters, brightness scores, a narrower search sensitivity check, overlap counts and
tile hashes. The two NAC sampling levels use the same underlying mosaic. Chang’e-2 is a separate
sensor comparison and has its own registration and source lighting. It supplies no confirmation
of a +1 row correction. Unstable peaks and search-limit peaks offer no position measurement.
For Hermite A, 38% of the WAC patch contains red data, but the ±5-pixel edge search has zero
samples in its fixed common mask. Narrowing to ±2 pixels yields at most 131, below the 500
sample minimum. A close match there would require more usable common ground or independently measured rims.

The Desktop production-renderer harness passed all four views using the documented origin.
On the replay, median photo + slope took 199 → 219 ms at grazing Hermite, 310 → 335 ms at
higher-Sun Hermite, 283 → 417 ms at the transition and 93 → 96 ms at Copernicus. The overlay still
contributed to the same pixel counts as the earlier run and Copernicus stayed byte-identical.
Measured shadow time at grazing Hermite was 6.63 s and the WAC variants shared that mask.
Seven focused polar-photo tests also passed. Replay output is in
`artifacts/wac-emp-north-152/desktop-registration-replay`.

The north overlay is selectable in the harness and is integrated in the 0.11.12.0 Beta.
The Base photo menu can download and convert the public originals, or import a prepared archive.
Import verifies its embedded manifest and all 361 tiles. The plugin
remembers the independent on/off selection. Import stages a temporary file before replacing the
installed copy. A real archive test verified import and removal, and an intentionally incomplete
replacement was rejected without replacing the good copy. The harness still uses the original
archive and sidecar together so alternate registration experiments remain isolated.

The owner confirmed a clear improvement in polar detail in N.I.N.A. and approved
north polar colour for the same release on all supported machines.
The south RGB and north 304 ppd labels were
read using small range requests. The [next-source plan](LUNAR-WAC-EMP-PILOT.md#prepare-the-next-sources)
lists the download order and how each source will be checked.

## Earlier investigation

The numbered sections below preserve the pilot's earlier state, including superseded
implementation details.

## 1. Sources - done

Three canonical PDS3 IMG products, each 346,890,624 bytes (9313 records x 37,248 bytes):

| Band | Product | SHA-256 |
| --- | --- | --- |
| 643 nm -> red | `WAC_EMP_643NM_P900N0000_152P` | `32A6D6F4AA6BB3FE6D7A4797FFB0DD7928CEB3C34BD4ECFC725A4CEA3D0359F4` |
| 566 nm -> green | `WAC_EMP_566NM_P900N0000_152P` | `EEB92E224EF12C90199700F4478D94ED70D40F5E7A550FE2F5476267714E0103` |
| 415 nm -> blue | `WAC_EMP_415NM_P900N0000_152P` | `A1ACF452F4361C8F30600BA69D9E3CA33B21A0DAA32628296D59BBF045DD631A` |

The originals are in `LROC/WAC_EMP/north-152` under the [local source archive](LUNAR-ATLAS-SOURCE-ARCHIVE.md).
The `pds.lroc.im-ldi.com` URLs in the plan answer
with a 302; the working form is
`https://pds.mcp.nasa.gov/data/store/img/lunar_reconnaissance_orbiter/pds4/lroc/lro-l-lroc-5-rdr/LROLRC_2001/DATA/MDR/WAC_EMP/<PRODUCT>.IMG`
and needs `curl -L`.

Label facts, identical for all three: `FIXED_LENGTH`, `RECORD_BYTES 37248`, `FILE_RECORDS 9313`,
`^IMAGE = 2` (data starts at byte 37,248), `PC_REAL` little-endian float32, 9312 x 9312,
`MAP_PROJECTION_TYPE POLAR STEREOGRAPHIC`, planetocentric, A = B = C = 1737.4 km, `CENTER_LAT 90`,
`CENTER_LON 0`, `MAP_ROTATION 0`, `MAP_RESOLUTION 151.61675212075` px/deg, `MAP_SCALE 0.2` km/px,
`MINIMUM_LATITUDE 60`, `MAXIMUM_LATITUDE 90`, `MINIMUM_LONGITUDE 0` / `MAXIMUM_LONGITUDE 360`,
`SAMPLE_PROJECTION_OFFSET = LINE_PROJECTION_OFFSET = 4654.5`, version `V1.3`, product created
2025-04-23T21:59:36, bandwidth 23 nm. Special values to reject: `0xFF7FFFFB` null, `FC` low
representation, `FD` low instrument, `FE` high instrument, `FF` high representation.

**The one open georeferencing question.** The label's projection offset reads 4654.5, while the
plain "sample i covers [i, i+1)" index rule puts the pole at 4655.5. That is one pixel, 200 m. At the
pilot zoom a screen mask pixel is about 113 m, so it matters. Section 3 says how it is being settled.

## 2. Tooling - done, working

`tools/prepare-wac-emp-polar.py`, four stages: `inspect`, `register`, `match`, `convert`. Reads the
PDS3 label for scale/offset/coverage rather than hard-coding them, memmaps the float32 band, builds a
valid-data mask (label special values and non-finite excluded), and per band records a reference white
from per-512-row-chunk p99.9 so the store step is one pass.

Run from the repo root:

```powershell
$root = 'C:/Users/zakfo/Documents/unphased-nina-plugin'
$northSources = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/LROC/WAC_EMP/north-152'
python "$root/tools/prepare-wac-emp-polar.py" --sources "$northSources" `
  --stages inspect,register `
  --report "$root/artifacts/wac-emp-north-152/report-inspect.json" `
  --state "$root/artifacts/wac-emp-north-152/state.json" `
  --previews "$root/artifacts/wac-emp-north-152/previews"
# then, once state.json carries orientation + centre + whites + gains:
python "$root/tools/prepare-wac-emp-polar.py" --sources "$northSources" `
  --stages match --report .../report-match.json --state .../state.json
python "$root/tools/prepare-wac-emp-polar.py" --sources "$northSources" `
  --stages convert --out "$root/artifacts/wac-emp-north-152/cache" --key wac-emp-north-152 `
  --report .../report-convert.json --state .../state.json
```

Only `numpy` and `PIL` are needed; both are installed (Python 3.13.17). No scipy, and none is used.

## 3. Registration - orientation settled, pixel origin in flight

The mosaic grid is planetocentric polar stereographic with longitude 180 on the near edge, i.e. the
same convention the existing `LolaPolarGrid.PolarCap.Pixel` / `LunarPolarTerrain` code already uses.
That was verified, not assumed, by testing all eight dihedral orientations two independent ways.

**Against the installed base mosaic: not usable.** Correlating WAC 643 nm albedo against the
`color-2025-full.tiles` cache over latitude >= 72.5 (364,631 samples, stride 6) gives a best of
`+0.114` for `rot-180` and `|r| <= 0.02` for the other seven. Sampling the installed photo cache by
latitude (2-degree bins, 60-90 N) shows means around 199-213 with standard deviations 8-22 and no
discontinuity at 70 degrees. So the polar part of the installed mosaic does carry smooth large-scale
structure, but nothing that correlates with WAC detail; it cannot validate polar registration. Note
this refines the earlier "albedo fill past 70 degrees" claim: it is not a flat fill, it is a
low-detail albedo synthesis. LOLA terrain is the only independent polar reference available locally,
which is what the plan already said to use.

**Against LOLA terrain: decisive.** `matched_filter_registration` ring-filters both fields (annulus
matched filter at radii 8/16/32/64 px, i.e. 1.6-12.8 km rims, after a 19.2 km high-pass) and averages
the four correlations. LOLA reference: `C:/Users/zakfo/Documents/Lunar Atlas Source Archive/LOLA/PDS/polar/120m/ldem_75n_120m.img`
(the workspace copy under `Strata/Workspace/lola-polar/` was removed on 2 Dec 2026; the archived file is SHA-256 identical)
(7624^2 int16, 120 m, half-metre units). Window: 2048 x 2048 WAC pixels centred on Hermite A
(87.9403 N, 51.0219 W). At zero shift:

| orientation | score |
| --- | --- |
| **identity** | **+0.1663** |
| rot-270 | +0.0149 |
| mirror-x | +0.0137 |
| rot-90 | +0.0077 |
| mirror-y | -0.0014 |
| rot-180 | -0.0002 |
| mirror-antidiagonal | -0.0002 |
| mirror-diagonal | -0.0059 |

An order of magnitude margin, so the orientation is `identity`: no rotation, no mirror, relative to
the convention the polar terrain code already uses. An earlier weaker metric (LOLA slope-energy
against WAC albedo gradient energy) had picked `mirror-diagonal` on noise; it has been replaced.

**Pixel origin: not settled yet.** The whole-pixel shift scan is flat, which is why it is not a
usable measurement of the 4654.5 vs 4655.5 question: Hermite A `+0.1663 -> +0.1663` (best shift at
the scan edge), Peary `0.1572 -> 0.1625` at `[+4, -6]`, Rozhenov `0.1533 -> 0.1533` at `[+6, -6]`.
The 70 N "transition" window is outside the LOLA cap - the cap starts at 75 N - so it is now excluded
from any fit and only used for previews. `crater_offsets` replaces the single-window scan: it detects
rims in the LOLA ring response, finds where each detected rim lands in the WAC ring response over a
+-10 px search, and reports median, mode, spread and the fraction at zero shift, so the centre is fit
from hundreds of craters instead of one window. Last run (2026-12-02 08:06) is in the background
writing `artifacts/wac-emp-north-152/register-log.txt` and `report-inspect.json`.

Supporting changes already in the script: `Geometry` carries `centreColumn` and `centreRow`
separately, and `as_dict()` now writes the 2x2 matrix into the sidecar so the C# sampler never
duplicates the dihedral table. `alignment_preview` writes side-by-side PNGs (left: LOLA hillshade at
Sun altitude 2 degrees, right: WAC 643 nm albedo, same ground, same convention) for Hermite A, Peary
and Rozhenov - a visual check of the same conclusion.

## 4. Store format - decided, deviating from the plan in one place

`<key>.tiles` is a ZIP of 512-px **RGBA PNG** tiles named `col-row`, plus `<key>.json` beside it
(format `unphased-polar-photo-v1`). Alpha is the all-three-bands-valid mask: colour is only stored
where red, green and blue all carry a real sample, so no band ever gets a hole filled with a
neighbour from a different band. The sidecar carries the grid (size, scale, centreColumn, centreRow,
orientation name, matrix, north), `coverageLatitudeDegrees` (from the label, 60),
`blendFromDegrees` 68 / `blendToDegrees` 72, the band map, the sample encoding, the colour-match
gains, the source hashes/URLs/citation and the valid-RGB coverage fraction.

**Deviation to report to the user.** The plan says "blend in linear light". The pilot instead stores
WAC samples already in the same 8-bit display-encoded space as the existing photo caches (gamma 2.2
applied at conversion against a per-band reference white, recorded in the sidecar) and blends there.
Reason: the production sampler ends in `tone[(byte)sample] * light`, so blending at that point keeps
the zero-weight control byte-identical to the current NASA path, which is what makes the Copernicus
control a real assertion instead of an approximation. Per-channel gains are applied at sample time,
not baked in, so the colour match can be retuned without reconverting 1740 tiles.

## 5. Production code - reader written, renderer hook in progress

Written, not yet compiled: `src/UnphasedNina/Features/atlas/LunarPolarPhoto.cs`. Sidecar parse with
format/version and grid sanity checks; `TryOpen(key)` returns null when the pair is simply not
installed, `OpenRequired(key)` throws with the remedy in the message (the benchmark's missing-source
convention); ZIP + PNG decode to straight-alpha `Bgra32` words with a 16-tile LRU; `TrySample(lat, lon)`
projects with the sidecar's matrix and scale, returns false outside the covered latitudes, bilinear
over the grid where sample i covers [i, i+1) with its centre at i + 0.5, drops taps that are outside
the grid or inside a hole and renormalises the survivors so the patch fades out around holes instead
of stepping to the mosaic; multiplies by the latitude `SmoothStep` from 68 to 72 degrees; applies the
gains; `Description` is the one-line source string for the run report.

`RenderWithSlopeLighting` and `RenderPhoto` are being extended with `LunarPolarPhoto polarPhoto = null`
and `byte[] polarContribution = null` at the end of the parameter list, so every existing call site is
unchanged. The pixel loop needs `RawSample` (the same bilinear arithmetic as `SampleColor`, before the
tone LUT) for both the texture and the tiles path, then one blended write
`(byte)(tone[(byte)(raw * (1 - w) + wac * w)] * light)`. At `w == 0` that is arithmetically the same
bytes as today, which the existing `DefaultBenchmarkPolicyMatchesProduction` style assertion will
prove on the Copernicus control. `polarContribution[index]` gets the effective weight as grey across
RGB with alpha 255, which the fixture exports as the WAC-contribution map.

## 6. Still to do, in order

1. Finish the renderer blend and build: `dotnet build`, then the five focused atlas/benchmark tests.
2. Benchmark fixture (`tests/.../LunarRenderBenchmark.cs`): plan gains an overlay key per photo
   variant; `LunarPolarPhoto.OpenRequired` as preflight so a missing pilot cache is a hard error,
   never a silent fallback; input fingerprints (source SHA-256 from the sidecar, cache entry
   sizes/mtimes from `unphased.json`) written into `run.json`; export the contribution map; time the
   photo path and cache preparation separately from the mask/shadow work.
3. Synthetic polar fixture tests before the real-data run: channel order, pixel-centre registration
   round trip, tile-edge sampling, invalid-tap renormalisation, outside-cap fallback, and the
   byte-identical zero-weight control against a render with no overlay.
4. Matched views. Held fixed everywhere: 64 ppd DEM, LOLA 120 m caps, 5 km fine march plus edges,
   north-up, contrast 1.25, shadow strength 0.7, 1024 x 640, three warm timed renders per variant.
   Anchor view as before: 2027-03-18 19:00 UTC, Prague observer, 87.9403 N, 51.0219 W, 4,800 %.
   Second lighting on the same crop, measured from the ephemeris: **2026-06-04 11:15 UTC**, Sun
   altitude 3.61 degrees, azimuth 178.34 degrees, observer altitude 5.58 degrees, Prague-visible.
   (Alternative if that date is inconvenient: 2027-04-25 13:00 UTC, 3.60 degrees, 180.38 degrees,
   6.51 degrees. The maximum Sun altitude reachable at 87.9403 N in 2026-2028 is about 3.61 degrees,
   because Hermite A is 2.06 degrees from the pole, so there is no higher-Sun option to chase.)
   Plus the 70 N transition crop near the fill boundary, and the Copernicus control which must come
   out byte-identical with the overlay installed.
5. Run it, look at the images, write the findings into the plan file and `HANDOFF.md`: sharpness at
   the same Sun angle, shadow-mask agreement, render cost, artefacts near holes and at the seam,
   colour-match continuity at 68-72 degrees.

## 7. Context for the numbers that follow

Prior benchmark results, for comparison: Hermite A shadow-mask medians at 1024 x 640 - global 64 ppd
only 2.54/4.48/3.90 s; LOLA 120 m 4.69/7.20/6.64 s; LOLA 60 m 4.98/9.33/7.37 s (coarse+edges /
5 km fine+edges / 2.5 km fine+edges). Caps off -> 120 m moved 19 % of composite pixels by >= 16
levels; 120 -> 60 m moved 4.5 % for +30 % shadow time. Reference crop mean mask error 31.27 (coarse)
-> 5.47 (5 km) -> 5.93 (2.5 km) alpha levels against a 25 m march. Copernicus identical for every cap
choice. MeLE unmeasured.

Installed caches: `%LOCALAPPDATA%\Unphased\lunar-atlas` - `color-2025-full.tiles` (27,360 x 13,680,
54 x 27 tiles of 512, JPEG q92), `color-2019-full.tiles`, `elevation-64.tiles`, `elevation-16.zlib`,
`polar-120n/s`, `polar-60n/s`. The benchmark copies requested caches into scratch; installed settings
are never touched.
