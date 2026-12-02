#!/usr/bin/env python3
"""Compare north WAC_EMP geometry with independently registered Moon Trek imagery."""

import argparse
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
import json
from pathlib import Path
import re
from urllib.request import urlopen
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image


ROOT = "https://trek.nasa.gov/tiles/Moon/NP/"
NAC = "LRO_NAC_AvgMosaic_NPole855_1mp"
WINDOWS = (
    (86.66, 12), (86.26, 133), (86.06, 171), (87.56, 214),
    (87.46, 252), (87.46, 286), (88.06, 333), (87.9403, 308.9781),
)
SIZE = 112
SEARCH = 5


def cached_file(path, url):
    if not path.exists():
        with urlopen(url, timeout=30) as response:
            data = response.read(4 << 20)
            if len(data) == 4 << 20:
                raise ValueError(f"Unexpectedly large WMTS response: {url}")
        path.write_bytes(data)
    return path


def parse_label(data):
    text = data.decode("ascii", errors="replace")
    end = re.search(r"^END\s*$", text, re.M)
    if not end:
        raise ValueError("Incomplete embedded PDS label")
    label = text[:end.end()]

    def field(name):
        return re.search(rf"^\s*\^?{name}\s*=\s*([^\r\n]+)", label, re.M)[1].strip()

    if (field("RECORD_TYPE"), field("SAMPLE_TYPE"), field("SAMPLE_BITS")) != (
        "FIXED_LENGTH", "PC_REAL", "32"
    ):
        raise ValueError("Expected fixed-length little-endian 32-bit floats")
    for name, value in {
        "MAP_PROJECTION_TYPE": '"POLAR STEREOGRAPHIC"',
        "CENTER_LATITUDE": "90", "CENTER_LONGITUDE": "0", "MAP_PROJECTION_ROTATION": "0",
        "A_AXIS_RADIUS": "1737.4", "POSITIVE_LONGITUDE_DIRECTION": "EAST",
    }.items():
        actual = field(name).split(" <")[0]
        if actual != value and (name in {"MAP_PROJECTION_TYPE", "POSITIVE_LONGITUDE_DIRECTION"}
                               or float(actual) != float(value)):
            raise ValueError(f"Unexpected {name}={actual}")

    def number(name):
        return float(field(name).split()[0])

    height, width = int(number("LINES")), int(number("LINE_SAMPLES"))
    stride = int(number("RECORD_BYTES"))
    if stride != width * 4:
        raise ValueError("Unexpected row layout")
    return {
        "product": field("PRODUCT_ID").strip('"'),
        "shape": (height, width),
        "start": stride * (int(number("IMAGE")) - 1),
        "scale": number("MAP_SCALE"),
        "origin": (number("SAMPLE_PROJECTION_OFFSET"), number("LINE_PROJECTION_OFFSET")),
        "labelHash": sha256(label.encode("ascii")).hexdigest(),
    }


def usable(samples):
    return np.isfinite(samples) & (samples.view("<u4") < 0xff7ffffb) & (samples > 0)


class Reference:
    def __init__(self, folder, layer, level):
        self.folder = folder
        self.url = ROOT + layer + "/1.0.0/"
        path = cached_file(folder / f"{layer}.xml", self.url + "WMTSCapabilities.xml")
        root = ET.parse(path)
        grid = next(node for node in root.findall(".//{*}TileMatrixSet")
                    if node.findtext("{*}Identifier") == "default028mm")
        matrix = next(node for node in grid.findall("{*}TileMatrix")
                      if node.findtext("{*}Identifier") == str(level))
        self.tile_size = int(matrix.findtext("{*}TileWidth"))
        if self.tile_size != int(matrix.findtext("{*}TileHeight")):
            raise ValueError("Expected square reference tiles")
        self.left, self.top = map(float, matrix.findtext("{*}TopLeftCorner").split())
        self.pitch = float(matrix.findtext("{*}ScaleDenominator")) * 0.00028
        self.template = root.find(".//{*}ResourceURL").get("template").replace("//{Style}", "/{Style}")
        self.layer = layer
        self.level = level
        self.manifest = {"layer": layer, "level": level, "metresPerPixel": self.pitch,
                         "topLeft": [self.left, self.top], "capabilitiesSha256": sha256(path.read_bytes()).hexdigest(),
                         "tiles": {}}

    def read_tile(self, row, col):
        url = self.template.format(Style="default", TileMatrixSet="default028mm",
                                   TileMatrix=self.level, TileRow=row, TileCol=col)
        key = f"{self.level}-{row}-{col}"
        path = cached_file(self.folder / f"{self.layer}-{key}.png", url)
        self.manifest["tiles"][key] = sha256(path.read_bytes()).hexdigest()
        with Image.open(path) as image:
            data = np.asarray(image.convert("LA"), dtype=float)
        value, alpha = data[:, :, 0], data[:, :, 1]
        # A zero browse DN may be darkness or the product's black fill. Neither helps correlation.
        return np.where((alpha == 255) & (value > 0), value, np.nan)


