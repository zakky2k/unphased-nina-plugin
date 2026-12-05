# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Match the display brightness of installed WAC and native Kaguya to NASA 27k.

Run after building or importing photo caches. Requires NumPy and Pillow. Writes a
small correction grid next to the packages, so their original samples stay available.
"""

import argparse
from io import BytesIO
import json
import os
from pathlib import Path
import struct
from uuid import uuid4
from zipfile import ZipFile

import numpy as np
from PIL import Image

REFERENCE = "color-2025-full.tiles"
PROFILE = "photo-tone-27k.bin"
MAGIC = b"ULPHOT01"
ROWS, COLUMNS = 60, 120
MISSING = -32768
TONE = np.clip(np.rint(np.arange(256) * 1.216 - 78.4), 0, 255)
LUMA = np.array([.2126, .7152, .0722])
# Both sets use matching geographical points, with separate points for validation.
FIT = np.linspace(-.48, .48, 5)
VALIDATION = np.array([-.36, -.12, .12, .36])
DX, DY = (np.concatenate([a.ravel(), b.ravel()])
          for a, b in zip(np.meshgrid(FIT, FIT), np.meshgrid(VALIDATION, VALIDATION)))
FIT_COUNT = len(FIT) ** 2
ROW, COL = np.indices((ROWS, COLUMNS))
CENTRE_LAT = 90 - 3 * (ROW + .5)
CENTRE_LON = -180 + 3 * (COL + .5)
LAT = CENTRE_LAT[..., None] + DY
LON = CENTRE_LON[..., None] + DX


def nasa_preview(path):
    with ZipFile(path) as archive, Image.open(BytesIO(archive.read("preview"))) as image:
        if image.size != (6840, 3420):
            raise ValueError(f"{path} does not contain the NASA 27k cache preview.")
        return TONE[np.asarray(image.convert("RGB"))] @ LUMA


def sample_nasa(plane):
    height, width = plane.shape
    x = (LON / 360 + .5) * width - .5
    y = np.clip((.5 - LAT / 180) * height - .5, 0, height - 1)
    left, top = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x - left, y - top
    right, bottom = (left + 1) % width, np.minimum(top + 1, height - 1)
    left %= width
    return ((1 - fy) * ((1 - fx) * plane[top, left] + fx * plane[top, right])
            + fy * ((1 - fx) * plane[bottom, left] + fx * plane[bottom, right]))


def coordinates(geometry, latitude, longitude, reduction=1):
    if "pixelsPerDegree" in geometry:
        pitch = geometry["pixelsPerDegree"]
        east = (longitude - geometry["westSampleCentre"] + 180) % 360 - 180
        x = (east * pitch + .5) / reduction
        y = ((geometry["northSampleCentre"] - latitude) * pitch + .5) / reduction
    else:
        sign = 1 if geometry["north"] else -1
        rho = 2 * 1737.4 * np.tan(np.radians(90 - sign * latitude) / 2) / geometry["mapScaleKm"]
        angle = np.radians(longitude)
        east, down = rho * np.sin(angle), sign * rho * np.cos(angle)
        matrix = geometry["matrix"]
        x = geometry["centreColumn"] + matrix["a"] * east + matrix["b"] * down
        y = geometry["centreRow"] + matrix["c"] * east + matrix["d"] * down
    return np.floor(x).astype(int), np.floor(y).astype(int)


def read_wac(path, latitude, longitude):
    with ZipFile(path) as archive:
        meta = json.loads(archive.read("manifest.json"))
        x, y = coordinates(meta["geometry"], latitude, longitude)
        tile = meta["tileSize"]
        columns = (meta["width"] + tile - 1) // tile
        valid = (x >= 0) & (x < meta["width"]) & (y >= 0) & (y < meta["height"])
        ids = np.where(valid, x // tile + (y // tile) * columns, -1).ravel()
        order = np.argsort(ids)
        ids = ids[order]
        result = np.full(latitude.size, np.nan)
        edges = np.append(np.flatnonzero(np.r_[True, ids[1:] != ids[:-1]]), len(ids))
        for start, stop in zip(edges, edges[1:]):
            key = ids[start]
            if key < 0:
                continue
            indices = order[start:stop]
            with Image.open(BytesIO(archive.read(f"{key % columns}-{key // columns}"))) as image:
                pixels = np.asarray(image.convert("RGBA"))[y.flat[indices] % tile, x.flat[indices] % tile]
            result[indices] = np.where(pixels[:, 3] >= 128, pixels[:, :3] @ LUMA, np.nan)
        return result.reshape(latitude.shape)


def wac_sites(folder):
    samples = np.full(LAT.shape, np.nan)
    for north, sign in ((True, 1), (False, -1)):
        hemi = "n" if north else "s"
        signed = sign * CENTRE_LAT
        east = CENTRE_LON % 360
        for west in (0, 90, 180, 270, None):
            code = f"p900{hemi}0000" if west is None else f"e300{hemi}{(west + 45) * 10:04}"
            if west is None:
                mask = signed >= 60
            else:
                mask = (signed >= 0) & (signed < 60) & (east >= west) & (east < west + 90)
            for pitch in (304, 152):
                path = folder / f"wac-emp-{code}-{pitch}-installed.tiles"
                if path.is_file():
                    values = read_wac(path, LAT[mask], LON[mask])
                    samples[mask] = np.where(np.isfinite(samples[mask]), samples[mask], values)
                    print(f"Sampled {path.name}", flush=True)
    return samples


def read_kaguya(path, latitude, longitude):
    with ZipFile(path) as archive:
        geometry = json.loads(archive.read("manifest.json"))["geometry"]
        x, y = coordinates(geometry, latitude, longitude, reduction=32)
        with Image.open(BytesIO(archive.read("overview.png"))) as image:
            data = np.asarray(image.convert("LA"))
    valid = (x >= 0) & (x < data.shape[1]) & (y >= 0) & (y < data.shape[0])
    pixels = data[np.clip(y, 0, data.shape[0] - 1), np.clip(x, 0, data.shape[1] - 1)]
    return np.where(valid & (pixels[..., 1] >= 128), pixels[..., 0], np.nan)


def product_name(west, north):
    def lat(value):
        return f"{'N' if value >= 0 else 'S'}{abs(value):02}"
    east = west % 360
    return f"TCO_MAP_02_{lat(north)}E{east:03}{lat(north - 3)}E{east + 3:03}SC.tiles"


def kaguya_sites(folder):
    samples = np.full(LAT.shape, np.nan)
    pilot = folder / "copernicus-kaguya-native-installed.tiles"
    if pilot.is_file():
        mask = (CENTRE_LON > -27) & (CENTRE_LON < -15) & (CENTRE_LAT > 3) & (CENTRE_LAT < 15)
        samples[mask] = read_kaguya(pilot, LAT[mask], LON[mask])
    products = {p.name: p for p in (folder / "kaguya-native").glob("TCO_MAP_02_*.tiles")}
    count = 0
    for row in range(ROWS):
        for col in range(COLUMNS):
            if np.isfinite(samples[row, col]).any():
                continue
            path = products.get(product_name(-180 + 3 * col, 90 - 3 * row))
            if path is None:
                continue
            samples[row, col] = read_kaguya(path, LAT[row, col], LON[row, col])
            count += 1
    print(f"Sampled {count} separate Kaguya products", flush=True)
    return samples


def interpolate(grid, latitude, longitude):
    x = (longitude + 180) / 3 - .5
    y = np.clip((90 - latitude) / 3 - .5, 0, ROWS - 1)
    left, top = np.floor(x).astype(int), np.floor(y).astype(int)
    fx, fy = x - left, y - top
    total, weight = np.zeros_like(x), np.zeros_like(x)
    for dx, wx in ((0, 1 - fx), (1, fx)):
        for dy, wy in ((0, 1 - fy), (1, fy)):
            taps = grid[np.minimum(top + dy, ROWS - 1), (left + dx) % COLUMNS]
            valid = taps != MISSING
            total += np.where(valid, taps, 0) * wx * wy
            weight += valid * wx * wy
    return np.divide(total, 8 * weight, out=np.zeros_like(total), where=weight > 0)


def calibrate(name, source, target):
    diff = target - source
    grid = np.full((ROWS, COLUMNS), MISSING, dtype=np.int16)
    for row, col in zip(*np.where(np.count_nonzero(np.isfinite(diff[..., :FIT_COUNT]), axis=-1) >= 9)):
        correction = np.nanmedian(diff[row, col, :FIT_COUNT])
        grid[row, col] = np.rint(8 * np.clip(correction, -160, 160))
    mask = grid != MISSING
    if not mask.any():
        print(f"{name}: no coverage to match", flush=True)
        return grid
    held_out = diff[mask, FIT_COUNT:]
    predicted = interpolate(grid, LAT[mask, FIT_COUNT:], LON[mask, FIT_COUNT:])
    print(f"{name}: {mask.sum()} control points; median offset {np.median(grid[mask]) / 8:+.1f}/255; "
          f"held-out median magnitude {np.nanmedian(abs(held_out)):.1f} -> "
          f"{np.nanmedian(abs(held_out - predicted)):.1f}/255", flush=True)
    return grid


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    local_data = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData/Local"))
    parser.add_argument("--cache", type=Path, default=local_data / "Unphased/lunar-atlas")
    parser.add_argument("--out", type=Path, help=f"Defaults to {PROFILE} in the Atlas cache directory.")
    args = parser.parse_args()
    reference = args.cache / REFERENCE
    stamp = reference.stat()
    target = sample_nasa(nasa_preview(reference))
    wac = calibrate("WAC", wac_sites(args.cache), target)
    kaguya = calibrate("Kaguya", kaguya_sites(args.cache), target)
    if not ((wac != MISSING).any() or (kaguya != MISSING).any()):
        raise ValueError("Install a WAC or native Kaguya photo cache before calibration.")
    final = reference.stat()
    if (final.st_size, final.st_mtime_ns) != (stamp.st_size, stamp.st_mtime_ns):
        raise ValueError(f"{REFERENCE} changed while sampling. Rebuild the corrections.")
    path = args.out or args.cache / PROFILE
    path.parent.mkdir(parents=True, exist_ok=True)
    staging = path.with_suffix(f".{uuid4().hex}.part")
    try:
        header = struct.pack("<8sqq", MAGIC, stamp.st_size, stamp.st_mtime_ns // 100)
        values = np.stack((wac, kaguya), axis=-1).astype("<i2")
        staging.write_bytes(header + values.tobytes())
        staging.replace(path)
    finally:
        staging.unlink(missing_ok=True)
    print(path.resolve(), flush=True)


if __name__ == "__main__":
    main()
