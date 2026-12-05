# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Render portable HTML pages from saved benchmark measurements."""

from html import escape
from pathlib import Path

from history import write_text

STYLE = Path(__file__).with_name("report-style.css").read_text(encoding="utf-8")
GPU_STAGES = (("Photo", "GpuPhotos"), ("Shadows", "GpuShadows"), ("Slopes", "GpuSlopes"))
WORKLOAD_NAMES = {
    "render": "Photo and shadow replays", "display-modes": "Display modes", "globe-motion": "Globe presentation",
    "globe-shadows": "Globe shadow stages", "elevation": "Elevation sampling", "zoom-photo": "Photo zoom and WAC",
    "daylight-detail": "Daylight gating", "gpu-photo": "Photo projection and slope lighting", "gpu-relief": "Terrain shadow ray march",
    "gpu-residency": "Tile residency", "wac-build": "WAC cache build", "runner": "Benchmark runner",
}


def html_table(headers, rows, label=None):
    head = "".join(f"<th scope='col'>{escape(label)}</th>" for label in headers)
    body = []
    for row in rows:
        cells = [f"<th scope='row'>{escape(str(row[0]))}</th>"]
        cells.extend(f"<td>{escape(str(value))}</td>" for value in row[1:])
        body.append("<tr>" + "".join(cells) + "</tr>")
    region = f' role="region" aria-label="{escape(label)}" tabindex="0"' if label else ""
    return f'<div class="table-wrap"{region}><table><thead><tr>{head}</tr></thead><tbody>{"".join(body)}</tbody></table></div>'


def section(identifier, title, contents):
    return f'<section id="{identifier}"><h2>{escape(title)}</h2>{contents}</section>'


def detail(title, contents, *, open=False):
    state = " open" if open else ""
    return f'<details{state}><summary>{escape(title)}</summary><div class="details-body">{contents}</div></details>'