def reference_window(reference, band, x, y, pool):
    wac_x, wac_y = band["origin"]
    step = band["scale"]
    # Both north products use the same zero meridian and radius. WAC row increases south on the map.
    # Sample the reference at sub-cell centres, then average the WAC footprint.
    subdivisions = 5
    axis = (np.arange(SIZE * subdivisions) + .5) / subdivisions - .5
    col = ((axis + x - wac_x) * step - reference.left) / reference.pitch - .5
    row = ((axis + y - wac_y) * step + reference.top) / reference.pitch - .5
    tile = reference.tile_size
    r0, r1 = int(row.min()) // tile, (int(row.max()) + 1) // tile
    c0, c1 = int(col.min()) // tile, (int(col.max()) + 1) // tile
    keys = [(r, c) for r in range(r0, r1 + 1) for c in range(c0, c1 + 1)]
    tiles = pool.map(lambda key: reference.read_tile(*key), keys)
    plane = np.block([[next(tiles) for _ in range(c0, c1 + 1)] for _ in range(r0, r1 + 1)])
    y = (row - r0 * tile)[:, None]
    x = (col - c0 * tile)[None, :]
    iy, ix = y.astype(int), x.astype(int)
    fy, fx = y - iy, x - ix
    pixels = (plane[iy, ix] * (1 - fy) * (1 - fx) + plane[iy + 1, ix] * fy * (1 - fx)
              + plane[iy, ix + 1] * (1 - fy) * fx + plane[iy + 1, ix + 1] * fy * fx)
    pixels = pixels.reshape(SIZE, subdivisions, SIZE, subdivisions)
    count = np.isfinite(pixels).sum(axis=(1, 3))
    mean = np.nansum(pixels, axis=(1, 3)) / np.maximum(count, 1)
    return np.where(count >= 20, mean, np.nan)


def highpass(values, width):
    mask = np.isfinite(values)
    pad = width // 2
    def sums(image):
        integral = np.pad(image, ((pad + 1, pad), (pad + 1, pad))).cumsum(0).cumsum(1)
        return integral[width:, width:] - integral[:-width, width:] - integral[width:, :-width] + integral[:-width, :-width]

    count = sums(mask.astype(float))
    mean = sums(np.where(mask, values, 0)) / np.maximum(1, count)
    return np.where(count >= 0.75 * width * width, values - mean, np.nan)


def edge_strength(values):
    centered = highpass(values, 5)
    window = np.pad(centered, 1, constant_values=np.nan)
    dx = window[1:-1, 2:] - window[1:-1, :-2]
    dy = window[2:, 1:-1] - window[:-2, 1:-1]
    return np.hypot(dx, dy)


