# Lunar sites dataset

`lunar_sites_dataset.csv` (and the same rows as `.txt`) is a hand-curated list
of lunar landmarks: Apollo landing sites and comparable surface features.

Columns: `name`, `lat_deg_N`, `lon_deg_E`, `year`, `kind`, `note` — latitude
north positive, longitude east positive, `kind` one of `landing` and similar,
`note` the latin site name (for example `Mare Tranquillitatis, Statio
Tranquillitatis` for Apollo 11 LM).

It sat loose in the Strata workspace and no code in this repository or in
AstroScripts read it, so it had no tracked home. Kept here as source data in
case the atlas ever wants named-site markers.
