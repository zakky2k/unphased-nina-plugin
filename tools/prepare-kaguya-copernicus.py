# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build native Atlas photo caches from local JAXA PDS originals."""

import argparse
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
import hashlib
import io
import json
from pathlib import Path
import re
import struct
import time
from zipfile import ZIP_STORED, ZipFile

import numpy as np
from PIL import Image

from kaguya_archive import SOURCE_BYTES, SOURCE_SIZE, complete_products, product_location

SOURCE = "https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/"
DATASET = "SLN-L-TC-5-ORTHO-MAP-V2.0"
PPD, TILE = 4096, 512
MID_REDUCTION, OVERVIEW_REDUCTION = 8, 32
WEST, EAST, SOUTH, NORTH = -27, -15, 3, 15
WIDTH, HEIGHT = (EAST - WEST) * PPD, (NORTH - SOUTH) * PPD
KEY = "copernicus-kaguya-native"
FILE_LIMIT = 3 << 30
PRODUCT_FORMAT = "unphased-kaguya-source-v1"
PRODUCT_LIMIT = 256 << 20
RESERVE = 300_000_000_000


@dataclass(frozen=True)
class SourceTile:
    image: Path
    west: int
    north: int
    provenance: dict


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def source_latitude(degrees: int) -> str:
    return f"{'N' if degrees >= 0 else 'S'}{abs(degrees):02d}"


def load_source(archives: list[Path], west: int, north: int) -> SourceTile:
    lon = west % 360
    folder = f"lon{lon:03d}/data"
    key = f"TCO_MAP_02_{source_latitude(north)}E{lon:03d}{source_latitude(north - 3)}E{lon + 3:03d}SC"
    stem = next((archive / folder / key for archive in archives
                 if all((archive / folder / (key + suffix)).is_file() for suffix in (".img", ".lbl", ".sha256"))), None)
    if stem is None:
        raise FileNotFoundError(f"Original is missing: {folder}/{key}.img")
    return read_source(stem.with_suffix(".img"))


def read_source(image: Path) -> SourceTile:
    if not (location := product_location(image.stem)):
        raise ValueError(f"{image.name}: invalid Kaguya product name")
    west, north = location
    lon = west % 360
    key = image.stem
    folder = f"lon{lon:03d}/data"
    label = image.with_suffix(".lbl")
    fields = dict(re.findall(r"^\s*([A-Z^][A-Z_0-9]*)\s*=\s*(.+?)\s*$", label.read_text(), re.M))
    expected = {
        "DATA_SET_ID": f'"{DATASET}"', "PRODUCT_ID": f'"{key}"', "^IMAGE": f'("{key}.img", 1 <BYTES>)',
        "MAP_PROJECTION_TYPE": '"SIMPLE CYLINDRICAL"', "COORDINATE_SYSTEM_NAME": '"PLANETOCENTRIC"',
        "POSITIVE_LONGITUDE_DIRECTION": '"EAST"', "BANDS": "1", "LINES": str(SOURCE_SIZE),
        "LINE_SAMPLES": str(SOURCE_SIZE), "SAMPLE_TYPE": "MSB_UNSIGNED_INTEGER", "SAMPLE_BITS": "16",
        "VALID_MINIMUM": "2", "VALID_MAXIMUM": "32766", "DUMMY": "0",
        "LOW_REPR_SATURATION": "1", "HIGH_REPR_SATURATION": "32767",
    }
    for field, value in expected.items():
        if fields.get(field) != value:
            raise ValueError(f"{label.name}: unexpected {field}")
    pitch = 1 / PPD
    coordinates = {
        "UPPER_LEFT_LATITUDE": north, "UPPER_LEFT_LONGITUDE": lon,
        "UPPER_RIGHT_LATITUDE": north, "UPPER_RIGHT_LONGITUDE": lon + 3 - pitch,
        "LOWER_LEFT_LATITUDE": north - 3 + pitch, "LOWER_LEFT_LONGITUDE": lon,
        "LOWER_RIGHT_LATITUDE": north - 3 + pitch, "LOWER_RIGHT_LONGITUDE": lon + 3 - pitch,
        "MAP_RESOLUTION": PPD, "MAP_PROJECTION_ROTATION": 0.0,
    }
    for field, value in coordinates.items():
        if abs(float(fields[field].split()[0]) - value) > 0.0000006:
            raise ValueError(f"{label.name}: unexpected {field}")
    if image.stat().st_size != SOURCE_BYTES:
        raise ValueError(f"{image.name}: unexpected source file size")
    sha = digest(image)
    if sha != image.with_suffix(".sha256").read_text().strip().upper():
        raise ValueError(f"{image.name}: SHA-256 mismatch")
    sample = np.memmap(image, mode="r", dtype=">u2", shape=(SOURCE_SIZE, SOURCE_SIZE))
    with image.open("rb") as stream:
        # Check the typed mapping independently via byte-addressed, big-endian reads.
        for row, col in ((0, 0), (3198, 8947), (SOURCE_SIZE - 1, SOURCE_SIZE - 1)):
            stream.seek(2 * (row * SOURCE_SIZE + col))
            if struct.unpack(">H", stream.read(2))[0] != sample[row, col]:
                raise ValueError(f"{image.name}: inconsistent independent sample")
    print(f"Verified {key}", flush=True)
    return SourceTile(image, west, north, {
        "product": key, "image": f"{SOURCE}{folder}/{key}.img", "label": f"{SOURCE}{folder}/{key}.lbl",
        "imageSha256": sha, "labelSha256": digest(label), "westSampleCentre": west, "northSampleCentre": north,
    })


