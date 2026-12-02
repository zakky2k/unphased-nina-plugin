#!/usr/bin/env python3
"""Convert the LROC WAC_EMP north polar colour mosaic into an Unphased polar photo cache.

The three published 152 px/degree polar-stereographic RDR bands share one 9312 by 9312 sample
grid. This script reads their attached PDS3 labels, builds a per-band validity mask from the
label's special values, measures how that grid is really oriented against the LOLA polar cap,
estimates one fixed colour match against the installed base photo over the 62 to 68 degree
overlap, and writes registered RGBA tiles (alpha is the valid-data mask) plus the sidecar the
sampler reads.

Stages, run in order:
  inspect    labels, sample ranges, coverage by latitude
  register   orientation, pixel centre, and the base-photo fill check
  match      colour/exposure coefficients over the documented overlap annulus
  convert    tiles, sidecar, previews

Nothing here writes into the plugin's own cache folder unless --out points there.
"""

import argparse
import io
import json
import math
import os
import re
import zipfile
from datetime import datetime, timezone

import numpy as np
from PIL import Image

RADIUS_KM = 1737.4
TILE = 512
BAND_FILES = {
    "red": "WAC_EMP_643NM_P900N0000_152P",
    "green": "WAC_EMP_566NM_P900N0000_152P",
    "blue": "WAC_EMP_415NM_P900N0000_152P",
}
BAND_URL = ("https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/"
            "WAC_EMP/{pid}.IMG")
CITATION = ("NASA/LROC WAC empirically normalized polar mosaics, PDS3 volume LROLRC_2001, "
            "product {product} v1.3, polar stereographic 200 m/px, "
            "60-90N, photometrically normalized to 30/0/30.")

# The label's ISIS core special values, as the 32-bit little-endian sample patterns they occupy.
SPECIAL_PATTERNS = {
    0xFF7FFFFB: "null",
    0xFF7FFFFC: "lowRepresentativeSaturation",
    0xFF7FFFFD: "lowInstrumentSaturation",
    0xFF7FFFFE: "highInstrumentSaturation",
    0xFF7FFFFF: "highRepresentativeSaturation",
}

# The eight ways a square grid can sit on a square map, as (a, b, c, d) with
# (x, y) -> (a x + b y, c x + d y) about the projection centre. The label's CENTER_LONGITUDE and
# MAP_PROJECTION_ROTATION do not decide between them, as the LOLA cap notes already record.
DIHEDRALS = {
    "identity": (1, 0, 0, 1), "rot-90": (0, 1, -1, 0), "rot-180": (-1, 0, 0, -1),
    "rot-270": (0, -1, 1, 0), "mirror-x": (-1, 0, 0, 1), "mirror-y": (1, 0, 0, -1),
    "mirror-diagonal": (0, 1, 1, 0), "mirror-antidiagonal": (0, -1, -1, 0),
}


def label_pairs(text):
    """PDS3 assignments, nested keys prefixed by their OBJECT name and lower-cased."""
    pairs, stack = {}, []
    for line in text.splitlines():
        stripped = line.strip()
        match = re.match(r"^(OBJECT|END_OBJECT)\s*=\s*(\w+)", stripped)
        if match:
            if match.group(1) == "OBJECT":
                stack.append(match.group(2).lower())
            elif stack:
                stack.pop()
            continue
        match = re.match(r"^\^?([A-Z][A-Z0-9_]+)\s*=\s*(.+?)\s*$", stripped)
        if not match:
            continue
        key = match.group(1).lower()
        value = re.split(r"\s*/\*", match.group(2))[0].strip()
        name = ".".join(stack + [key]) if stack else key
        pairs.setdefault(name, value)
    return pairs


def number(pairs, key):
    return float(re.match(r"^([-+0-9.eE]+)", pairs[key]).group(1))


def read_label(path):
    # PDS3 fixed-length records: the label is LABEL_RECORDS records at the front, and a bare END
    # line closes it. Find the record size first, then read exactly the label so the END search
    # cannot stop at the first END_OBJECT.
    with open(path, "rb") as handle:
        head = handle.read(1 << 13).decode("ascii", errors="replace")
    record = re.search(r"^RECORD_BYTES\s*=\s*(\d+)", head, re.M)
    records = re.search(r"^LABEL_RECORDS\s*=\s*(\d+)", head, re.M)
    if not record or not records:
        raise SystemExit(f"{path}: no RECORD_BYTES / LABEL_RECORDS in the first record")
    label_bytes = int(record.group(1)) * int(records.group(1))
    with open(path, "rb") as handle:
        raw = handle.read(label_bytes)
    text = raw.decode("ascii", errors="replace")
    end = re.search(r"^END\s*$", text, re.M)
    if not end:
        raise SystemExit(f"{path}: the PDS3 label has no END line inside {label_bytes} bytes")
    label = text[:end.end()].rstrip() + "\n"
    pairs = label_pairs(label)
    record_bytes = int(number(pairs, "record_bytes"))
    label_records = int(number(pairs, "label_records"))
    lines = int(number(pairs, "image.lines"))
    samples = int(number(pairs, "image.line_samples"))
    if pairs["record_type"] != "FIXED_LENGTH" or pairs["image.sample_type"] != "PC_REAL":
        raise SystemExit(f"{path}: expected FIXED_LENGTH PC_REAL, got "
                         f"{pairs['record_type']} {pairs['image.sample_type']}")
    if record_bytes != samples * 4 or int(number(pairs, "file_records")) != lines + label_records:
        raise SystemExit(f"{path}: {record_bytes} x {pairs['file_records']} does not describe "
                         f"{lines} x {samples} float samples")
    projection = "image_map_projection."
    return {
        "pairs": pairs, "label": label, "lines": lines, "samples": samples,
        "labelBytes": record_bytes * label_records, "dataOffset": record_bytes * label_records,
        "mapScaleKm": number(pairs, projection + "map_scale") / 1000.0,
        "centreLongitude": number(pairs, projection + "center_longitude"),
        "rotation": number(pairs, projection + "map_projection_rotation"),
        "lineOffset": number(pairs, projection + "line_projection_offset"),
        "sampleOffset": number(pairs, projection + "sample_projection_offset"),
        "minimumLatitude": number(pairs, projection + "minimum_latitude"),
        "productId": pairs["product_id"], "version": pairs["product_version_id"],
        "creationTime": pairs["product_creation_time"],
        "filterName": pairs["image.filter_name"], "bandwidthNm": pairs.get("image.bandwidth"),
    }


def sha256(path):
    import hashlib
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 22), b""):
            digest.update(chunk)
    return digest.hexdigest()


