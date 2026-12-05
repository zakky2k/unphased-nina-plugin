# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Describe the coverage of the original downloads and prepared Lunar Atlas maps."""

from collections import defaultdict
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
from urllib.parse import quote
from zipfile import BadZipFile, ZipFile

from kaguya_archive import has_complete_source, product_location

GLOBAL = (-180, -90, 180, 90)
LAYERS = {
    "kaguya-source": ("Kaguya originals", "#478de4"),
    "kaguya-cache": ("Kaguya viewer tiles", "#52bcca"),
    "wac-152": ("LROC WAC · 152 ppd", "#eca35c"),
    "wac-304": ("LROC WAC · 304 ppd", "#e87c6b"),
    "nasa-2025": ("NASA 2025 photo · 27K", "#8ecdf8"),
    "nasa-2019-27k": ("NASA 2019 photo · 27K", "#9ba6ef"),
    "nasa-2019-16k": ("NASA 2019 photo · 16K", "#b59be4"),
    "nasa-2019-8k": ("NASA 2019 photo · 8K", "#cb9ece"),
    "elevation-64": ("Global elevation · 64 ppd", "#66c7a6"),
    "elevation-16": ("Global elevation · 16 ppd", "#a4cd77"),
    "lola-60": ("LOLA polar elevation · 60 m", "#f0ca6c"),
    "lola-120": ("LOLA polar elevation · 120 m", "#c2bb79"),
    "copernicus-kaguya": ("Copernicus · Moon Trek Kaguya", "#c18deb"),
    "copernicus-wac-304": ("Copernicus · WAC pilot", "#f48aa5"),
    "robbins": ("Robbins crater catalogue", "#c2cfdb"),
}
GLOBAL_FILES = {
    "lroc_color_16bit_srgb.tif": ("nasa-2025", 2_618_490_100),
    "lroc_color_poles.tif": ("nasa-2019-27k", 518_090_428),
    "lroc_color_poles_16k.tif": ("nasa-2019-16k", 187_004_094),
    "lroc_color_poles_8k.tif": ("nasa-2019-8k", 50_641_970),
    "ldem_64_uint.tif": ("elevation-64", 530_934_146),
    "ldem_16_uint.tif": ("elevation-16", 33_201_026),
    "color-2025-full.tiles": ("nasa-2025", None),
    "color-2019-full.tiles": ("nasa-2019-27k", None),
    "color-16k.jpg": ("nasa-2019-16k", None),
    "color-8k.jpg": ("nasa-2019-8k", None),
    "elevation-64.tiles": ("elevation-64", None),
    "elevation-16.zlib": ("elevation-16", None),
    "robbins-v1.gz": ("robbins", None),
    "lunar_crater_database_robbins_2018.zip": ("robbins", 96_227_201),
    "lunar_crater_database_robbins_2018": ("robbins", 96_227_201),
}
WAC_CODE = r"(?:e300[ns](?:0450|1350|2250|3150)|p900[ns]0000)"
WAC_SOURCE = re.compile(rf"wac_emp_\d{{3}}nm_({WAC_CODE})_(152|304)p\.img")
WAC_CACHE = re.compile(rf"wac-emp-({WAC_CODE})-(152|304)(?:-installed)?\.tiles")
LOLA_SOURCE = re.compile(r"ldem_75([ns])_(60|120)m\.img")
LOLA_CACHE = re.compile(r"polar-(60|120)([ns])\.tiles")
REGIONAL_CACHE = re.compile(r"(copernicus-kaguya(?:-native)?|copernicus-wac-304)(?:-installed)?\.tiles")
IMAGE_EXTENSIONS = {".img", ".tif", ".jpg", ".tiles", ".zlib", ".gz", ".zip"}


@dataclass(frozen=True)
class Coverage:
    layer: str
    key: str
    name: str
    bounds: tuple[float, float, float, float]
    cache: bool = False
    preview: str | None = None


def polar_bounds(north, latitude):
    return (-180, latitude, 180, 90) if north else (-180, -90, 180, -latitude)