def png(pixels: np.ndarray) -> bytes:
    buffer = io.BytesIO()
    Image.fromarray(pixels).save(buffer, "PNG", compress_level=2)
    return buffer.getvalue()


def reduce(grayscale: np.ndarray, valid: np.ndarray, pitch: int) -> np.ndarray:
    cells = (TILE // pitch, pitch, TILE // pitch, pitch)
    count = valid.reshape(cells).sum(axis=(1, 3))
    total = grayscale.reshape(cells).sum(axis=(1, 3))
    return np.stack((np.rint(total / np.maximum(1, count)), 255 * (count >= pitch ** 2 / 2)), axis=2).astype(np.uint8)


def render_tile(raw: np.ndarray, tone: np.ndarray) -> tuple[bytes, np.ndarray, np.ndarray, int]:
    valid = (raw > 0) & (raw <= 32767)
    grayscale = tone[raw]
    grayscale[~valid] = 0
    valid_pixels = int(valid.sum())
    pixels = grayscale if valid_pixels == TILE * TILE else np.stack((grayscale, valid.astype(np.uint8) * 255), axis=2)
    return png(pixels), reduce(grayscale, valid, MID_REDUCTION), reduce(grayscale, valid, OVERVIEW_REDUCTION), valid_pixels


def display_tone(black: int, white: int, shoulder: int) -> np.ndarray:
    brightness = np.log1p(np.maximum(0, np.arange(65536) - black) / shoulder)
    return np.rint(255 * np.minimum(1, brightness / np.log1p((white - black) / shoulder))).astype(np.uint8)


def downloaded(archives: list[Path]) -> set[tuple[int, int]]:
    return {(product.west, product.north) for product in complete_products(archives).values()}


def write_source_cache(source: SourceTile, destination: Path, pool: ThreadPoolExecutor, tone: np.ndarray,
                       report=None) -> None:
    raw = np.memmap(source.image, mode="r", dtype=">u2", shape=(SOURCE_SIZE, SOURCE_SIZE))
    medium = np.empty((SOURCE_SIZE // MID_REDUCTION, SOURCE_SIZE // MID_REDUCTION, 2), dtype=np.uint8)
    overview = np.empty((SOURCE_SIZE // OVERVIEW_REDUCTION, SOURCE_SIZE // OVERVIEW_REDUCTION, 2), dtype=np.uint8)
    staging = destination.with_suffix(".part")
    valid_count = 0
    with ZipFile(staging, "x", ZIP_STORED, allowZip64=False) as archive:
        for y in range(0, SOURCE_SIZE, TILE):
            if report and y % (TILE * 4) == 0:
                report(f"Tiling native Kaguya rows {y:,} of {SOURCE_SIZE:,}")
            strips = (raw[y:y + TILE, x:x + TILE] for x in range(0, SOURCE_SIZE, TILE))
            for col, (encoded, mid, coarse, valid) in enumerate(pool.map(lambda block: render_tile(block, tone), strips)):
                archive.writestr(f"{col}-{y // TILE}", encoded)
                for level, block, reduction in ((medium, mid, MID_REDUCTION), (overview, coarse, OVERVIEW_REDUCTION)):
                    top, left = y // reduction, col * TILE // reduction
                    level[top:top + block.shape[0], left:left + block.shape[1]] = block
                valid_count += valid
        for y in range(0, medium.shape[0], TILE):
            for x in range(0, medium.shape[1], TILE):
                block = medium[y:y + TILE, x:x + TILE]
                archive.writestr(f"m-{x // TILE}-{y // TILE}", png(block[:, :, 0] if np.all(block[:, :, 1]) else block))
        archive.writestr("overview.png", png(overview))
        archive.writestr("manifest.json", json.dumps({
            "format": PRODUCT_FORMAT, "key": source.provenance["product"],
            "width": SOURCE_SIZE, "height": SOURCE_SIZE, "tileSize": TILE,
            "geometry": {"westSampleCentre": source.west, "northSampleCentre": source.north, "pixelsPerDegree": PPD},
            "colourMatch": {"gains": [1, 1, 1]}, "source": source.provenance, "validPixels": valid_count,
            "tone": {"blackDN": 204, "whiteDN": 1482, "logScaleDN": 171}
        }))
    if staging.stat().st_size > PRODUCT_LIMIT:
        raise ValueError(f"{destination.name} exceeds the product cache limit")
    staging.rename(destination)


def build_downloaded(archives: list[Path], folder: Path, workers: int) -> None:
    import shutil
    tiles = downloaded(archives)
    pilot = {(west, north) for north in range(NORTH, SOUTH, -3) for west in range(WEST, EAST, 3)}
    queue = sorted(tiles - pilot, key=lambda tile: (tile[0] ** 2 + (tile[1] - 1.5) ** 2, tile))
    folder.mkdir(parents=True, exist_ok=True)
    tone = display_tone(204, 1482, 171)
    print(f"Snapshot: {len(tiles)} complete sources, {len(tiles & pilot)} in the Copernicus cache, {len(queue)} separate caches.", flush=True)
    errors = 0
    with ThreadPoolExecutor(max_workers=workers) as pool:
        for index, (west, north) in enumerate(queue, 1):
            lon = west % 360
            key = f"TCO_MAP_02_{source_latitude(north)}E{lon:03d}{source_latitude(north - 3)}E{lon + 3:03d}SC"
            destination = folder / (key + ".tiles")
            if destination.is_file():
                continue
            if shutil.disk_usage(folder).free < RESERVE + PRODUCT_LIMIT:
                raise OSError("Building the next cache would cross the 300 GB reserve.")
            start = time.monotonic()
            staging = destination.with_suffix(".part")
            if staging.exists():
                print(f"[{index}/{len(queue)}] {key}: move the previous partial aside to retry.", flush=True)
                errors += 1
                continue
            try:
                source = load_source(archives, west, north)
                write_source_cache(source, destination, pool, tone)
                print(f"[{index}/{len(queue)}] {key}: {destination.stat().st_size:,} bytes in {time.monotonic()-start:.1f}s", flush=True)
            except (OSError, ValueError, KeyError) as error:
                staging.unlink(missing_ok=True)
                errors += 1
                print(f"[{index}/{len(queue)}] {key}: {error}", flush=True)
    print(f"Cached {len(list(folder.glob('*.tiles')))} products; {errors} errors.", flush=True)
    if errors:
        raise ValueError("Some products could not be cached.")


def build(archives: list[Path], output: Path, workers: int) -> None:
    staging = output.with_name(output.name + ".part")
    report = output.with_suffix(".json")
    if any(path.exists() for path in (output, staging, report)):
        raise FileExistsError("Choose a fresh output name.")
    sources = [load_source(archives, west, north) for north in range(NORTH, SOUTH, -3) for west in range(WEST, EAST, 3)]
    hist = np.zeros(65536, dtype=np.int64)
    for source in sources:
        raw = np.memmap(source.image, mode="r", dtype=">u2", shape=(SOURCE_SIZE, SOURCE_SIZE))
        hist += np.bincount(raw[::16, ::16].ravel(), minlength=hist.size)
    hist[0] = 0
    hist[32768:] = 0
    counts = hist.cumsum()
    black, median, bright = (int(np.searchsorted(counts, counts[-1] * percentile))
                            for percentile in (.003, .5, .9999))
    shoulder = median - black
    white = round(bright * 1.25)
    if shoulder <= 0 or white <= median:
        raise ValueError("The sources have no usable brightness range.")
    # One curve for the region avoids tone discontinuities. The logarithmic
    # shoulder leaves headroom for bright crater rims above the pooled percentile.
    tone = display_tone(black, white, shoulder)
    middle = np.zeros((HEIGHT // MID_REDUCTION, WIDTH // MID_REDUCTION, 2), dtype=np.uint8)
    overview = np.zeros((HEIGHT // OVERVIEW_REDUCTION, WIDTH // OVERVIEW_REDUCTION, 2), dtype=np.uint8)
    provenance = {
        "format": "unphased-regional-photo-v1", "key": KEY, "width": WIDTH, "height": HEIGHT, "tileSize": TILE,
        "geometry": {"westSampleCentre": WEST, "northSampleCentre": NORTH, "pixelsPerDegree": PPD},
        "colourMatch": {"gains": [1, 1, 1]},
        "source": {"dataset": DATASET, "products": [source.provenance for source in sources],
                   "registration": "Published planetocentric source posts, without a relative shift."},
        "tone": {"blackDN": black, "whiteDN": white, "logScaleDN": shoulder, "validDn": [1, 32767]},
        "pyramid": {"overview": "overview.png", "overviewReduction": OVERVIEW_REDUCTION,
                    "midTilePrefix": "m-", "midReduction": MID_REDUCTION,
                    "method": "Valid-sample mean with half-coverage mask."},
    }
    output.parent.mkdir(parents=True, exist_ok=True)
    total_valid = 0
    try:
        with ZipFile(staging, "x", ZIP_STORED, allowZip64=False) as archive, ThreadPoolExecutor(max_workers=workers) as pool:
            for source in sources:
                raw = np.memmap(source.image, mode="r", dtype=">u2", shape=(SOURCE_SIZE, SOURCE_SIZE))
                x0 = (source.west - WEST) * PPD
                y0 = (NORTH - source.north) * PPD
                for y in range(0, SOURCE_SIZE, TILE):
                    strips = (raw[y:y + TILE, x:x + TILE] for x in range(0, SOURCE_SIZE, TILE))
                    results = pool.map(lambda block: render_tile(block, tone), strips)
                    for column, (encoded, medium, coarse, valid_count) in enumerate(results):
                        x = column * TILE
                        archive.writestr(f"{(x0 + x) // TILE}-{(y0 + y) // TILE}", encoded)
                        for level, block, reduction in ((middle, medium, MID_REDUCTION),
                                                        (overview, coarse, OVERVIEW_REDUCTION)):
                            top, left = (y0 + y) // reduction, (x0 + x) // reduction
                            level[top:top + block.shape[0], left:left + block.shape[1]] = block
                        total_valid += valid_count
                print(f"Tiled {source.provenance['product']}", flush=True)
            for y in range(0, middle.shape[0], TILE):
                for x in range(0, middle.shape[1], TILE):
                    block = middle[y:y + TILE, x:x + TILE]
                    archive.writestr(f"m-{x // TILE}-{y // TILE}", png(block[:, :, 0] if np.all(block[:, :, 1]) else block))
            archive.writestr("overview.png", png(overview))
            archive.writestr("manifest.json", json.dumps(provenance, indent=2))
        if staging.stat().st_size > FILE_LIMIT:
            raise ValueError("Built package exceeds the plugin's native Copernicus size limit.")
        archive_sha = digest(staging)
        provenance.update({"validPixels": total_valid, "bytes": staging.stat().st_size, "sha256": archive_sha})
        staging.rename(output)
        report.write_text(json.dumps(provenance, indent=2), encoding="utf-8")
        print(f"{output}: {provenance['bytes']:,} bytes, SHA-256 {archive_sha}", flush=True)
    finally:
        staging.unlink(missing_ok=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    original = parser.add_mutually_exclusive_group(required=True)
    original.add_argument("--archive", action="append", type=Path)
    original.add_argument("--image", type=Path, help="Build one original with its adjacent PDS label and SHA-256.")
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--workers", type=int, default=8, choices=range(1, 17), metavar="1–16")
    parser.add_argument("--all-downloaded", action="store_true", help="Build one package per downloaded product outside Copernicus.")
    args = parser.parse_args()
    if args.image:
        if args.all_downloaded:
            parser.error("--all-downloaded requires --archive")
        if args.out.exists():
            raise FileExistsError("Choose a fresh output name.")
        args.out.parent.mkdir(parents=True, exist_ok=True)
        source = read_source(args.image)
        tone = display_tone(204, 1482, 171)
        with ThreadPoolExecutor(max_workers=args.workers) as pool:
            write_source_cache(source, args.out, pool, tone, lambda message: print(message, flush=True))
    elif args.all_downloaded:
        build_downloaded(args.archive, args.out, args.workers)
    else:
        build(args.archive, args.out, args.workers)


if __name__ == "__main__":
    main()