class Band:
    """One mapped band: float samples plus the valid-data mask from the label's special values."""

    def __init__(self, path):
        self.path = path
        self.meta = read_label(path)
        shape = (self.meta["lines"], self.meta["samples"])
        self.samples = np.memmap(path, dtype="<f4", mode="r", offset=self.meta["dataOffset"],
                                 shape=shape)
        self.bits = np.memmap(path, dtype="<u4", mode="r", offset=self.meta["dataOffset"],
                              shape=shape)
        self.valid = None

    def mask(self):
        if self.valid is not None:
            return self.valid
        mask = np.ones(self.samples.shape, dtype=bool)
        counts = {name: 0 for name in SPECIAL_PATTERNS.values()}
        for start in range(0, self.samples.shape[0], 256):
            block = self.bits[start:start + 256]
            keep = np.isfinite(self.samples[start:start + 256])
            for pattern, name in SPECIAL_PATTERNS.items():
                bad = block == pattern
                counts[name] += int(bad.sum())
                keep &= ~bad
            mask[start:start + 256] = keep
        self.special = counts
        self.valid = mask
        return mask


class Geometry:
    """The plugin's polar convention: sample i covers [i, i + 1) with its centre at i + 0.5."""

    def __init__(self, size, scale_km, centre, orientation="identity", north=True, centre_row=None):
        self.size = size
        self.scale_km = scale_km
        self.centre = float(centre)
        self.centre_row = float(centre if centre_row is None else centre_row)
        self.orientation = orientation
        self.north = north

    def as_dict(self):
        a, b, c, d = DIHEDRALS[self.orientation]
        return {"size": self.size, "mapScaleKm": self.scale_km, "centreColumn": self.centre,
                "centreRow": self.centre_row, "orientation": self.orientation, "north": self.north,
                "matrix": {"a": a, "b": b, "c": c, "d": d},
                "indexRuleCentre": self.size / 2.0 - 0.5,
                "labelOffsetCentre": self.size / 2.0 - 1.5}

    def forward(self, latitude, longitude):
        """Planetocentric degrees to continuous grid coordinates."""
        rho = 2.0 * RADIUS_KM * np.tan(np.radians(90.0 - np.abs(latitude)) / 2.0)
        angle = np.radians(longitude)
        sign = 1.0 if self.north else -1.0
        x = rho * np.sin(angle) / self.scale_km
        y = sign * rho * np.cos(angle) / self.scale_km
        a, b, c, d = DIHEDRALS[self.orientation]
        return (self.centre + a * x + b * y, self.centre_row + c * x + d * y)

    def inverse(self, col, row):
        """Continuous grid coordinates to planetocentric degrees."""
        a, b, c, d = DIHEDRALS[self.orientation]
        dx, dy = np.asarray(col) - self.centre, np.asarray(row) - self.centre_row
        ux, uy = a * dx + c * dy, b * dx + d * dy
        distance = np.hypot(ux, uy) * self.scale_km
        sign = 1.0 if self.north else -1.0
        latitude = sign * (90.0 - 2.0 * np.degrees(np.arctan(distance / (2.0 * RADIUS_KM))))
        longitude = np.degrees(np.arctan2(ux, sign * uy)) % 360.0
        return latitude, longitude


def latitude_of(radius_pixels, scale_km):
    return 90.0 - 2.0 * np.degrees(np.arctan(radius_pixels * scale_km / (2.0 * RADIUS_KM)))


def encode(values, white):
    """Encode normalized reflectance in the same sRGB space as the NASA 2025 cache."""
    linear = np.clip(values, 0.0, None) / white
    return 255.0 * np.where(linear <= .0031308, 12.92 * linear,
                            1.055 * np.power(linear, 1.0 / 2.4) - .055)


# Named ground for the preview pairs. The three polar sites are far apart in longitude, which is
# what makes a mirror or a rotation show up as a wrong feature rather than a subtle shift.
CROPS = (
    ("hermite-a", 87.9403, -51.0219),
    ("peary", 88.66, 32.9),
    ("rozhenov", 87.32, -133.28),
    ("transition-70n", 70.4, -51.0),
)


def box_mean(values, size):
    """Vectorized box average of a 2-D field, for the high-pass both fields share."""
    integral = np.cumsum(np.cumsum(values, axis=0), axis=1)

    def prefix(y, x):
        y = np.clip(y, -1, values.shape[0] - 1)
        x = np.clip(x, -1, values.shape[1] - 1)
        out = integral[y, x]
        out[y < 0] = 0
        out[x < 0] = 0
        return out

    half = size // 2
    ys, xs = np.indices(values.shape)
    total = (prefix(ys + half, xs + half) - prefix(ys - half - 1, xs + half)
             - prefix(ys + half, xs - half - 1) + prefix(ys - half - 1, xs - half - 1))
    width = (np.minimum(ys + half, values.shape[0] - 1) - np.maximum(ys - half - 1, -1)) * \
            (np.minimum(xs + half, values.shape[1] - 1) - np.maximum(xs - half - 1, -1))
    return total / np.maximum(width, 1)


def highpass(values, size):
    return values - box_mean(values, size)


def ncc(a, b):
    a = a - a.mean()
    b = b - b.mean()
    denominator = math.sqrt(float((a * a).sum()) * float((b * b).sum()))
    return float((a * b).sum() / denominator) if denominator > 0 else 0.0


