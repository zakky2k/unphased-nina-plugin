# Design probes

Three comparisons that settled a design decision. They were scratch folders in
the Strata workspace and are imported here because the render outputs and the
patches exist nowhere else.

- `atlas-heldout-2119/` — `atlas-work.patch` plus snapshots of the files it
  touched (`LunarAtlasView.xaml`, its code-behind, `LunarShadowRelief.cs`, and
  two test files). The heldout-frame comparison for the atlas at 2119 m.
- `designprobe/` — `mockup.py` and the SVGs it produced (`band-palette.svg`,
  `chart-prague.svg`, `chart-summer.svg`, `chart-sydney.svg`, `mockup.html`)
  for the planner chart palette and layouts across seasons and sites.
- `shadow-relief-ab/` — `rib-raw.png` against `rib-sharp-0.5.png`,
  `rib-sharp-1.png` and `rib-smooth-2.png`, with `metrics.txt` and
  `rim-metrics.txt`. The smoothing-strength A/B that chose the shadow-relief
  filter radius.