def wac_bounds(code):
    north = code[4] == "n"
    if code.startswith("p900"):
        return polar_bounds(north, 60)
    west = (int(code[5:]) // 10 - 45 + 180) % 360 - 180
    return (west, 0, west + 90, 60) if north else (west, -60, west + 90, 0)


def regional_bounds(path):
    try:
        with ZipFile(path) as archive:
            if archive.getinfo("manifest.json").file_size > 65536:
                return None
            manifest = json.loads(archive.read("manifest.json"))
        sample = manifest["geometry"]
        pitch = float(sample["pixelsPerDegree"])
        west = float(sample["westSampleCentre"]) - .5 / pitch
        north = float(sample["northSampleCentre"]) + .5 / pitch
        east = west + float(manifest["width"]) / pitch
        south = north - float(manifest["height"]) / pitch
        if -90 <= south < north <= 90 and 0 < east - west <= 360 and -181 <= west <= 180:
            return west, south, east, north
    except (OSError, BadZipFile, KeyError, TypeError, ValueError, ZeroDivisionError):
        return None


def classify(path, size):
    name = path.name.lower()
    if name in GLOBAL_FILES:
        layer, expected = GLOBAL_FILES[name]
        if expected is not None and size != expected:
            return None
        preview = {".jpg": "jpeg", ".tiles": "preview"}.get(path.suffix.lower()) if layer.startswith("nasa-") else None
        return Coverage(layer, "global", LAYERS[layer][0], GLOBAL, expected is None, preview)

    location = product_location(path.stem) if path.suffix.lower() in {".img", ".tiles"} else None
    if location:
        west, north = location
        bounds = (west, north - 3, west + 3, north)
        if path.suffix.lower() == ".tiles":
            return Coverage("kaguya-cache", path.stem, path.stem, bounds, True, "overview")
        if has_complete_source(path, size):
            return Coverage("kaguya-source", path.stem, path.stem, bounds, False, "kaguya")
        return None

    source = WAC_SOURCE.fullmatch(name)
    cached = WAC_CACHE.fullmatch(name)
    if source or cached or name in {"wac-emp-north-152.tiles", "wac-emp-north-152-installed.tiles"}:
        code, pitch = (source or cached).groups() if source or cached else ("p900n0000", "152")
        if source:
            if code.startswith("p900"):
                width = height = 9312 if pitch == "152" else 18669
            else:
                width, height = 90 * int(pitch), 60 * int(pitch)
            if size != width * (height + 1) * 4:
                return None
        return Coverage(f"wac-{pitch}", code, code.upper(), wac_bounds(code), source is None,
                        None if source else "tile")

    if original := LOLA_SOURCE.fullmatch(name):
        hemisphere, metres = original.groups()
        expected = 116_250_752 if metres == "120" else 465_003_008
        if size == expected and path.with_suffix(".lbl").is_file():
            return Coverage(f"lola-{metres}", hemisphere, f"LOLA {'north' if hemisphere == 'n' else 'south'} cap",
                            polar_bounds(hemisphere == "n", 75))
    if converted := LOLA_CACHE.fullmatch(name):
        metres, hemisphere = converted.groups()
        return Coverage(f"lola-{metres}", hemisphere, f"LOLA {'north' if hemisphere == 'n' else 'south'} cap",
                        polar_bounds(hemisphere == "n", 75), True)
    if regional := REGIONAL_CACHE.fullmatch(name):
        layer = regional[1]
        if layer == "copernicus-kaguya-native":
            return Coverage("kaguya-cache", layer, "Copernicus · 16 products", (-27, 3, -15, 15), True, "overview")
        if bounds := regional_bounds(path):
            return Coverage(layer, layer, LAYERS[layer][0], bounds, True, "tile")
    return None


def scan(roots):
    footprints = defaultdict(dict)
    previews = {}
    visited = set()
    is_junction = getattr(os.path, "isjunction", lambda _: False)
    for location, root in roots:
        if not root.is_dir():
            continue
        for folder, dirs, names in os.walk(root, followlinks=False):
            dirs[:] = [name for name in dirs if not name.startswith(".") and not is_junction(Path(folder) / name)]
            for name in names:
                path = Path(folder) / name
                if (path.suffix.lower() not in IMAGE_EXTENSIONS and name.lower() not in GLOBAL_FILES) or path in visited:
                    continue
                visited.add(path)
                try:
                    size = path.stat().st_size
                    coverage = classify(path, size) if size else None
                except FileNotFoundError:
                    continue
                if coverage is None:
                    continue
                product_id = f"{coverage.layer}:{coverage.key}"
                preview_url = f"/preview/{quote(product_id, safe='')}"
                item = footprints[coverage.layer].setdefault(coverage.key, {
                    "id": product_id, "name": coverage.name, "bounds": coverage.bounds, "files": []})
                item["files"].append({"name": name, "location": location, "path": str(path.relative_to(root)),
                                      "bytes": size, "cache": coverage.cache})
                if coverage.preview and product_id not in previews:
                    item["preview"] = preview_url
                    previews[product_id] = (path, coverage.preview)
    layers = [{"id": key, "name": name, "color": color,
               "products": [items[item] for item in sorted(items)]}
              for key, (name, color) in LAYERS.items() if (items := footprints.get(key))]
    return layers, previews
