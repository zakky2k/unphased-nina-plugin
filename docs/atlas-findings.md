# Lunar atlas - findings, corrections and gotchas

A running log of mistakes found in the atlas and how they were fixed, so the same trap
is not walked into twice. Two kinds of entry: dataset corrections (a coordinate or fact
that was wrong and what the sources actually say) and build gotchas (engineering
mistakes that cost time). The dataset itself lives in `assets/lunar-map.tsv.gz`; the
human-site rows that get merged into it come from `assets/landing-sites.tsv`.

## Dataset corrections

The human-footprint layer was researched in two passes. The first pass pulled
coordinates from secondary pages; the second pass cross-checked each entry against
NASA NSSDCA mission pages, the Wagner et al. impact table (Icarus 283, 92-103, table
as published 2025-08-13), and LROC featured-site posts. Everything below was wrong in
the first pass and corrected before the layer shipped in 0.9.2.0.

| Entry | Was | Is | Why it was wrong |
| --- | --- | --- | --- |
| **SLIM** | 2.5°S 45.5°E | **13.3°S 25.3°E** (Shioli crater, 13.3160 / 25.2510) | The first pass mixed SLIM up with a different mission's landing ellipse. The corrected point is the pinpoint touchdown inside Shioli, not an ellipse centre. |
| **Lunar Prospector** | (placed at SMART-1's site) | **87.7°S 42.0°E** implosion site | Two missions' end-of-life impacts were swapped. |
| **SMART-1** | Shackleton region | **34.4°S 46.2°W**, Lake of Excellence | Same swap as above; the crater named in mission pages is Lake of Excellence. |
| **GRAIL (Ebb & Flow)** | 2015 impact | **17 December 2012** | The 2015 mission ended before impact was ever attempted; the pair impacted in 2012 near Laudau. |
| **Beresheet** | (a point in the GRAIL region) | **32.6°N 19.35°E**, near Sinus Medii | Copy-paste neighbour from the sorted table, not the documented crash site. |
| **Luna 25** | (Chang'e 5 ascender's point) | **57.865°S 61.360°E**, crash | Another copy-paste neighbour; Luna 25 impacted south of Zagit. |
| **Apollo 12 S-IVB** | listed as a lunar impact | **removed** | The Apollo 12 S-IVB never hit the Moon; the point that was listed (-3.94 / -21.20) is the LM ascent stage's impact. Only the Apollo 13-17 S-IVBs were targeted and confirmed to impact. |
| **Zond "lunar impact"** | 32.6°S 65.6°E | **removed** | No Zond ever touched the Moon; that coordinate is a Pacific splashdown. |
| **Luna 23** | "crash" | **soft landing that tipped over** | It landed; the sampler failed. Kind corrected to Landing site, note kept. |

Deliberately **not** added, because no agency publishes coordinates for them: Apollo
11 and 16 LM ascent stages, Apollo 10 LM descent stage, the Apollo 15 subsatellite,
and the Apollo 11/12 S-IVBs. Guessing a point for those is how the SLIM error
happened, so a site earns its row only when a source states a position.

Odysseus (IM-1) stays at **84.905°S 12.903°E**: two independent sources agree on it,
over a third source's -80.1 / +1.4 which no other page corroborates.

Rule that came out of this: a site row cites its kind plus a position, and the second
pass is not optional. The SLIM fix is the poster child - a plausible coordinate is not
a checked one.

## Rebuilding the map archive from the original base

`assets/lunar-map.tsv.gz` is generated, not hand-edited: 66 human-site rows prepended
to the 9,428-row natural base (with six old IAU "Statio"/landing rows folded into the
site list, 67 sites total in the shipped archive). The rebuild must start from the
**pristine base**, not from whatever `lunar-map.tsv` a previous rebuild left in a temp
folder - one rebuild did exactly that and double-prepended the site rows. The safe
recipe:

```powershell
# 1. Decompress the base FROM GIT HEAD, never from a leftover temp copy
git -C <repo> show HEAD:assets/lunar-map.tsv.gz > $env:TEMP\base.gz
# decompress base.gz, drop the old 'Landing site' kind rows
# 2. Prepend the non-comment lines of assets/landing-sites.tsv
# 3. Join with `n, UTF-8 no BOM, trailing newline; recompress with GZipStream
```

Verify afterwards: zero duplicate names, zero site names colliding with base features,
row count = base + sites.

## Build gotchas

- **WPF TextBlock has no `IsSelectionEnabled`.** The obvious way to make the cursor
  readout selectable is a TextBlock property that does not exist: XAML compiles to
  MC3072 for both `IsSelectionEnabled` and the fully qualified form, and reflection
  over PresentationFramework (net8) confirms there is no such dependency property. The
  pattern that works is a read-only borderless transparent TextBox; selectability is
  gated per group by the ControlGroup `StatusSelectable` property so the box only
  joins the tab order where a human actually clicks into it.
- **TextBox.Text binds TwoWay by default.** Pointing one at a read-only view-model
  property (`AtlasConsoleRa` and friends) throws `InvalidOperationException` at
  runtime. Every console binding needs `Mode=OneWay` written out.
- **Edits from a previous session must be grep-verified before being trusted.** Twice
  a summary claimed the view-side wiring for a new setting was done, and the call
  sites were still the old signature (build error CS7036 on `SetOverlays`). Grep the
  actual lines first.
- **Photo-mode hit tests need a live rect, not a stale click point.** After a re-fit
  the stored click pixel belongs to the old geometry; recompute from the current Disc
  rect or selections land off by the fit delta.
- **Never mutate layout from inside a layout callback.** When the overlay toggles moved
  onto the console's status row, the first attempt positioned them by reading the status
  box's `ActualWidth` and re-setting a margin from a `SizeChanged` handler. Twelve tests
  broke in places with no conceivable connection - calendars blank, DatePicker bindings
  dead, status readouts empty - because changing a layout property during the layout pass
  quietly unseated binding application in other groups' controls. The fix was to drop the
  callback entirely: the accessory offset is computed once from the static `StatusWidth`
  property (115 + 5), which the accessory requires by design.
- **Static status widths beat content-sized ones for jittering readouts.** The cursor
  box now measures 115 DIP: the widest string the `0.00°N 0.00°E` format can print
  ("90.00°S 180.00°W", 95.95 DIP at 12-point Segoe UI, measured with FormattedText)
  plus 12 DIP padding, 2 DIP outline and a 5 DIP buffer. Measured once, never jitters
  again - and the overlay toggles share that row, parked 5 DIP past the box border by
  the ControlGroup accessory hook.
