# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Capture and show Kaguya coverage with the same basemap as the archive viewer."""

from datetime import datetime
from html import escape
import json
from math import radians, sin
from pathlib import Path
import re
import sys
from zipfile import BadZipFile, ZipFile, is_zipfile

from presentation import definitions, html_table, section

ROOT = Path(__file__).resolve().parents[1]
sys.path.append(str(ROOT / "tools"))
from kaguya_archive import complete_products, product_location

PILOT = "copernicus-kaguya-native-installed.tiles"


def pilot_products(path):
    try:
        with ZipFile(path) as archive:
            manifest = archive.getinfo("manifest.json")
            if manifest.file_size > 65536:
                return set()
            source = json.loads(archive.read(manifest))
        if (source.get("key"), source.get("format")) == ("copernicus-kaguya-native", "unphased-regional-photo-v1"):
            return {entry["product"] for entry in source["source"]["products"] if product_location(entry["product"]) is not None}
    except (OSError, BadZipFile, KeyError, TypeError, ValueError):
        pass
    return set()


def capture_coverage(cache, archives=()):
    archives = archives or (Path.home() / "Documents/Lunar Atlas Source Archive", Path("D:/Lunar Atlas Source Archive"))
    sources = [root / "JAXA/Kaguya/TC-Ortho-v2.0" for root in archives if root.is_dir()]
    tiles = {item.stem: item.stat().st_size for item in (cache / "kaguya-native").glob("*.tiles")
             if product_location(item.stem) is not None and is_zipfile(item)}
    pilot = pilot_products(cache / PILOT)
    installed = set(tiles) | pilot
    archived = sorted(complete_products(sources)) if sources else None
    tone = cache / "photo-tone-27k.bin"
    return {"captured": datetime.now().astimezone().isoformat(timespec="seconds"),
            "installed": sorted(installed), "archived": archived, "individual": len(tiles), "pilotOnly": len(pilot - set(tiles)),
            "bytes": sum(tiles.values()) + ((cache / PILOT).stat().st_size if pilot else 0),
            "toneUpdated": datetime.fromtimestamp(tone.stat().st_mtime).astimezone().isoformat(timespec="seconds")
            if tone.is_file() else None}


def footprint_area(tiles):
    weights = [(west, sin(radians(north)) - sin(radians(north - 3))) for west, north in tiles]
    return sum(weight for _, weight in weights) / 240, sum(weight for west, weight in weights if -90 <= west < 90) / 120


def map_figure(installed, waiting, site):
    if not installed and not waiting:
        return ""
    texture = (ROOT / "tools/lunar-archive-basemap.js").read_text(encoding="utf-8")
    basemap = "data:image/jpeg;base64," + "".join(re.findall(r'^\s*"([A-Za-z0-9+/=]+)"', texture, re.M))
    payload = json.dumps({"installed": installed, "waiting": waiting, "site": site})
    label = f"Lunar coverage map. {len(installed):,} installed Kaguya footprints and {len(waiting):,} additional archive products."
    marker = '<span><i class="site" aria-hidden="true"></i>Copernicus benchmark</span>' if site else ""
    return f'''<figure class="coverage"><canvas width="1080" height="540" role="img" aria-label="{escape(label)}"></canvas>
<figcaption><span><i aria-hidden="true"></i>Installed Atlas coverage</span>
<span><i class="archive" aria-hidden="true"></i>Archive products awaiting conversion</span>{marker}</figcaption>
<script>
(() => {{
  const canvas = document.currentScript.parentElement.querySelector('canvas');
  const context = canvas.getContext('2d');
  const coverage = {payload};
  const project = (longitude, latitude) => [(longitude + 180) * 3, (90 - latitude) * 3];
  function draw() {{
    if (image.naturalWidth) context.drawImage(image, 0, 0, canvas.width, canvas.height);
    for (const [tiles, color] of [[coverage.waiting, '#ffb369aa'], [coverage.installed, '#388deaaa']]) {{
      context.fillStyle = color;
      for (const [west, north] of tiles) context.fillRect(...project(west, north), 8.6, 8.6);
    }}
    if (coverage.site) {{
      context.beginPath();
      context.arc(...project(-20.08, 9.62), 5, 0, 2 * Math.PI);
      context.strokeStyle = '#fff';
      context.lineWidth = 2;
      context.stroke();
    }}
  }}
  const image = new Image();
  image.onload = image.onerror = draw;
  image.src = '{basemap}';
}})();
</script></figure>'''


def coverage_panel(coverage, timed=None, *, display=False, current=False):
    installed_ids = set(coverage["installed"])
    archived_ids = set(coverage["archived"] or ())
    installed = [product_location(item) for item in sorted(installed_ids)]
    waiting = [product_location(item) for item in sorted(archived_ids - installed_ids)]
    installed = [item for item in installed if item is not None]
    waiting = [item for item in waiting if item is not None]
    lunar, near = footprint_area(installed)
    counts = [("Snapshot time", coverage["captured"]), ("Installed products", f'{len(installed):,}'),
              ("Installed packages", f'{coverage["individual"]:,} individual · {coverage["pilotOnly"]:,} additional via Copernicus'),
              ("Complete archive products", f'{len(archived_ids):,}' if coverage["archived"] is not None else "Archive folder unavailable"),
              ("Ready for conversion", f'{len(waiting):,}' if coverage["archived"] is not None else None),
              ("Installed footprint area", f"{near:.1%} of the Earth-facing hemisphere · {lunar:.1%} of the Moon"),
              ("Native cache size", f'{coverage["bytes"] / 2**30:.1f} GiB'), ("NASA 27K brightness profile", coverage.get("toneUpdated"))]
    if timed and current:
        counts.append(("Installed at benchmark snapshot", f'{len(timed["installed"]):,} on {timed["captured"]}'))
    if current and not timed:
        counts.append(("Benchmark snapshot", "Coverage counts were unrecorded in this capture"))
    body = definitions(counts) + map_figure(installed, waiting, display)
    body += '<p class="note">Footprints describe the geographic coverage of the source tiles. Pixel masks can leave gaps inside a tile.</p>'
    if display:
        body += html_table(("Display case", "Imagery scope"), (
            ("Atlas and Globe view", "Vector surface and elevation shadows"),
            ("Photo and Globe photo at full disk", "Global overview imagery"),
            ("Photo and Globe photo at maximum zoom", "Native Kaguya imagery where enabled and available in the tested region"),
        ), "Kaguya scope by display mode")
    return section("kaguya", "Current Kaguya coverage" if current else "Kaguya coverage at the benchmark", body)
