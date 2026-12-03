# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build an offline Atlas transfer bundle from already registered local caches."""

import argparse
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
import hashlib
import io
from itertools import batched
import json
from pathlib import Path
import shutil
import time
from zipfile import ZipFile, ZIP_STORED

import numpy as np
from PIL import Image

BASE_FILES = ("color-2025-full.tiles", "elevation-64.tiles", "polar-60n.tiles", "polar-60s.tiles")
SECTORS = tuple(f"e300{hemisphere}{longitude}" for hemisphere in "ns"
                for longitude in ("0450", "1350", "2250", "3150")) + ("p900n0000", "p900s0000")
WAC_FILES = tuple(f"wac-emp-{sector}-304-installed.tiles" for sector in SECTORS)
LUMA = np.array([54, 183, 19], dtype=np.int16)


@dataclass
class Tile:
    name: str
    png: bytes
    mode: str
    rgb_error: float = 0.0
    luma_error: float = 0.0


def optimize_tile(item: tuple[str, bytes]) -> Tile:
    name, png = item
    with Image.open(io.BytesIO(png)) as image:
        if image.format != "PNG" or max(image.size) > 512:
            raise ValueError(f"{name} has unexpected tile geometry")
        pixels = np.asarray(image.convert("RGBA"))
    alpha = pixels[:, :, 3]
    valid = alpha == 255
    if np.any((alpha != 0) & ~valid) or not np.any(valid):
        return Tile(name, png, "original")
    rgb = pixels[:, :, :3][valid].astype(np.int16)

    # Each palette entry is anchored to its original luminance. This retains fine
    # brightness texture while allowing chromatic variation to share a palette.
    y = (rgb @ LUMA.astype(np.int32) + 128) >> 8
    has_holes = not valid.all()
    palette_ids = np.minimum(y, 254) if has_holes else y
    counts = np.maximum(1, np.bincount(palette_ids, minlength=256))
    palette = np.stack([np.rint(np.bincount(palette_ids, weights=channel, minlength=256) / counts)
                        for channel in rgb.T], axis=1).astype(np.uint8)
    indices = np.full(valid.shape, 255, dtype=np.uint8)
    indices[valid] = palette_ids

    error = palette[palette_ids].astype(np.int16) - rgb
    rgb_error = np.abs(error)
    luma_error = np.abs(error @ LUMA.astype(np.int32))
    mean_rgb = float(rgb_error.mean())
    mean_luma = float(luma_error.mean() / 256)
    if (mean_rgb > 1.05 or mean_luma > .55 or
            np.count_nonzero(rgb_error > 5) * 100 > rgb_error.size or
            np.count_nonzero(luma_error > 320) * 100 > luma_error.size):
        # Keep the original anywhere the luminance-anchored palette cannot encode
        # the source faithfully, including exceptionally colourful terrain.
        return Tile(name, png, "original")

    output = Image.frombytes("P", (indices.shape[1], indices.shape[0]), indices.tobytes())
    output.putpalette(palette.tobytes())
    buffer = io.BytesIO()
    options = {"transparency": 255} if has_holes else {}
    output.save(buffer, "PNG", compress_level=5, **options)
    if buffer.tell() >= len(png):
        return Tile(name, png, "original")
    return Tile(name, buffer.getvalue(), "palette", mean_rgb, mean_luma)


def read_entry(archive: ZipFile, name: str, limit: int) -> bytes:
    entry = archive.getinfo(name)
    if not 0 < entry.file_size <= limit:
        raise ValueError(f"{name} has an unexpected decompressed size")
    with archive.open(entry) as stream:
        data = stream.read(limit + 1)
    if len(data) != entry.file_size:
        raise ValueError(f"{name} does not match its declared size")
    return data


def repack(source: Path, destination: Path, workers: ThreadPoolExecutor) -> dict:
    start = time.monotonic()
    palette_tiles = original_tiles = 0
    worst_rgb = worst_luma = 0.0
    with ZipFile(source) as incoming, ZipFile(destination, "x", ZIP_STORED) as output:
        output.writestr("manifest.json", read_entry(incoming, "manifest.json", 64 << 10))
        for batch in batched((name for name in incoming.namelist() if name != "manifest.json"), 32):
            entries = ((name, read_entry(incoming, name, 5 * 512 * 512 + 65536)) for name in batch)
            for tile in workers.map(optimize_tile, entries):
                output.writestr(tile.name, tile.png)
                if tile.mode == "palette":
                    palette_tiles += 1
                    worst_rgb = max(worst_rgb, tile.rgb_error)
                    worst_luma = max(worst_luma, tile.luma_error)
                else:
                    original_tiles += 1
    return {"name": source.name, "sourceBytes": source.stat().st_size, "bundleBytes": destination.stat().st_size,
            "paletteTiles": palette_tiles, "originalTiles": original_tiles, "worstMeanRgb": worst_rgb,
            "worstMeanLuma": worst_luma, "elapsedSeconds": round(time.monotonic() - start, 2)}


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def build(source: Path, bundle: Path, workers: int) -> None:
    inputs = BASE_FILES + WAC_FILES
    optional = "copernicus-kaguya-installed.tiles"
    if (source / optional).is_file():
        inputs += (optional,)
    missing = [name for name in inputs if not (source / name).is_file()]
    if missing:
        raise FileNotFoundError("Install the source cache files first: " + ", ".join(missing))
    package = bundle.with_suffix(".zip")
    report = bundle.with_suffix(".json")
    partial_zip = package.with_name(package.name + ".part")
    staging = bundle.with_name(bundle.name + ".building")
    if any(path.exists() for path in (bundle, package, partial_zip, report, staging)):
        raise FileExistsError("Choose a fresh output name.")
    staging.mkdir(parents=True)
    stats = []
    with ThreadPoolExecutor(max_workers=workers) as pool:
        for name in inputs:
            original, destination = source / name, staging / name
            if name in WAC_FILES:
                stats.append(repack(original, destination, pool))
                print(json.dumps(stats[-1]), flush=True)
            else:
                shutil.copyfile(original, destination)
                print(f"{name}: copied {destination.stat().st_size:,} bytes", flush=True)
    index = [{"Name": name, "Bytes": (staging / name).stat().st_size, "Sha256": digest(staging / name)}
             for name in inputs]
    manifest = staging / "atlas-cache-bundle.json"
    manifest.write_text(json.dumps({"Version": 1, "Files": index}, indent=2), encoding="utf-8")
    staging.rename(bundle)

    with ZipFile(partial_zip, "x", ZIP_STORED, allowZip64=True) as archive:
        for name in ("atlas-cache-bundle.json",) + inputs:
            archive.write(bundle / name, f"{bundle.name}/{name}")
    partial_zip.rename(package)
    report.write_text(json.dumps({"sourceBytes": sum((source / name).stat().st_size for name in inputs),
                                  "packageBytes": package.stat().st_size, "packageSha256": digest(package),
                                  "files": stats}, indent=2), encoding="utf-8")
    print(f"{package}: {package.stat().st_size:,} bytes", flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="installed Atlas cache folder")
    parser.add_argument("bundle", type=Path, help="new bundle folder, a ZIP is also created alongside it")
    parser.add_argument("--workers", type=int, default=8, choices=range(1, 17), metavar="1–16")
    args = parser.parse_args()
    build(args.source, args.bundle, args.workers)


if __name__ == "__main__":
    main()