def match(wac, nac, width, search=SEARCH):
    reference = highpass(nac, width)
    moving = highpass(wac, width)
    # Use a fixed common mask for every shift so a coverage edge cannot win by moving the mask.
    border = width // 2 + search + 1
    core = slice(border, -border)
    target = reference[core, core]
    keep = np.isfinite(target)
    offsets = range(-search, search + 1)
    def shifted(dx, dy):
        return moving[border + dy:SIZE - border + dy, border + dx:SIZE - border + dx]

    for dy in offsets:
        for dx in offsets:
            keep &= np.isfinite(shifted(dx, dy))
    if keep.sum() < 500:
        return {"support": int(keep.sum()), "result": "insufficient common coverage"}
    a = target[keep]
    a = a - a.mean()
    scores = np.empty((len(offsets), len(offsets)))
    for row, dy in enumerate(offsets):
        for col, dx in enumerate(offsets):
            b = shifted(dx, dy)[keep]
            b = b - b.mean()
            scores[row, col] = np.dot(a, b) / max(np.linalg.norm(a) * np.linalg.norm(b), 1e-30)
    row, col = np.unravel_index(scores.argmax(), scores.shape)
    result = {"support": int(keep.sum()), "peak": float(scores[row, col]),
              "nominal": float(scores[search, search]), "integerShift": [int(col - search), int(row - search)]}
    if row in (0, 2 * search) or col in (0, 2 * search):
        return dict(result, result="peak at search boundary")
    z = scores[row - 1:row + 2, col - 1:col + 2]
    yy, xx = np.mgrid[-1:2, -1:2]
    design = np.array([xx.ravel() ** 2, yy.ravel() ** 2, (xx * yy).ravel(),
                       xx.ravel(), yy.ravel(), np.ones(9)]).T
    a, b, c, d, e, _ = np.linalg.lstsq(design, z.ravel(), rcond=None)[0]
    hessian = np.array([[2 * a, c], [c, 2 * b]])
    if np.linalg.eigvalsh(hessian).max() >= 0:
        return dict(result, result="peak is not locally concave")
    dx, dy = np.linalg.solve(hessian, [-d, -e])
    if max(abs(dx), abs(dy)) > 1:
        return dict(result, result="unstable subpixel peak")
    return dict(result, shiftPixels=[float(col + dx - search), float(row + dy - search)])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--wac", type=Path, required=True, help="Original north WAC red IMG")
    parser.add_argument("--out", type=Path, required=True, help="WMTS tile cache and report directory")
    parser.add_argument("--layer", default=NAC, choices=(NAC, "CE2_OrthoMosaic_7m_NP"))
    parser.add_argument("--level", type=int, default=7, choices=(7, 8))
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    with args.wac.open("rb") as handle:
        band = parse_label(handle.read(16001))
    if band["product"] != "WAC_EMP_643NM_P900N0000_152P" or band["scale"] != 200:
        parser.error("Expected the north 152 ppd 643 nm product")
    image = np.memmap(args.wac, dtype="<f4", mode="r", offset=band["start"], shape=band["shape"])
    with args.wac.open("rb") as handle:
        digest = sha256()
        for chunk in iter(lambda: handle.read(1 << 22), b""):
            digest.update(chunk)
    reference = Reference(args.out, args.layer, args.level)
    report = {"wac": dict(band, fileSha256=digest.hexdigest()), "reference": reference.manifest,
              "softwareCheck": self_check(),
              "shiftConvention": "add dx,dy to the label-derived WAC origin", "windows": []}

    def measure(lat, lon):
        rho = 2 * 1737400 * np.tan(np.deg2rad(90 - lat) / 2)
        cx, cy = band["origin"]
        x = round(cx + rho * np.sin(np.deg2rad(lon)) / band["scale"]) - SIZE // 2
        y = round(cy + rho * np.cos(np.deg2rad(lon)) / band["scale"]) - SIZE // 2
        nac = reference_window(reference, band, x, y, pool)
        samples = image[y:y + SIZE, x:x + SIZE]
        red = np.where(usable(samples), samples, np.nan)
        red_edges, nac_edges = edge_strength(red), edge_strength(nac)
        return {"latitude": lat, "longitudeEast": lon, "wacWindowOrigin": [x, y],
                "validWacFraction": float(np.isfinite(red).mean()),
                "validReferenceFraction": float(np.isfinite(nac).mean()),
                "brightness": {str(width): match(red, nac, width) for width in (9, 17, 25)},
                "edges": {str(width): match(red_edges, nac_edges, width) for width in (9, 17)},
                "edgesLocalSearch": match(red_edges, nac_edges, 17, search=2)}

    with ThreadPoolExecutor(max_workers=3) as pool:
        for lat, lon in WINDOWS:
            window = measure(lat, lon)
            report["windows"].append(window)
            print(window["latitude"], window["longitudeEast"],
                  json.dumps([window["brightness"]["17"], window["edges"]["17"]]), flush=True)
    output = args.out / f"registration-{args.layer}-{args.level}.json"
    output.write_text(json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def self_check():
    yy, xx = np.mgrid[:SIZE, :SIZE]
    random = np.random.default_rng(152)
    freq = random.uniform(-0.15, 0.15, size=(24, 2))
    phase = random.uniform(0, 2 * np.pi, size=24)

    def scene(dx, dy):
        return np.cos(freq[:, 0, None, None] * (xx - dx) * 2 * np.pi
                      + freq[:, 1, None, None] * (yy - dy) * 2 * np.pi
                      + phase[:, None, None]).sum(axis=0)

    reference = scene(0, 0)
    report = []
    for dx, dy in ((0, 0), (0.5, -0.75), (-0.6, 1.25)):
        moving = scene(dx, dy) * 2 + 5
        moving[:23, :39] = np.nan
        result = match(moving, reference, 17)
        if np.max(np.abs(np.asarray(result["shiftPixels"]) - [dx, dy])) > 0.15:
            raise RuntimeError(f"Synthetic shift recovery failed for {(dx, dy)}: {result}")
        report.append({"expected": [dx, dy], "measured": result["shiftPixels"]})
    return report


if __name__ == "__main__":
    main()
