#!/usr/bin/env python3
"""Prepare small, geographically matched WAC_EMP and Kaguya crops for the Atlas benchmark."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import io
import json
import math
from pathlib import Path
import re
from urllib.request import Request, urlopen
import xml.etree.ElementTree as ET
import zipfile

import numpy as np
from PIL import Image


PDS = "https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/"
TREK = "https://trek.nasa.gov/tiles/Moon/EQ/Kaguya_TCortho_Mosaic_Global_4096ppd/1.0.0/"
WEST, EAST, SOUTH, NORTH = -20.88, -19.28, 9.07, 10.17
TILE = 256
# Leave room for both the shared NASA tone curve and the local 304 ppd detail modulation.
WAC_DISPLAY_GAIN = .72


def fetch(path, url, start=None, size=None):
    if not path.exists():
        headers = {} if start is None else {"Range": f"bytes={start}-{start + size - 1}"}
        with urlopen(Request(url, headers=headers), timeout=55) as response:
            if size is not None and (response.status != 206 or not response.headers.get(
                    "Content-Range", "").startswith(f"bytes {start}-{start + size - 1}/")):
                raise ValueError(f"{url} did not return the requested PDS byte range")
            data = response.read((4 << 20) if size is None else size + 1)
        if size is not None and len(data) != size:
            raise ValueError(f"{url} returned a short PDS byte range")
        path.write_bytes(data)
    if size is not None and path.stat().st_size != size:
        raise ValueError(f"{path} does not match the requested PDS byte range")
    return path


def wac_window(folder, wave, ppd):
    product = f"WAC_EMP_{wave}NM_E300N3150_{ppd}P"
    url = PDS + product + ".IMG"
    header = fetch(folder / (product + ".label"), url, 0, 8192).read_bytes()
    def field(name):
        return re.search(rb"^\s*\^?" + name.encode() + rb"\s*=\s*([^\r\n]+)", header, re.M)[1].strip()

    def number(name):
        return float(field(name).split()[0])

    if (field("PRODUCT_ID").strip(b'"').decode() != product or field("SAMPLE_TYPE") != b"PC_REAL"
            or number("MAP_RESOLUTION") != ppd or number("CENTER_LONGITUDE") != 0
            or number("CENTER_LATITUDE") != 0 or number("MAP_PROJECTION_ROTATION") != 0):
        raise ValueError(f"Unexpected PDS geometry or sample layout for {product}")
    stride = int(number("RECORD_BYTES"))
    if stride != int(number("LINE_SAMPLES")) * 4:
        raise ValueError("Unexpected PDS record layout")
    x_offset, y_offset = number("SAMPLE_PROJECTION_OFFSET"), number("LINE_PROJECTION_OFFSET")
    col = math.floor((WEST + 360) * ppd + x_offset) - 2
    right = math.ceil((EAST + 360) * ppd + x_offset) + 3
    row = math.floor(-NORTH * ppd + y_offset) - 2
    bottom = math.ceil(-SOUTH * ppd + y_offset) + 3
    offset = (int(number("IMAGE")) - 1 + row) * stride
    size = stride * (bottom - row)
    data = fetch(folder / f"{product}.rows-{row}-{bottom}.bin", url, offset, size)
    rows = np.memmap(data, mode="r", dtype="<f4", shape=(bottom - row, stride // 4))
    values = rows[:, col:right].copy()
    valid = np.isfinite(values) & (values.view("<u4") < 0xff7ffffb)
    with data.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    meta = {"url": url, "offset": offset, "byteCount": size, "rangeSha256": digest,
        "labelSha256": hashlib.sha256(header).hexdigest(),
        "sampleOffset": x_offset, "lineOffset": y_offset, "ppd": ppd}
    return np.where(valid, values, np.nan), (col - x_offset) / ppd - 360, (y_offset - row) / ppd, meta


def kaguya_window(folder):
    capabilities = fetch(folder / "kaguya-wmts.xml", TREK + "WMTSCapabilities.xml")
    root = ET.parse(capabilities)
    grid = next(node for node in root.findall(".//{*}TileMatrixSet")
                if node.findtext("{*}Identifier") == "default028mm")
    matrix = grid.findall("{*}TileMatrix")[-1]
    level = matrix.findtext("{*}Identifier")
    columns = int(float(matrix.findtext("{*}MatrixWidth")))
    tile = int(matrix.findtext("{*}TileWidth"))
    left, top = map(float, matrix.findtext("{*}TopLeftCorner").split())
    ppd = columns * tile / 360
    c0, c1 = math.floor((WEST - left) * ppd / tile), math.floor((EAST - left) * ppd / tile)
    r0, r1 = math.floor((top - NORTH) * ppd / tile), math.floor((top - SOUTH) * ppd / tile)
    tiles = [(row, col) for row in range(r0, r1 + 1) for col in range(c0, c1 + 1)]

    def load_tile(position):
        row, col = position
        url = TREK + f"default/default028mm/{level}/{row}/{col}.png"
        path = fetch(folder / f"kaguya-{level}-{row}-{col}.png", url)
        payload = path.read_bytes()
        pixels = np.asarray(Image.open(io.BytesIO(payload)).convert("LA"))
        values = np.where((pixels[:, :, 1] == 255) & (pixels[:, :, 0] > 0),
                          pixels[:, :, 0] / 255, np.nan)
        return values, {"url": url, "sha256": hashlib.sha256(payload).hexdigest()}

    with ThreadPoolExecutor(max_workers=4) as executor:
        results = list(executor.map(load_tile, tiles))
    count = c1 - c0 + 1
    values = np.block([[entry[0] for entry in results[i:i + count]] for i in range(0, len(results), count)])
    return values, left + (c0 * tile + .5) / ppd, top - (r0 * tile + .5) / ppd, ppd, {
        "capabilities": TREK + "WMTSCapabilities.xml", "level": level, "tiles": [entry[1] for entry in results]}


def archive(folder, name, rgb, valid, west, north, ppd, sources):
    height, width = valid.shape
    manifest = {"format": "unphased-regional-photo-v1", "key": name,
                "width": width, "height": height, "tileSize": TILE,
                "geometry": {"westSampleCentre": west, "northSampleCentre": north, "pixelsPerDegree": ppd},
                "colourMatch": {"gains": [1, 1, 1]}, "sources": sources,
                "validFraction": float(valid.mean())}
    rgba = np.dstack((np.nan_to_num(rgb, nan=0).clip(0, 255).round().astype(np.uint8),
                      valid.astype(np.uint8) * 255))
    with zipfile.ZipFile(folder / (name + ".tiles"), "w") as output:
        for row in range(0, height, TILE):
            for col in range(0, width, TILE):
                memory = io.BytesIO()
                Image.fromarray(rgba[row:row + TILE, col:col + TILE]).save(memory, format="PNG")
                output.writestr(f"{col // TILE}-{row // TILE}", memory.getvalue())
        output.writestr("manifest.json", json.dumps(manifest, indent=2))
    (folder / (name + ".json")).write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


def resample(values, source_west, source_north, source_ppd, west, north, ppd, shape, shift=(0, 0)):
    cols = (west + np.arange(shape[1]) / ppd - source_west) * source_ppd + shift[0]
    rows = (source_north - north + np.arange(shape[0]) / ppd) * source_ppd + shift[1]
    x, y = np.floor(cols).astype(int)[None, :], np.floor(rows).astype(int)[:, None]
    fx, fy = cols[None, :] - x, rows[:, None] - y
    h, w = values.shape
    valid = (x >= 0) & (y >= 0) & (x + 1 < w) & (y + 1 < h)
    x, y = np.clip(x, 0, w - 2), np.clip(y, 0, h - 2)
    data = ((1 - fy) * ((1 - fx) * values[y, x] + fx * values[y, x + 1])
            + fy * ((1 - fx) * values[y + 1, x] + fx * values[y + 1, x + 1]))
    return np.where(valid, data, np.nan)


def contrast(image):
    low, high = np.nanpercentile(image, (2, 98))
    return (235 - 65) * np.clip((image - low) / (high - low), 0, 1) + 65


def registration(reference, moving, signed=True):
    # Compare WAC red with WAC red in two nonoverlapping longitude windows. Use the same
    # interior samples at all candidate offsets, with a symmetric gradient to suppress offsets in DN.
    output = []
    for band in np.array_split(np.arange(reference.shape[1]), 2):
        col = slice(int(band[0]) + 6, int(band[-1]) - 5)
        r = reference[6:-6, col]
        ref = (r[2:, 1:-1] - r[:-2, 1:-1], r[1:-1, 2:] - r[1:-1, :-2])
        p = np.ravel(ref if signed else np.hypot(*ref))
        scores = {}
        comparisons = {}
        keep = np.isfinite(p)
        for y in range(-4, 5):
            for x in range(-4, 5):
                a = moving[6+y:moving.shape[0]-6+y, col.start+x:col.stop+x]
                src = (a[2:, 1:-1] - a[:-2, 1:-1], a[1:-1, 2:] - a[1:-1, :-2])
                q = np.ravel(src if signed else np.hypot(*src))
                keep &= np.isfinite(q)
                comparisons[(x, y)] = q
        if keep.sum() < 500:
            output.append({"samples": int(keep.sum()), "result": "insufficient common samples"})
            continue
        for offset, q in comparisons.items():
            scores[offset] = float(np.corrcoef(p[keep], q[keep])[0, 1])
        best = max(scores, key=scores.get)
        result = {"bestShiftOn152Grid": list(best), "peak": scores[best], "nominal": scores[(0, 0)],
                  "samples": int(keep.sum())}
        if max(map(abs, best)) < 4:
            x, y = best
            peak = scores[best]
            def fit(before, after):
                denominator = scores[before] - 2 * peak + scores[after]
                return .5 * (scores[before] - scores[after]) / denominator if denominator < 0 else 0

            result["fractionalShiftOn152Grid"] = [x + fit((x - 1, y), (x + 1, y)),
                                                   y + fit((x, y - 1), (x, y + 1))]
        output.append(result)
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    source, overlays = args.out / "source", args.out / "overlays"
    source.mkdir(parents=True, exist_ok=True)
    overlays.mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(max_workers=4) as executor:
        inputs = list(executor.map(lambda spec: wac_window(source, *spec),
                                   ((643, 152), (566, 152), (415, 152), (643, 304))))
    red, green, blue, fine = inputs
    if not red[1:3] == green[1:3] == blue[1:3]:
        raise ValueError("RGB products do not share the same grid")
    white = [float(np.nanpercentile(band[0], 98)) for band in inputs[:3]]
    rgb = np.stack([255 * np.clip(band[0] / scale, 0, 1) ** (1 / 2.2)
                    for band, scale in zip(inputs[:3], white)], axis=2)
    valid = np.isfinite(rgb).all(axis=2)
    tone = {"referenceWhite": list(white), "displayGain": WAC_DISPLAY_GAIN}
    archive(overlays, "copernicus-wac-152", rgb * WAC_DISPLAY_GAIN, valid, *red[1:3], 152,
            [band[3] for band in inputs[:3]] + [tone])
    fine_on_red = resample(fine[0], *fine[1:3], 304, *red[1:3], 152, red[0].shape)
    alignment = registration(red[0], fine_on_red)
    print("WAC cross-resolution registration:", alignment, flush=True)
    shifts = [entry["fractionalShiftOn152Grid"] for entry in alignment if entry.get("peak", 0) > .6
              and "fractionalShiftOn152Grid" in entry]
    same = len(shifts) == 2 and np.max(np.abs(np.subtract(*shifts))) <= .5
    correction = tuple(np.median(shifts, axis=0) * 2) if same else (0, 0)
    coarse_red, fine_red = red[0], fine[0]
    up_red = resample(coarse_red, *red[1:3], 152, *fine[1:3], 304, fine_red.shape)
    up_rgb = np.stack([resample(rgb[:, :, ch], *red[1:3], 152, *fine[1:3], 304, fine_red.shape)
                       for ch in range(3)], axis=2)
    aligned_red = resample(fine_red, *fine[1:3], 304, *fine[1:3], 304, fine_red.shape, shift=correction)
    ratio = np.clip((np.maximum(aligned_red, .001) / np.maximum(up_red, .001)) ** (1 / 2.2), .75, 1.25)
    fused = up_rgb * ratio[:, :, None] * WAC_DISPLAY_GAIN
    archive(overlays, "copernicus-wac-304", fused, np.isfinite(fused).all(axis=2), *fine[1:3], 304,
            [band[3] for band in inputs] + [tone, {"fineSamplingShiftPixels": list(correction)}])
    kaguya, west, north, ppd, meta = kaguya_window(source)
    kaguya_on_red = resample(kaguya, west, north, ppd, *red[1:3], 152, red[0].shape)
    kaguya_match = registration(red[0], kaguya_on_red, signed=False)
    report = {"fineRedAgainst152Red": alignment, "fineSamplingShiftPixels": list(correction),
              "kaguyaAgainst152RedEdgeMagnitude": kaguya_match}
    print("Kaguya cross-source registration:", kaguya_match, flush=True)
    (args.out / "registration.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    gray = contrast(kaguya)
    archive(overlays, "copernicus-kaguya", np.stack([gray] * 3, axis=2), np.isfinite(gray),
            west, north, ppd, [meta])


if __name__ == "__main__":
    main()