class EquirectPhoto:
    """Sample the installed equirectangular JPEG photo cache in the cache's own 8-bit space."""

    def __init__(self, path, width, height, rows_above=None):
        self.archive = zipfile.ZipFile(path)
        self.width = width
        self.height = height
        self.columns = (width + TILE - 1) // TILE
        self.tile_rows = (height + TILE - 1) // TILE
        rows_above = rows_above if rows_above is not None else height
        self.raster = np.zeros((min(rows_above, height), width, 3), dtype=np.uint8)
        for row in range((rows_above + TILE - 1) // TILE):
            for column in range(self.columns):
                name = f"{column}-{row}"
                if name not in self.archive.namelist():
                    continue
                with self.archive.open(name) as handle:
                    image = Image.open(io.BytesIO(handle.read())).convert("RGB")
                block = np.asarray(image, dtype=np.uint8)
                top, left = row * TILE, column * TILE
                rows = min(block.shape[0], self.raster.shape[0] - top,
                           (self.height - top) if top < self.height else 0)
                columns = min(block.shape[1], self.width - left)
                if rows > 0 and columns > 0:
                    self.raster[top:top + rows, left:left + columns] = block[:rows, :columns]
        self.raster = self.raster.astype(np.float32)

    def sample(self, latitude, longitude):
        u = (np.asarray(longitude) % 360.0) / 360.0
        v = 0.5 - np.asarray(latitude) / 180.0
        col = np.clip(u * self.width - 0.5, 0, self.width - 1.001)
        row = np.clip(v * self.height - 0.5, 0, self.raster.shape[0] - 1.001)
        x0 = np.floor(col).astype(np.int64)
        y0 = np.floor(row).astype(np.int64)
        x1 = np.minimum(x0 + 1, self.width - 1)
        y1 = np.minimum(y0 + 1, self.raster.shape[0] - 1)
        fx, fy = (col - x0)[..., None], (row - y0)[..., None]
        return (self.raster[y0, x0] * (1 - fx) * (1 - fy) + self.raster[y1, x0] * (1 - fx) * fy
                + self.raster[y0, x1] * fx * (1 - fy) + self.raster[y1, x1] * fx * fy)

    def statistics_by_latitude(self, step=2.0):
        """Mean and spread of the cache samples per latitude band: the albedo fill shows here."""
        out = {}
        rows = np.arange(self.raster.shape[0])
        latitudes = 90.0 - (rows + 0.5) / self.height * 180.0
        for degree in np.arange(40.0, 90.0, step):
            keep = (latitudes >= degree) & (latitudes < degree + step)
            if not keep.any():
                continue
            block = self.raster[keep]
            out[f"{degree:.0f}"] = {
                "mean": [round(float(value), 2) for value in block.reshape(-1, 3).mean(axis=0)],
                "std": [round(float(value), 2) for value in block.reshape(-1, 3).std(axis=0)],
                "identicalNeighbourRowPairs": int(sum(
                    np.array_equal(block[i], block[i + 1]) for i in range(0, block.shape[0] - 1, 7))),
                "checkedNeighbourRowPairs": len(range(0, block.shape[0] - 1, 7)),
            }
        return out


def main():
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--sources", required=True, help="folder holding the three published IMG files")
    parser.add_argument("--out", help="folder for the converted cache and sidecar")
    parser.add_argument("--report", required=True, help="JSON report path")
    parser.add_argument("--previews", help="folder for preview PNGs")
    parser.add_argument("--photo", default=os.path.expandvars(
        r"%LOCALAPPDATA%\Unphased\lunar-atlas\color-2025-full.tiles"),
        help="installed equirectangular photo cache: registration target and colour reference")
    parser.add_argument("--photo-size", default="27360,13680")
    parser.add_argument("--lola", default=os.path.expandvars(
        r"%USERPROFILE%\Documents\Lunar Atlas Source Archive\LOLA\PDS\polar\120m\ldem_75n_120m.img"),
        help="LOLA polar cap the mosaic is registered against; defaults to the source archive copy")
    parser.add_argument("--lola-size", type=int, default=7624)
    parser.add_argument("--lola-scale-m", type=float, default=120.0)
    parser.add_argument("--stages", default="inspect,register,match,convert")
    parser.add_argument("--overlap", default="62,68", help="overlap annulus used for the colour match")
    parser.add_argument("--key", default="wac-emp-north-152n")
    parser.add_argument("--state", help="JSON file carrying measured geometry and coefficients between stages")
    parser.add_argument("--use-label-geometry", action="store_true",
                        help="use the north WAC label origin and verified orientation for the pilot")
    args = parser.parse_args()

    stages = [stage.strip() for stage in args.stages.split(",") if stage.strip()]
    state = json.load(open(args.state, encoding="utf-8")) if args.state and os.path.exists(args.state) else {}
    report = {"generatedUtc": datetime.now(timezone.utc).isoformat(timespec="seconds"), "stages": stages}

    paths = {band: os.path.join(args.sources, f"{pid}.IMG") for band, pid in BAND_FILES.items()}
    bands = {}
    report["sources"] = {}
    for name, path in paths.items():
        if not os.path.exists(path):
            raise SystemExit(f"missing source {path}")
        band = Band(path)
        bands[name] = band
        pairs = band.meta["pairs"]
        report["sources"][name] = {
            "productId": band.meta["productId"], "version": band.meta["version"],
            "productCreationTime": band.meta["creationTime"], "filterName": band.meta["filterName"],
            "bandwidthNm": band.meta["bandwidthNm"], "file": os.path.basename(path),
            "bytes": os.path.getsize(path), "sha256": sha256(path),
            "url": BAND_URL.format(pid=BAND_FILES[name]),
            "citation": CITATION.format(product=BAND_FILES[name]),
            "lines": band.meta["lines"], "lineSamples": band.meta["samples"],
            "sampleType": pairs["image.sample_type"], "sampleBits": pairs["image.sample_bits"],
            "mapProjection": pairs["image_map_projection.map_projection_type"],
            "latitudeType": pairs["image_map_projection.projection_latitude_type"],
            "centreLatitude": number(pairs, "image_map_projection.center_latitude"),
            "centreLongitude": band.meta["centreLongitude"],
            "mapProjectionRotation": band.meta["rotation"],
            "mapScale": pairs["image_map_projection.map_scale"],
            "mapResolution": pairs["image_map_projection.map_resolution"],
            "lineProjectionOffset": band.meta["lineOffset"],
            "sampleProjectionOffset": band.meta["sampleOffset"],
            "minimumLatitude": band.meta["minimumLatitude"],
            "maximumLatitude": number(pairs, "image_map_projection.maximum_latitude"),
            "easternmostLongitude": pairs["image_map_projection.easternmost_longitude"],
            "specialValues": {label: f"0x{pattern:08X}" for pattern, label in SPECIAL_PATTERNS.items()},
            "labelBytes": band.meta["labelBytes"], "dataOffset": band.meta["dataOffset"],
        }
        print(f"{name}: {band.meta['productId']} {band.meta['lines']}x{band.meta['samples']} "
              f"{pairs['image.sample_type']} offsets {band.meta['lineOffset']}/"
              f"{band.meta['sampleOffset']} sha256 {report['sources'][name]['sha256'][:16]}")
    labels = [band.meta for band in bands.values()]
    if len({(meta["lines"], meta["samples"], meta["mapScaleKm"], meta["lineOffset"])
            for meta in labels}) != 1:
        raise SystemExit("the three bands are not on one registered grid")
    # LROC SIS gives a one-based sample origin of offset + 1. Pixel i is centred at i + .5 here.
    # The north-cap row uses the label offset magnitude and the independently checked orientation.
    nominal = Geometry(labels[0]["lines"], labels[0]["mapScaleKm"], labels[0]["sampleOffset"] + .5,
                       centre_row=labels[0]["lineOffset"] + .5)
    report["nominalGeometry"] = nominal.as_dict()
    report["labelOffsets"] = {"line": labels[0]["lineOffset"], "sample": labels[0]["sampleOffset"],
                              "edgeCentre": [nominal.centre, nominal.centre_row]}
    if args.use_label_geometry:
        state.update(orientation="identity", centre=nominal.centre, centreRow=nominal.centre_row)
    print(f"label-derived centre in edge coordinates: {nominal.centre}, {nominal.centre_row}")

    if "inspect" in stages:
        report["coverage"] = {}
        size = nominal.size
        cols = np.arange(size) + .5
        counts = np.zeros(31)
        totals = np.zeros(31)
        for row in range(0, size, 256):
            row_lat = latitude_of(np.hypot(cols[None, :] - nominal.centre,
                                           (row + np.arange(min(256, size - row)) + .5)[:, None] - nominal.centre_row),
                                  nominal.scale_km)
            bins = np.clip(np.floor(row_lat).astype(np.int64) - 59, 0, 30)
            for name, band in bands.items():
                keep = band.mask()[row:row + 256]
                if name == "red":
                    totals += np.bincount(bins.ravel(), weights=np.ones(bins.size), minlength=31)
                counts_key = f"counts_{name}"
                store = report["coverage"].setdefault(name, {})
                array = store.setdefault("_counts", np.zeros(31))
                array += np.bincount(bins.ravel(), weights=keep.ravel(), minlength=31)
        for name, band in bands.items():
            store = report["coverage"][name]
            percent = np.array([np.percentile(band.samples[start:start + 512][band.valid[start:start + 512]],
                                              [0.1, 0.5, 2.5, 50, 90, 97.5, 99.5, 99.9, 100])
                                for start in range(0, size, 512)])
            mean_percent, top_percent = percent.mean(axis=0), percent.max(axis=0)
            counts = store.pop("_counts")
            store.update({
                "validSamples": int(band.valid.sum()), "validFraction": round(float(band.valid.mean()), 6),
                "specialValueSamples": band.special,
                "percentilesMethod": "mean of the percentiles of each 512-row chunk; used to pick the "
                                     "8-bit scale, so the quantization keeps the top of the range inside 255",
                "percentiles": {f"p{key}": round(float(value), 6) for key, value in
                                zip(["0.1", "0.5", "2.5", "50", "90", "97.5", "99.5", "99.9"], mean_percent[:8])},
                "maximum": round(float(top_percent[8]), 6),
                "validByLatitude": {f"{59 + index}-{60 + index}": [int(counts[index]), int(totals[index])]
                                    for index in range(31) if totals[index]},
            })
            state.setdefault("whites", {})[name] = float(mean_percent[7])
            print(f"{name}: {band.valid.mean() * 100:.2f}% valid, median {mean_percent[3]:.4f}, "
                  f"p99.9 {mean_percent[7]:.4f}, max {top_percent[8]:.4f}, special "
                  f"{ {key: value for key, value in band.special.items() if value} }")
            for degree in range(60, 90, 6):
                index = degree - 59
                print(f"   {degree}-{degree + 1} N: {int(counts[index])}/{int(totals[index])}")
        # Hermite A sits at 87.9403 N, 51.0219 W: report what the mosaic carries right there.
        hermite = {}
        col, row = nominal.forward(87.9403, -51.0219)
        box = bands["red"].samples[int(row) - 50:int(row) + 50, int(col) - 50:int(col) + 50]
        keep = np.isfinite(box)
        for name, band in bands.items():
            patch = band.samples[int(row) - 50:int(row) + 50, int(col) - 50:int(col) + 50]
            valid = band.valid[int(row) - 50:int(row) + 50, int(col) - 50:int(col) + 50]
            hermite[name] = {"validFraction": round(float(valid.mean()), 4),
                             "median": round(float(np.median(patch[valid])), 5) if valid.any() else None,
                             "min": round(float(patch[valid].min()), 5) if valid.any() else None,
                             "max": round(float(patch[valid].max()), 5) if valid.any() else None}
        report["hermiteA"] = {"gridCentre": [float(col), float(row)], "bands": hermite}
        print("Hermite A 100x100 sample box:", json.dumps(hermite))

    if "register" in stages:
        photo_width, photo_height = (int(value) for value in args.photo_size.split(","))
        photo = EquirectPhoto(args.photo, photo_width, photo_height,
                              rows_above=int(photo_height * (90 - 55) / 180) + TILE)
        report["basePhotoByLatitude"] = photo.statistics_by_latitude()
        print("base photo cache samples by latitude (fill boundary check):")
        for degree, row in report["basePhotoByLatitude"].items():
            if int(degree) >= 60:
                print(f"   {degree}-{float(degree) + 2} N mean {row['mean']} std {row['std']} "
                      f"identical rows {row['identicalNeighbourRowPairs']}/{row['checkedNeighbourRowPairs']}")

        # Reference grid: whole degrees of the cap at a stride of the WAC's own pixels, in the
        # identity convention. Every candidate orientation samples the same two fields.
        stride = 6
        edge = int(2 * (2 * RADIUS_KM * math.tan(math.radians(90 - 72) / 2) / nominal.scale_km))
        edge = min(edge, nominal.size)
        origin = int(nominal.centre - edge / 2)
        span = np.arange(origin, min(origin + edge, nominal.size), stride)
        rows, cols = np.meshgrid(span, span, indexing="ij")
        keep = np.hypot(cols - nominal.centre, rows - nominal.centre) * nominal.scale_km < \
            2 * RADIUS_KM * math.tan(math.radians(90 - 72.5) / 2)
        red = bands["red"]
        report["orientationSearch"] = {}
        for orientation in DIHEDRALS:
            candidate = Geometry(nominal.size, nominal.scale_km, nominal.centre, orientation)
            latitude, longitude = candidate.inverse(cols + .5, rows + .5)
            inside = np.abs(latitude) >= 75.0
            photo_block = photo.sample(np.clip(latitude, -89.9, 89.9), longitude).mean(axis=2)
            wac = np.asarray(red.samples[rows, cols], dtype=np.float64)
            valid = keep & inside & red.mask()[rows, cols] & np.isfinite(photo_block)
            photo_hp = highpass(np.where(valid, photo_block, np.nan_to_num(np.nanmean(photo_block[valid]))), 12)
            wac_hp = highpass(np.where(valid, wac, np.nanmean(wac[valid])), 12)
            score = ncc(wac_hp[valid], photo_hp[valid])
            report["orientationSearch"][orientation] = {
                "photoCorrelation": round(score, 4), "samples": int(valid.sum())}
            print(f"orientation {orientation:18s} WAC 643 vs base photo r = {score:+.4f} "
                  f"({int(valid.sum())} samples)")

        # The LOLA cap is the independent check: its own transform is already settled by
        # measurements in LolaPolarGrid, and albedo edges and slope magnitude both mark the same
        # craters regardless of how either product is exposed.
        lola = np.memmap(args.lola, dtype="<i2", mode="r", shape=(args.lola_size, args.lola_size))
        lola_centre = args.lola_size / 2.0 - 0.5
        lola_scale = args.lola_scale_m / 1000.0
        report["lolaGeometry"] = {"size": args.lola_size, "centre": lola_centre,
                                  "mapScaleKm": lola_scale}

        # Robust LOLA comparison over the whole annulus at the reference stride. Slope energy from
        # the cap and the albedo gradient of the mosaic mark the same crater rims, and neither
        # depends on how the other product is exposed.
        for orientation in DIHEDRALS:
            candidate = Geometry(nominal.size, nominal.scale_km, nominal.centre, orientation)
            latitude, longitude = candidate.inverse(cols + .5, rows + .5)
            lola_col, lola_row = candidate_grid(candidate, lola_centre, lola_scale, latitude, longitude)
            x0 = np.floor(lola_col).astype(np.int64)
            y0 = np.floor(lola_row).astype(np.int64)
            ok = ((x0 >= 1) & (y0 >= 1) & (x0 < args.lola_size - 2) & (y0 < args.lola_size - 2)
                  & (np.abs(latitude) >= 76.0) & keep)
            heights = np.full(rows.shape, np.nan)
            heights[ok] = lola[y0[ok], x0[ok]]
            filled = np.where(np.isfinite(heights), np.abs(heights), 0.0)
            energy = np.zeros_like(filled)
            energy[1:-1, :] = np.abs(filled[2:, :] - filled[:-2, :])
            energy[:, 1:-1] += np.abs(filled[:, 2:] - filled[:, :-2])
            wac = np.asarray(red.samples[rows, cols], dtype=np.float64)
            valid = ok & red.mask()[rows, cols]
            wac_hp = highpass(np.where(valid, wac, np.nanmean(wac[valid])), 12)
            energy_hp = highpass(energy, 12)
            score = ncc(wac_hp[valid], energy_hp[valid])
            report["orientationSearch"][orientation]["lolaSlopeEnergyCorrelation"] = round(score, 4)
            report["orientationSearch"][orientation]["lolaSamples"] = int(valid.sum())
            print(f"orientation {orientation:18s} WAC 643 vs LOLA slope energy r = {score:+.4f}")
        best = max((name for name in DIHEDRALS),
                   key=lambda name: report["orientationSearch"][name]["lolaSlopeEnergyCorrelation"])
        report["orientationSearch"]["bestAgainstLola"] = best
        best_photo = max(DIHEDRALS,
                         key=lambda name: report["orientationSearch"][name]["photoCorrelation"])
        report["orientationSearch"]["bestAgainstBasePhoto"] = best_photo
        state["orientation"] = best
        state["centre"] = nominal.centre
        print(f"best against LOLA: {best}; best against the base photo: {best_photo}")

        # Fine registration on named landmarks: the ring-filtered window test decides both the
        # orientation at fine scale and whether the pole sits at the index rule or at the label's
        # projection offset.
        report["fineRegistration"] = {}
        for name in DIHEDRALS:
            candidate = Geometry(nominal.size, nominal.scale_km, nominal.centre, name)
            window = matched_filter_registration(red, candidate, lola, lola_centre, lola_scale,
                                                 *CROPS[0][1:])
            report["fineRegistration"][name] = window
            print(f"fine registration {name:18s} unshifted {window['unshiftedScore']:+.4f} -> "
                  f"{window['bestScore']:+.4f} at shift {window['bestShiftPixels']} px "
                  f"({window['bestShiftKilometres']} km)")
        fine_best = max(DIHEDRALS,
                        key=lambda name: report["fineRegistration"][name]["bestScore"])
        report["fineRegistration"]["bestByRingFilter"] = fine_best
        print(f"ring-filter winner: {fine_best} (LOLA slope energy picked {best}, "
              f"base photo picked {best_photo})")
        chosen = Geometry(nominal.size, nominal.scale_km, nominal.centre, fine_best)
        shifts = []
        report["fineRegistration"]["landmarks"] = {}
        for label, latitude, longitude in CROPS:
            window = matched_filter_registration(red, chosen, lola, lola_centre, lola_scale,
                                                 latitude, longitude)
            window["lolaCoversWindow"] = bool(latitude >= 75.0)
            report["fineRegistration"]["landmarks"][label] = window
            if latitude >= 75.0:
                shifts.append(window["bestShiftPixels"])
            print(f"landmark {label:16s} unshifted {window['unshiftedScore']:+.4f} -> "
                  f"{window['bestScore']:+.4f} at shift {window['bestShiftPixels']} px "
                  f"{'' if latitude >= 75.0 else '(outside the LOLA cap: not used for the fit)'}")
        report["craterOffsets"] = {}
        for name in DIHEDRALS:
            candidate = Geometry(nominal.size, nominal.scale_km, nominal.centre, name)
            window = crater_offsets(red, candidate, lola, lola_centre, lola_scale, *CROPS[0][1:])
            report["craterOffsets"][name] = window
            print(f"crater offsets {name:18s} {window['craters']} rims, median shift "
                  f"{window['medianOffsetPixels']} px, zero shift {window['zeroShiftFraction'] * 100:.1f}%, "
                  f"response {window['meanResponseAtZero']:.3f} -> {window['meanResponseAtBest']:.3f}")
        report["craterOffsets"]["landmarks"] = {}
        fitted = []
        for label, latitude, longitude in CROPS:
            if latitude < 75.0:
                continue
            window = crater_offsets(red, chosen, lola, lola_centre, lola_scale, latitude, longitude)
            report["craterOffsets"]["landmarks"][label] = window
            fitted.append(window["medianOffsetPixels"] + [window["craters"]])
            print(f"crater offsets landmark {label:16s} {window['craters']} rims, median shift "
                  f"{window['medianOffsetPixels']} px, mode {window['modeOffsetPixels']} px, "
                  f"zero shift {window['zeroShiftFraction'] * 100:.1f}%, spread "
                  f"{window['spreadPixels']} px")
        rows = np.array(fitted, dtype=float)
        weights = rows[:, 2] / rows[:, 2].sum()
        median_shift = (rows[:, :2] * weights[:, None]).sum(axis=0)
        report["craterOffsets"]["fittedCentre"] = {
            "col": float(nominal.centre + median_shift[0]), "row": float(nominal.centre + median_shift[1]),
            "weightedMedianShiftPixels": [round(float(value), 2) for value in median_shift],
            "windowSpreadPixels": [round(float(value), 2) for value in rows[:, :2].std(axis=0)],
        }
        print(f"crater-weighted centre col {nominal.centre + median_shift[0]}, "
              f"row {nominal.centre + median_shift[1]} (index rule {nominal.centre}, "
              f"label offset reading {labels[0]['sampleOffset']})")
        # The two axes are fitted separately and reported as measured; they agree inside the spread.
        # A peak at the search boundary is common even for wrong orientations. Keep the
        # label-based transform until independent landmarks support a correction.
        state["centre"] = nominal.centre
        state["centreRow"] = nominal.centre_row
        state["orientation"] = fine_best

        if args.previews:
            write_alignment_previews(red, chosen, lola, lola_centre, lola_scale, args.previews)
            report["previewSites"] = [label for label, _, _ in CROPS]

    if "preview" in stages:
        geometry = Geometry(nominal.size, nominal.scale_km, state.get("centre", nominal.centre),
                            state.get("orientation", "identity"),
                            centre_row=state.get("centreRow", nominal.centre_row))
        lola = np.memmap(args.lola, dtype="<i2", mode="r", shape=(args.lola_size, args.lola_size))
        report["preview"] = {"geometry": geometry.as_dict(), "sites": [label for label, _, _ in CROPS]}
        write_alignment_previews(bands["red"], geometry, lola, args.lola_size / 2.0 - 0.5,
                                 args.lola_scale_m / 1000.0, args.previews)

    if "match" in stages:
        if "orientation" not in state:
            raise SystemExit("run the register stage first")
        photo_width, photo_height = (int(value) for value in args.photo_size.split(","))
        photo = EquirectPhoto(args.photo, photo_width, photo_height,
                              rows_above=int(photo_height * (90 - 55) / 180) + TILE)
        low, high = (float(value) for value in args.overlap.split(","))
        state["overlap"] = [low, high]
        geometry = Geometry(nominal.size, nominal.scale_km, state["centre"], state["orientation"],
                            centre_row=state.get("centreRow", state["centre"]))
        stride = 8
        span = np.arange(0, nominal.size, stride)
        rows, cols = np.meshgrid(span, span, indexing="ij")
        latitude, longitude = geometry.inverse(cols + .5, rows + .5)
        inside = (latitude >= low) & (latitude < high)
        mask = np.ones(rows.shape, dtype=bool)
        for band in bands.values():
            mask &= band.mask()[rows, cols]
        valid = inside & mask
        raw = np.stack([np.asarray(bands[name].samples[rows, cols], dtype=np.float64)
                       for name in ("red", "green", "blue")], axis=-1)
        # Gains are measured in the space the cache stores, so the renderer can apply them directly.
        wac = np.dstack([encode(raw[..., channel], state["whites"][name])
                        for channel, name in enumerate(("red", "green", "blue"))])
        base = photo.sample(latitude, longitude)
        report["match"] = {
            "overlapDegrees": [low, high], "samples": int(valid.sum()),
            "wacMedians": [round(float(np.median(wac[valid, channel])), 5) for channel in range(3)],
            "baseMedians": [round(float(np.median(base[valid, channel])), 2) for channel in range(3)],
            "baseMeans": [round(float(base[valid, channel].mean()), 3) for channel in range(3)],
            "wacMeans": [round(float(wac[valid, channel].mean()), 5) for channel in range(3)],
        }
        gains = [report["match"]["baseMedians"][channel] / report["match"]["wacMedians"][channel]
                 for channel in range(3)]
        report["match"]["medianRatioGains"] = [round(value, 4) for value in gains]
        report["match"]["perDegree"] = {}
        for degree in range(int(low), int(high)):
            band_keep = valid & (latitude >= degree) & (latitude < degree + 1)
            if band_keep.sum() < 100:
                continue
            report["match"]["perDegree"][str(degree)] = {
                "samples": int(band_keep.sum()),
                "wacMedians": [round(float(np.median(wac[band_keep, channel])), 5) for channel in range(3)],
                "baseMedians": [round(float(np.median(base[band_keep, channel])), 2) for channel in range(3)],
            }
        state["gains"] = gains
        print(json.dumps(report["match"], indent=2)[:1500])

    if "convert" in stages:
        if "orientation" not in state or "gains" not in state or "whites" not in state:
            raise SystemExit("run the inspect, register and match stages first")
        if not args.out:
            raise SystemExit("--out is needed to write the cache")
        os.makedirs(args.out, exist_ok=True)
        geometry = Geometry(nominal.size, nominal.scale_km, state["centre"], state["orientation"],
                            centre_row=state.get("centreRow", state["centre"]))
        valid_rgb = bands["red"].mask() & bands["green"].mask() & bands["blue"].mask()
        order = ("red", "green", "blue")
        whites = state["whites"]
        cache = os.path.join(args.out, args.key + ".tiles")
        sidecar = os.path.join(args.out, args.key + ".json")
        part = cache + ".part"
        overview_stride = 8
        overview = np.zeros((nominal.size // overview_stride, nominal.size // overview_stride, 3),
                            dtype=np.uint8)
        overview_valid = np.zeros(overview.shape[:2], dtype=np.uint8)
        tiles = 0
        with zipfile.ZipFile(part, "w", zipfile.ZIP_DEFLATED) as archive:
            for top in range(0, nominal.size, TILE):
                block_valid = valid_rgb[top:top + TILE]
                block = [encode(np.where(block_valid, bands[name].samples[top:top + TILE], 0).astype(np.float64),
                                whites[name]) for name in order]
                for left in range(0, nominal.size, TILE):
                    columns = min(TILE, nominal.size - left)
                    rows = block_valid.shape[0]
                    rgba = np.zeros((rows, columns, 4), dtype=np.uint8)
                    for channel, name in enumerate(order):
                        rgba[..., channel] = np.clip(
                            np.round(block[channel][:, left:left + columns]), 0, 255).astype(np.uint8)
                    rgba[..., 3] = (block_valid[:, left:left + columns] * 255).astype(np.uint8)
                    buffer = io.BytesIO()
                    Image.fromarray(rgba, "RGBA").save(buffer, "PNG", optimize=True)
                    archive.writestr(f"{left // TILE}-{top // TILE}", buffer.getvalue())
                    tiles += 1
                step = slice(top // overview_stride, (top + rows) // overview_stride)
                overview[step, :, :] = np.dstack([np.clip(np.round(block[channel][::overview_stride,
                                                                                 ::overview_stride]),
                                                          0, 255).astype(np.uint8)
                                                  for channel in range(3)])
                overview_valid[step, :] = (block_valid[::overview_stride, ::overview_stride] * 255)
            manifest = {
                "format": "unphased-polar-photo-v1",
                "key": args.key,
                "writtenUtc": datetime.now(timezone.utc).isoformat(timespec="seconds"),
                "width": nominal.size, "height": nominal.size, "tileSize": TILE,
                "geometry": geometry.as_dict(),
                "coverageLatitudeDegrees": labels[0]["minimumLatitude"],
                "blendFromDegrees": 68.0, "blendToDegrees": 72.0,
                "bands": {"red": BAND_FILES["red"], "green": BAND_FILES["green"],
                          "blue": BAND_FILES["blue"]},
                "sampleEncoding": {
                    "storedAs": "8-bit display-encoded samples in the same space as the plugin's "
                                "equirectangular photo caches, so one shared display transform "
                                "(contrast and the base map's tone curve) still applies last",
                    "transfer": "sRGB",
                    "referenceWhite": {name: round(float(whites[name]), 6) for name in order},
                },
                "colourMatch": {
                    "overlapDegrees": state["overlap"], "gains": [round(float(value), 5)
                                                                  for value in state["gains"]],
                    "note": "applied per channel to the stored WAC sample before blending; measured "
                            "over the documented overlap against the installed base cache samples"},
                "alpha": "255 where all three bands carry a sample that is neither a label special "
                         "value nor a non-finite number, 0 elsewhere",
                "sources": report["sources"],
                "coverage": {"validRgbFraction": round(float(valid_rgb.mean()), 6),
                             "validRgbSamples": int(valid_rgb.sum())},
            }
            archive.writestr("manifest.json", json.dumps(manifest, indent=2))
        os.replace(part, cache)
        with open(sidecar, "w", encoding="utf-8") as handle:
            json.dump(manifest, handle, indent=2)
        report["convert"] = {"cache": cache, "sidecar": sidecar, "tiles": tiles,
                            "cacheBytes": os.path.getsize(cache),
                            "validRgbFraction": round(float(valid_rgb.mean()), 6)}
        print(f"wrote {cache} ({os.path.getsize(cache):,} bytes, {tiles} tiles), {sidecar}")

        if args.previews:
            os.makedirs(args.previews, exist_ok=True)
            Image.fromarray(overview, "RGB").save(os.path.join(args.previews, "overview-rgb.png"))
            Image.fromarray(255 - overview_valid).save(os.path.join(args.previews, "overview-holes.png"))
            photo_width, photo_height = (int(value) for value in args.photo_size.split(","))
            photo = EquirectPhoto(args.photo, photo_width, photo_height,
                                  rows_above=int(photo_height * (90 - 55) / 180) + TILE)
            for name, latitude, longitude in CROPS:
                col, row = geometry.forward(latitude, longitude)
                half = 150
                crop = np.zeros((half * 2, half * 2, 3), dtype=np.float64)
                mask = np.ones((half * 2, half * 2), dtype=bool)
                for channel, band in enumerate(order):
                    patch = np.array(bands[band].samples[int(row) - half:int(row) + half,
                                                         int(col) - half:int(col) + half], dtype=np.float64)
                    crop[..., channel] = encode(patch, whites[band])
                    mask &= bands[band].valid[int(row) - half:int(row) + half,
                                              int(col) - half:int(col) + half]
                columns, rows = np.meshgrid(np.arange(int(col) - half, int(col) + half) + .5,
                                           np.arange(int(row) - half, int(row) + half) + .5)
                base = photo.sample(*geometry.inverse(columns, rows))
                pair = np.concatenate([np.where(mask[..., None], crop, 0.0), base], axis=1)
                Image.fromarray(np.clip(pair, 0, 255).astype(np.uint8), "RGB").save(
                    os.path.join(args.previews, f"crop-{name}.png"))
                print(f"preview crop {name}: {latitude} N {longitude} E, "
                      f"{mask.mean() * 100:.1f}% WAC valid")
        print("previews:", "none" if not args.previews else args.previews)

    if args.state:
        with open(args.state, "w", encoding="utf-8") as handle:
            json.dump(state, handle, indent=2)
    if args.report:
        os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
        with open(args.report, "w", encoding="utf-8") as handle:
            json.dump(report, handle, indent=2)
        print(f"wrote {args.report}")


def candidate_grid(geometry, lola_centre, lola_scale, latitude, longitude):
    rho = 2 * RADIUS_KM * np.tan(np.radians(90 - np.abs(latitude)) / 2)
    sign = 1.0 if geometry.north else -1.0
    return (lola_centre + rho * np.sin(np.radians(longitude)) / lola_scale,
            lola_centre + sign * rho * np.cos(np.radians(longitude)) / lola_scale)


def annulus_response(field, radius, widths=(0.16,)):
    """Matched-filter response: a zero-sum ring template at the given radius, by FFT.

    Crater rims are the one feature both a photometrically normalized albedo mosaic and a laser
    altimetry DEM carry, so correlating two ring-filtered copies of the same ground measures
    registration without asking the two products to agree on brightness.
    """
    size = field.shape[0]
    grid = np.arange(-(radius * 4), radius * 4 + 1, dtype=np.float64)
    dy, dx = np.meshgrid(grid, grid)
    distance = np.hypot(dx, dy)
    kernel = np.exp(-((distance - radius) / (radius * widths[0])) ** 2)
    disk = np.exp(-(distance / (radius * 1.6)) ** 2)
    kernel = kernel - disk * (kernel.sum() / disk.sum())
    padded = np.zeros((size, size), dtype=np.float64)
    half = kernel.shape[0] // 2
    padded[:kernel.shape[0], :kernel.shape[0]] = np.roll(np.roll(kernel, half, axis=0), half, axis=1)
    spectrum = np.fft.rfft2(field) * np.fft.rfft2(padded)
    return np.fft.irfft2(spectrum, s=field.shape)


def matched_filter_registration(red, geometry, lola, lola_centre, lola_scale, latitude, longitude,
                                half=1024, radii=(8, 16, 32, 64), scan=6):
    """One landmark window, ring-filtered: best whole-pixel shift and the peak correlation."""
    centre_col, centre_row = geometry.forward(latitude, longitude)
    columns = np.arange(int(centre_col) - half, int(centre_col) + half)
    rows = np.arange(int(centre_row) - half, int(centre_row) + half)
    grid_col, grid_row = np.meshgrid(columns, rows)
    albedo = np.asarray(red.samples[np.ix_(rows, columns)], dtype=np.float64)
    usable = red.valid[np.ix_(rows, columns)]
    albedo = np.where(usable, albedo, float(np.median(albedo[usable])))

    sample_lat, sample_lon = geometry.inverse(grid_col + .5, grid_row + .5)
    lola_col, lola_row = candidate_grid(geometry, lola_centre, lola_scale, sample_lat, sample_lon)
    x0 = np.clip(np.floor(lola_col).astype(np.int64), 0, lola.shape[0] - 1)
    y0 = np.clip(np.floor(lola_row).astype(np.int64), 0, lola.shape[1] - 1)
    inside = ((lola_col >= 1) & (lola_row >= 1) & (lola_col < lola.shape[0] - 2)
              & (lola_row < lola.shape[1] - 2))
    heights = np.asarray(lola[y0, x0], dtype=np.float64)

    keep = inside & usable
    albedo_hp = highpass(albedo, 96)
    heights_hp = highpass(heights, 96)
    pairs = [(annulus_response(albedo_hp, radius), annulus_response(heights_hp, radius))
             for radius in radii]

    def score(shift_row, shift_col):
        total = 0.0
        for wac_ring, lola_ring in pairs:
            moved = np.roll(lola_ring, (shift_row, shift_col))[keep]
            total += ncc(wac_ring[keep], moved)
        return total / len(pairs)

    curve = {shift: round(score(0, shift), 4) for shift in range(-scan, scan + 1)}
    best, best_shift = -9.0, (0, 0)
    for shift_row in range(-scan, scan + 1):
        for shift_col in range(-scan, scan + 1):
            value = score(shift_row, shift_col)
            if value > best:
                best, best_shift = value, (shift_col, shift_row)
    return {"centre": [float(latitude), float(longitude)], "samples": int(keep.sum()),
            "unshiftedScore": round(score(0, 0), 4), "bestShiftPixels": list(best_shift),
            "bestScore": round(best, 4), "xCurveAtRow0": curve,
            "bestShiftKilometres": [round(value * geometry.scale_km, 3) for value in best_shift]}


def hillshade(heights, metres_per_unit=0.5, spacing_metres=120.0, altitude_degrees=2.0,
              azimuth_degrees=180.0):
    """A synthetic low-Sun view of the cap, for eyeballing the same craters in both products.

    LOLA stores half-metres on a 120 m grid, so the gradient has to be taken in matching units:
    half-metres over kilometres makes every slope near vertical and the relief comes out black.
    """
    gy, gx = np.gradient(heights * metres_per_unit, spacing_metres, spacing_metres)
    slope = np.arctan(np.hypot(gx, gy))
    aspect = np.arctan2(gy, -gx)
    sun_altitude = math.radians(altitude_degrees)
    sun_azimuth = math.radians(azimuth_degrees)
    shade = (np.cos(sun_altitude) * np.cos(slope)
             + np.sin(sun_altitude) * np.sin(slope) * np.cos(sun_azimuth - aspect))
    return np.clip(shade, 0, 1)


def alignment_preview(red, geometry, lola, lola_centre, lola_scale, latitude, longitude, half=384):
    """LOLA hillshade and WAC albedo of the same ground, pixel aligned, in the verified convention."""
    lola_col, lola_row = candidate_grid(Geometry(0, 0, 0, north=True), lola_centre, lola_scale,
                                        latitude, longitude)
    columns = np.arange(int(lola_col) - half, int(lola_col) + half)
    rows = np.arange(int(lola_row) - half, int(lola_row) + half)
    heights = np.asarray(lola[np.ix_(rows, columns)], dtype=np.float64)
    shade = hillshade(heights)

    dx = (columns - lola_centre) * lola_scale
    dy = (rows - lola_centre) * lola_scale
    grid_dx, grid_dy = np.meshgrid(dx, dy)
    radius = np.hypot(grid_dx, grid_dy)
    sample_lat = 90.0 - np.degrees(2.0 * np.arctan(radius / (2.0 * RADIUS_KM)))
    sample_lon = np.degrees(np.arctan2(grid_dx, grid_dy)) % 360.0
    wac_col, wac_row = geometry.forward(sample_lat, sample_lon)
    wac_col, wac_row = wac_col - .5, wac_row - .5
    x0 = np.floor(wac_col).astype(np.int64)
    y0 = np.floor(wac_row).astype(np.int64)
    inside = (x0 >= 0) & (y0 >= 0) & (x0 < red.samples.shape[1] - 1) & (y0 < red.samples.shape[0] - 1)
    x0, y0 = np.clip(x0, 0, red.samples.shape[1] - 2), np.clip(y0, 0, red.samples.shape[0] - 2)
    fx, fy = wac_col - x0, wac_row - y0
    albedo = (red.samples[y0, x0] * (1 - fx) * (1 - fy) + red.samples[y0, x0 + 1] * fx * (1 - fy)
              + red.samples[y0 + 1, x0] * (1 - fx) * fy + red.samples[y0 + 1, x0 + 1] * fx * fy)
    valid = (red.valid[y0, x0] & red.valid[y0, x0 + 1]
             & red.valid[y0 + 1, x0] & red.valid[y0 + 1, x0 + 1])
    albedo = np.where(inside & valid, albedo, np.nan)
    finite = albedo[np.isfinite(albedo)]
    low, high = np.percentile(finite, [2, 98])

    def stretch(values):
        return np.clip((values - low) * 255.0 / (high - low), 0, 255).astype(np.uint8)

    left = (shade * 255).astype(np.uint8)
    # Mid-grey for a hole, so the eye does not read missing data as dark ground.
    right = np.where(np.isfinite(albedo), stretch(np.nan_to_num(albedo, nan=low)), 127).astype(np.uint8)
    return np.dstack([np.concatenate([left, right], axis=1)] * 3)


def write_alignment_previews(red, geometry, lola, lola_centre, lola_scale, folder):
    os.makedirs(folder, exist_ok=True)
    for label, latitude, longitude in CROPS:
        pair = alignment_preview(red, geometry, lola, lola_centre, lola_scale, latitude, longitude)
        Image.fromarray(pair, "RGB").save(os.path.join(folder, f"align-{label}.png"))
        print(f"alignment preview {label}: left LOLA hillshade at 2 degrees, right WAC 643 nm albedo "
              f"with holes mid-grey, same ground, same convention")


def crater_offsets(red, geometry, lola, lola_centre, lola_scale, latitude, longitude,
                   half=1024, radius=24, scan=10, threshold_fraction=0.55):
    """Where the mosaic puts the rims that the altimetry says are there.

    Detect rims in the DEM's ring response, then find where each ring lands in the mosaic's ring
    response. A handful of named landmarks cannot settle a pixel origin; a few hundred craters can,
    because their offsets have a median and a spread.
    """
    centre_col, centre_row = geometry.forward(latitude, longitude)
    columns = np.arange(int(centre_col) - half, int(centre_col) + half)
    rows = np.arange(int(centre_row) - half, int(centre_row) + half)
    grid_col, grid_row = np.meshgrid(columns, rows)
    albedo = np.asarray(red.samples[np.ix_(rows, columns)], dtype=np.float64)
    usable = red.valid[np.ix_(rows, columns)]
    albedo = np.where(usable, albedo, float(np.median(albedo[usable])))

    sample_lat, sample_lon = geometry.inverse(grid_col + .5, grid_row + .5)
    lola_col, lola_row = candidate_grid(geometry, lola_centre, lola_scale, sample_lat, sample_lon)
    inside = ((lola_col >= 1) & (lola_row >= 1) & (lola_col < lola.shape[0] - 2)
              & (lola_row < lola.shape[1] - 2))
    x0 = np.clip(np.floor(lola_col).astype(np.int64), 0, lola.shape[0] - 1)
    y0 = np.clip(np.floor(lola_row).astype(np.int64), 0, lola.shape[1] - 1)
    heights = np.asarray(lola[y0, x0], dtype=np.float64)

    lola_ring = annulus_response(highpass(heights, 96), radius)
    wac_ring = annulus_response(highpass(albedo, 96), radius)

    # Local maxima of the DEM ring response, suppressed over one rim diameter.
    field = np.where(inside & usable, lola_ring, -np.inf)
    suppressed = field.copy()
    for step in (4, 8):
        for dy in range(-step, step + 1, step):
            for dx in range(-step, step + 1, step):
                suppressed = np.maximum(suppressed, np.roll(np.roll(field, dy, 0), dx, 1))
    peaks = (field >= suppressed) & np.isfinite(field)
    limit = np.percentile(field[np.isfinite(field)], 100 * threshold_fraction)
    peaks &= field > limit
    peak_row, peak_col = np.nonzero(peaks)
    keep = ((peak_col > scan) & (peak_row > scan) & (peak_col < 2 * half - scan)
            & (peak_row < 2 * half - scan))
    peak_row, peak_col = peak_row[keep], peak_col[keep]

    shifts = [(dx, dy) for dx in range(-scan, scan + 1) for dy in range(-scan, scan + 1)]
    scores = np.stack([wac_ring[peak_row + dy, peak_col + dx] for dx, dy in shifts])
    best = np.argmax(scores, axis=0)
    chosen = np.array([shifts[index] for index in best])
    strength = scores[best, np.arange(best.size)]
    above = strength > 0
    offsets = chosen[above]
    return {"centre": [float(latitude), float(longitude)], "ringRadiusPixels": radius,
            "craters": int(offsets.shape[0]),
            "medianOffsetPixels": [float(value) for value in np.median(offsets, axis=0)],
            "modeOffsetPixels": [int(np.bincount(offsets[:, 0] + scan).argmax()) - scan,
                                 int(np.bincount(offsets[:, 1] + scan).argmax()) - scan],
            "spreadPixels": [round(float(value), 2) for value in offsets.std(axis=0)],
            "zeroShiftFraction": round(float(np.mean(np.all(offsets == 0, axis=1))), 4),
            "meanResponseAtZero": round(float(np.mean(wac_ring[peak_row, peak_col][above])), 4),
            "meanResponseAtBest": round(float(np.mean(strength[above])), 4)}


if __name__ == "__main__":
    main()