def write_page(folder, title, contents, *, subtitle="", metadata="", navigation=(), facts=()):
    subtitle = f'<p class="subtitle">{escape(subtitle)}</p>' if subtitle else ""
    metadata = f'<p class="metadata">{escape(metadata)}</p>' if metadata else ""
    links = "".join(f'<a href="#{identifier}">{escape(label)}</a>' for identifier, label in navigation)
    nav = f'<nav aria-label="Report sections">{links}</nav>' if links else ""
    cards = "".join(f'<div class="fact"><strong>{escape(str(value))}</strong><span>{escape(label)}</span></div>'
                    for value, label in facts)
    cards = f'<div class="facts">{cards}</div>' if cards else ""
    write_text(folder / "report.html", f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>{escape(title)}</title><style>{STYLE}</style></head>
<body><header class="hero"><div class="inner"><h1>{escape(title)}</h1>{subtitle}{metadata}{nav}</div></header>
<main>{cards}{contents}</main></body></html>
""")


def definitions(items):
    rows = [f"<dt>{escape(label)}</dt><dd>{escape(str(value))}</dd>" for label, value in items if value not in (None, "")]
    return f'<dl>{"".join(rows)}</dl>' if rows else ""


def display_case(case):
    return case["Mode"], f'{case["Zoom"]} {case["Magnification"]:,.0%}', f'{case["ShadowQuality"]} shadows'


def display_details(report):
    cases = []
    for case in report["Cases"]:
        samples = case["Samples"]
        rasters = {f'{sample["ShadowCropWidth"]}×{sample["ShadowCropHeight"]} crop' if sample["ShadowCropWidth"] else
                   f'{sample["DiskMaskPixels"]}×{sample["DiskMaskPixels"]} disk' for sample in samples}
        compute = [f"{name} {count}/{len(samples)}" for name, key in GPU_STAGES
                   if (count := sum(sample[key] > 0 for sample in samples))]
        cases.append({"case": display_case(case), "profile": case["Acceleration"], "compute": compute,
                      "viewport": f'{case["ViewportWidth"]:,} × {case["ViewportHeight"]:,}', "shadowRaster": ", ".join(sorted(rasters))})
    return {"metadata": report["Metadata"], "cases": cases}


def display_rows(job, field):
    rows = {}
    for metric in job.get("metrics", ()):
        parts = metric["name"].split(" · ")
        if len(parts) != 5 or metric["unit"] != "ms" or parts[3] not in ("CPU only", "GPU enabled"):
            continue
        mode, zoom, shadows, profile, stage = parts
        if stage in ("overview", "settled"):
            item = (metric[field], metric.get("runs"))
            rows.setdefault((mode, zoom, shadows), {})[profile, stage] = item
    return {key: values for key, values in rows.items() if ("CPU only", "settled") in values}


def display_compute(job):
    recorded = job.get("display", {})
    if recorded.get("cases"):
        return {(tuple(case["case"]), case["profile"]): (", ".join(case["compute"]) or "CPU renderer", case["shadowRaster"])
                for case in recorded["cases"]}
    # Older captures retained compute outcomes without the per-sample raster dimensions.
    outcomes = {}
    for mode, zoom, quality, acceleration, _, _, flags in (job.get("execution") or {}).get("cases", ()):
        used = [label for (label, _), ran in zip(GPU_STAGES, zip(*flags)) if any(ran)]
        outcomes[(mode, zoom, f"{quality} shadows"), acceleration] = (", ".join(used) or "CPU renderer", "—")
    return outcomes


def timing_cell(item, divisor=1):
    if item is None:
        return "—"
    value, count = item
    text = f"{value / divisor:,.2f}" if divisor != 1 else f"{value:,.1f}"
    return text if count is None else f"{text} (n={count})"


def photo_bars(rows):
    data = [(f'{shadows.removesuffix(" shadows")} · {profile}', fields[profile, "settled"][0] / 1000, profile)
            for (mode, zoom, shadows), fields in rows.items() if mode == "Photo" and zoom.startswith("Maximum ")
            for profile in ("CPU only", "GPU enabled") if (profile, "settled") in fields]
    if not data or not (maximum := max(seconds for _, seconds, _ in data)):
        return ""
    bars = []
    for label, seconds, profile in data:
        color = " gpu" if profile == "GPU enabled" else ""
        bars.append(f'<div class="bar-row"><span>{escape(label)}</span><div class="track" aria-hidden="true">'
                    f'<i class="bar{color}" style="width:{seconds / maximum:.2%}"></i></div><strong>{seconds:.2f} s</strong></div>')
    return '<figure class="bars"><figcaption>Settled Photo redraw at maximum zoom</figcaption>' + "".join(bars) + "</figure>"


def display_panel(job, field="median", *, chart=True):
    rows = display_rows(job, field)
    if not rows:
        return ""
    compute = display_compute(job)
    has_gpu = any(("GPU enabled", "settled") in fields for fields in rows.values())
    base = ("Display mode", "Zoom", "Shadows")
    headers = (*base, "CPU settled, s")
    raster_headers = (*base, "CPU overview, ms", "CPU shadow raster")
    if has_gpu:
        headers += ("GPU enabled settled, s", "CPU ÷ GPU", "GPU compute used")
        raster_headers += ("GPU enabled overview, ms", "GPU-profile shadow raster")
    timings, overview = [], []
    for key, measures in rows.items():
        mode, zoom, shadows = key
        short_key = (mode, zoom.rsplit(" ", 1)[0], shadows)
        label = (mode, zoom, shadows.removesuffix(" shadows"))
        cpu = measures["CPU only", "settled"]
        gpu = measures.get(("GPU enabled", "settled"))
        settled = (*label, timing_cell(cpu, 1000))
        cpu_info = compute.get((key, "CPU only")) or compute.get((short_key, "CPU only"), ("—", "—"))
        sizes = (*label, timing_cell(measures.get(("CPU only", "overview"))), cpu_info[1])
        if has_gpu:
            gpu_info = compute.get((key, "GPU enabled")) or compute.get((short_key, "GPU enabled"), ("—", "—"))
            settled += (timing_cell(gpu, 1000), f"{cpu[0] / gpu[0]:.2f}×" if gpu and gpu[0] else "—", gpu_info[0])
            sizes += (timing_cell(measures.get(("GPU enabled", "overview"))), gpu_info[1])
        timings.append(settled)
        overview.append(sizes)
    note = ("Overview ends with the first disk and shadow mask. Settled time includes viewport refinement "
            "and its normal delay. CPU only uses software rendering. GPU compute shows which stages ran on a GPU.")
    if field == "mean" and job.get("display"):
        note += " Raster sizes and GPU sample counts are from the newest contributing run."
    return ((photo_bars(rows) if chart else "") + html_table(headers, timings, "Settled redraw times") + f'<p class="note">{note}</p>' +
            detail("Overview timings and shadow raster sizes", html_table(raster_headers, overview, "Overview and raster sizes")))


def display_method(job):
    display = job.get("display", {})
    metadata = display.get("metadata", {})
    viewports = {case["viewport"] for case in display.get("cases", ())}
    if not viewports:
        viewports = {f"{width:,} × {height:,}" for _, _, _, _, width, height, _ in (job.get("execution") or {}).get("cases", ())}
    site = metadata.get("Site", {})
    site_text = " · ".join(str(site[key]) for key in ("Lat", "Lon", "Elev") if key in site)
    altitude, intensity = metadata.get("CopernicusSunAltitudeDegrees"), metadata.get("ShadowIntensity")
    return definitions((("Reference UTC", metadata.get("ReferenceUtc")), ("Site (lat, lon, m)", site_text),
                        ("Viewport, px", ", ".join(sorted(viewports))), ("Photo", metadata.get("Photo")),
                        ("Elevation", metadata.get("Elevation")), ("LOLA polar terrain", metadata.get("Polar")),
                        ("Regional photo", metadata.get("Regional")),
                        ("WAC imagery", {True: "On", False: "Off"}.get(metadata.get("Wac"))),
                        ("Sun at Copernicus", f"{altitude:.1f}°" if altitude is not None else None),
                        ("Shadow intensity", f"{intensity:.0%}" if intensity is not None else None),
                        ("WPF render tier", metadata.get("WpfTier", (job.get("execution") or {}).get("wpfTier")))))
