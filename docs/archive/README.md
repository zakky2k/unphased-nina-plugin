# Workspace archive

Material that used to sit loose in `Documents\Strata\Workspace`, outside any
repository, and that nothing else on this machine or on GitHub held. It was
copied in here on 2 December 2026, immediately before that workspace was
cleaned out. Each copy was checked against its source by SHA-256.

| Folder | What it is |
|---|---|
| `2026-11-30-planner-icon/` | The superseded crescent-mark design of the Imaging tab icon and the 23 assertions that went with it. They were never committed: no commit in this repository's history contains `moonOutline` or the assertion texts, so these two `.bak` files were the only copies. HEAD's current mark replaced this design; the files are kept as design history, not as a build input. |
| `release-drafts/` | Draft release notes (`release-0.*.md`, 15), commit-message drafts (`commit-*.txt`, 19; `msg-*.txt`, 6), the pre-bump `Plugin.props.before-0.10.2.2`, and `changelog-0.11.8.9-head.md`. The text that shipped is in `CHANGELOG.md` and the GitHub releases; these are the working drafts, kept so the wording trail survives. |
| `design-probes/` | Three design investigations, described in their own READMEs: `atlas-heldout-2119/` (a patch plus source snapshots of the heldout atlas comparison), `designprobe/` (SVG chart mockups and the script that generated them), `shadow-relief-ab/` (shadow-relief smoothing renders and their metrics). |
| `../measurements/lola-polar/` | Captured run logs (`crosscheck.txt`, `hillshade.txt`, `zoom3.txt`) from the LOLA polar-cap comparisons; the raw numbers behind the measurements quoted in the lunar docs. |
| `../data/lunar-sites/` | `lunar_sites_dataset.csv` and `.txt`, a hand-curated site list (`name,lat_deg_N,lon_deg_E,year,kind,note`) covering Apollo landings and similar landmarks. Referenced by nothing in either repository, which is why it needed a home. |

Nothing here is compiled or referenced by the build.
