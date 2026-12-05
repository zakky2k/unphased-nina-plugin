# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build an offline blending comparison from existing Atlas packages (NumPy and Pillow)."""

import argparse
import base64
from contextlib import ExitStack
from dataclasses import dataclass
from functools import lru_cache
from io import BytesIO
import json
import os
from pathlib import Path
from zipfile import ZipFile
import zlib

import numpy as np
from PIL import Image

SIZE = 384
RADIUS = 1737.4
KM_PER_DEGREE = np.pi * RADIUS / 180
LUMA = np.array([.2126, .7152, .0722], dtype=np.float32)
FOOTPRINTS = {"Wide": 6, "Regional": 2, "Close": .35}
AXIS = (np.arange(SIZE, dtype=np.float32) + .5) / SIZE - .5
X, Y = np.meshgrid(AXIS, AXIS)


@dataclass(frozen=True)
class Scene:
    name: str
    latitude: float
    longitude: float
    wac: str
    polar: bool = False

    def coordinates(self, span, x=X, y=Y):
        if self.polar:
            return polar_coordinates(x * span * KM_PER_DEGREE, y * span * KM_PER_DEGREE)
        return self.latitude - y * span, self.longitude + x * span / np.cos(np.radians(self.latitude))


SCENES = [
    Scene("Copernicus", 9.65, -20.08, "e300n3150"),
    Scene("Lunar north pole", 90, 0, "p900n0000", polar=True),
    Scene("Mare Tranquillitatis", 8.45, 28.45, "e300n0450"),
]


def polar_coordinates(east, down):
    latitude = 90 - np.degrees(2 * np.arctan(np.hypot(east, down) / (2 * RADIUS)))
    return latitude, np.degrees(np.arctan2(east, down))


def polar_offsets(latitude, longitude):
    radius = 2 * RADIUS * np.tan(np.radians(90 - latitude) / 2)
    angle = np.radians(longitude)
    return radius * np.sin(angle), radius * np.cos(angle)


class Raster:
    def __init__(self, path, stack, nasa=False):
        self.archive = stack.enter_context(ZipFile(path))
        self.meta = (dict(width=27360, height=13680, tileSize=512) if nasa
                     else json.loads(self.archive.read("manifest.json")))
        self.width, self.height = self.meta["width"], self.meta["height"]
        self.tile = self.meta["tileSize"]
        self.read = lru_cache(maxsize=24)(self.read)
        stack.callback(self.read.cache_clear)

    def read(self, tile_x, tile_y, reduction):
        prefix = "m-" if reduction == 8 else ""
        entry = "overview.png" if reduction == 32 else f"{prefix}{tile_x}-{tile_y}"
        with Image.open(BytesIO(self.archive.read(entry))) as image:
            kaguya = self.meta.get("geometry", {}).get("pixelsPerDegree") == 4096
            return np.asarray(image.convert("LA" if kaguya else "RGBA"))

    def sample(self, x, y, reduction=1, wrap=False):
        width, height = self.width // reduction, self.height // reduction
        x = x % width if wrap else np.clip(x, 0, width - 1)
        y = np.clip(y, 0, height - 1)
        left, top = x.astype(np.int32), y.astype(np.int32)
        channels = 1 if self.meta.get("geometry", {}).get("pixelsPerDegree") == 4096 else 3
        total = np.zeros(x.shape + (channels,), dtype=np.float32)
        weight = np.zeros(x.shape, dtype=np.float32)
        for dx, wx in ((0, 1 - (x - left)), (1, x - left)):
            for dy, wy in ((0, 1 - (y - top)), (1, y - top)):
                col = (left + dx) % width if wrap else np.minimum(left + dx, width - 1)
                row = np.minimum(top + dy, height - 1)
                col_tile, row_tile = col // self.tile, row // self.tile
                stride = (width + self.tile - 1) // self.tile
                tile_ids = row_tile * stride + col_tile
                for tile_id in np.unique(tile_ids):
                    mask = tile_ids == tile_id
                    tile_x, tile_y = int(tile_id % stride), int(tile_id // stride)
                    pixels = self.read(tile_x, tile_y, reduction)[row[mask] % self.tile, col[mask] % self.tile]
                    opacity = (pixels[:, -1] / 255) * wx[mask] * wy[mask]
                    total[mask] += pixels[:, :-1] * (opacity[:, None] / 255)
                    weight[mask] += opacity
        return total / np.maximum(weight[:, :, None], 1e-6), weight


def kaguya_key(west, north):
    def latitude(value):
        return f"{'N' if value >= 0 else 'S'}{abs(value):02d}"

    lon = west % 360
    return f"TCO_MAP_02_{latitude(north)}E{lon:03d}{latitude(north - 3)}E{lon + 3:03d}SC.tiles"


class Sources:
    def __init__(self, cache, archives, scene, stack):
        self.nasa = Raster(cache / "color-2025-full.tiles", stack, nasa=True)
        self.wac = Raster(cache / f"wac-emp-{scene.wac}-304-installed.tiles", stack)
        pilot = cache / "copernicus-kaguya-native-installed.tiles"
        self.pilot = Raster(pilot, stack) if pilot.is_file() else None
        self.scene, self.stack, self.cache = scene, stack, cache
        self.products = {}
        self.archives = archives
        self.raw_level = lru_cache(maxsize=24)(self.raw_level)
        stack.callback(self.raw_level.cache_clear)

    def raw_level(self, west, north, reduction):
        relative = Path(f"lon{west % 360:03d}/data") / Path(kaguya_key(west, north)).with_suffix(".img")
        for archive in self.archives:
            path = archive / relative
            if not path.is_file() or not path.with_suffix(".lbl").is_file() or path.stat().st_size != 2 * 12288**2:
                continue
            dn = np.memmap(path, dtype=">u2", mode="r", shape=(12288, 12288))
            if reduction == 1:
                return dn, None
            size = 12288 // reduction
            mean = np.empty((size, size), dtype=np.float32)
            mask = np.empty_like(mean)
            # Work a strip at a time so the instrument data never needs a full float copy.
            for top in range(0, size, 16):
                length = min(16, size - top)
                block = dn[top * reduction:(top + length) * reduction].reshape(length, reduction, size, reduction)
                valid = (block > 0) & (block <= 32767)
                count = valid.sum(axis=(1, 3))
                total = np.sum(block, axis=(1, 3), where=valid & (block != 32767))
                total = total + 1500 * (block == 32767).sum(axis=(1, 3))
                mean[top:top + length] = total / np.maximum(count, 1)
                mask[top:top + length] = count / reduction**2
            return mean, mask
        return None

    @staticmethod
    def sample_dn(level, col, row):
        dn, mask = level
        x = np.clip(col, 0, dn.shape[1] - 1)
        y = np.clip(row, 0, dn.shape[0] - 1)
        left, top = x.astype(int), y.astype(int)
        right, bottom = np.minimum(left + 1, dn.shape[1] - 1), np.minimum(top + 1, dn.shape[0] - 1)
        fx, fy = x - left, y - top
        total, coverage = np.zeros_like(x), np.zeros_like(x)
        for xx, yy, weight in ((left, top, (1 - fx) * (1 - fy)), (right, top, fx * (1 - fy)),
                               (left, bottom, (1 - fx) * fy), (right, bottom, fx * fy)):
            values = dn[yy, xx]
            weight *= ((values > 0) & (values <= 32767)) if mask is None else mask[yy, xx]
            total += weight * np.where(values == 32767, 1500, values)
            coverage += weight
        tone = np.log1p(total / np.maximum(coverage, 1e-6) / 170) / np.log1p(1500 / 170)
        return np.clip(tone, 0, 1), coverage

    def product(self, west, north):
        if (west, north) not in self.products:
            path = self.cache / "kaguya-native" / kaguya_key(west, north)
            self.products[west, north] = Raster(path, self.stack) if path.is_file() else None
        return self.products[west, north]

    def sample_kaguya(self, lat, lon, reduction):
        value, weight = np.zeros(lat.shape, np.float32), np.zeros(lat.shape, np.float32)
        raw, raw_weight = np.zeros_like(value), np.zeros_like(weight)
        west = (np.floor((lon + 180) / 3).astype(int) * 3 - 180)
        north = np.ceil(lat / 3).astype(int) * 3
        ids = np.stack((west.ravel(), north.ravel()), axis=1)
        for west_edge, north_edge in np.unique(ids, axis=0):
            mask = (west == west_edge) & (north == north_edge)
            if self.pilot and -27 <= west_edge < -15 and 3 < north_edge <= 15:
                raster = self.pilot
            else:
                raster = self.product(west_edge, north_edge)
            if raster is None:
                continue
            geometry = raster.meta["geometry"]
            col = ((lon[mask] - geometry["westSampleCentre"] + 180) % 360 - 180) * 4096
            row = (geometry["northSampleCentre"] - lat[mask]) * 4096
            data, alpha = raster.sample((col[None, :] + .5) / reduction - .5,
                                        (row[None, :] + .5) / reduction - .5, reduction)
            value[mask], weight[mask] = data[0, :, 0], alpha[0]
            raw_level = self.raw_level(west_edge, north_edge, reduction)
            if raw_level is not None:
                col = ((lon[mask] - west_edge + 180) % 360 - 180) * 4096
                row = (north_edge - lat[mask]) * 4096
                raw[mask], raw_weight[mask] = self.sample_dn(
                    raw_level, (col + .5) / reduction - .5, (row + .5) / reduction - .5)
                raw_weight[mask] *= alpha[0]
        return value, weight, raw, raw_weight

    def sample(self, span):
        # Integrate several subpixel taps over each output footprint. Kaguya also
        # uses its prefiltered 128/512 ppd or native level where appropriate.
        spacing = span / SIZE
        taps = min(3, max(1, int(np.ceil(spacing * 304))))
        count = taps ** 2
        native_per_pixel = spacing * 4096
        reduction = 32 if native_per_pixel >= 32 else 8 if native_per_pixel >= 8 else 1
        nasa, wac, kaguya = np.zeros((3, SIZE, SIZE, 3), dtype=np.float32)
        wac_alpha, kaguya_alpha, raw, raw_alpha = np.zeros((4, SIZE, SIZE), dtype=np.float32)
        wac_geometry = self.wac.meta["geometry"]
        for dy in (np.arange(taps) + .5) / taps - .5:
            for dx in (np.arange(taps) + .5) / taps - .5:
                lat, lon = self.scene.coordinates(span, X + dx / SIZE, Y + dy / SIZE)
                rgb, _ = self.nasa.sample((lon / 360 + .5) * self.nasa.width - .5,
                                          (.5 - lat / 180) * self.nasa.height - .5, wrap=True)
                nasa += rgb / count
                if self.scene.polar:
                    east, down = polar_offsets(lat, lon)
                    col = wac_geometry["centreColumn"] + east / wac_geometry["mapScaleKm"] - .5
                    row = wac_geometry["centreRow"] + down / wac_geometry["mapScaleKm"] - .5
                else:
                    ppd = wac_geometry["pixelsPerDegree"]
                    col = ((lon - wac_geometry["westSampleCentre"] + 180) % 360 - 180) * ppd
                    row = (wac_geometry["northSampleCentre"] - lat) * ppd
                rgb, alpha = self.wac.sample(col, row)
                wac += rgb * alpha[:, :, None]
                wac_alpha += alpha
                gray, alpha, raw_gray, raw_weight = self.sample_kaguya(lat, lon, reduction)
                kaguya[:, :, 0] += gray * alpha
                kaguya_alpha += alpha
                raw += raw_gray * raw_weight
                raw_alpha += raw_weight
        return (nasa, wac / np.maximum(wac_alpha[:, :, None], 1e-6),
                kaguya[:, :, 0] / np.maximum(kaguya_alpha, 1e-6), wac_alpha / count, kaguya_alpha / count,
                raw / np.maximum(raw_alpha, 1e-6), raw_alpha / count)


def blur(values, radius=2):
    # Three box passes approximate a Gaussian without quantizing the samples.
    result = values.astype(np.float32)
    for _ in range(3):
        for axis in (0, 1):
            array = np.moveaxis(result, axis, 0)
            padded = np.pad(array, ((radius + 1, radius), (0, 0)), mode="edge")
            prefix = np.cumsum(padded, axis=0, dtype=np.float64)
            width = 2 * radius + 1
            result = np.moveaxis(((prefix[width:] - prefix[:-width]) / width).astype(np.float32), 0, axis)
    return result


def lowpass(value, mask):
    return blur(value * mask) / np.maximum(blur(mask), 1e-6)


def tone_fit(source, target, valid):
    if np.count_nonzero(valid) < 120:
        return None
    s15, s50, s85 = np.percentile(source[valid], (15, 50, 85))
    t15, t50, t85 = np.percentile(target[valid], (15, 50, 85))
    gain = np.clip((t85 - t15) / (s85 - s15), .65, 1.55) if s85 - s15 > .025 else 1.
    return np.array([gain, np.clip(t50 - gain * s50, -.36, .36)])


class Calibration:
    """One overlapping geographic control grid per scene, reused at every footprint."""
    def __init__(self, source, target, valid):
        source, target = lowpass(source, valid), lowpass(target, valid)
        valid = (blur(valid) > .95) & (source > .02) & (source < .97) & (target > .02) & (target < .97)
        self.global_fit = tone_fit(source, target, valid)
        if self.global_fit is None:
            self.global_fit = np.array([1., 0.])
        self.centres = np.linspace(-.4, .4, 5)
        self.grid = np.empty((5, 5, 2))
        for row, y in enumerate(self.centres):
            for col, x in enumerate(self.centres):
                neighborhood = (abs(X - x) <= .15) & (abs(Y - y) <= .15)
                fit = tone_fit(source, target, valid & neighborhood)
                self.grid[row, col] = self.global_fit if fit is None else .25 * self.global_fit + .75 * fit

    def correct(self, source, span, routine):
        if routine == "raw":
            return source
        if routine == "global":
            gain, offset = self.global_fit
        else:
            x = np.clip((X * span / FOOTPRINTS["Wide"] + .4) / .2, 0, 4)
            y = np.clip((Y * span / FOOTPRINTS["Wide"] + .4) / .2, 0, 4)
            left, top = x.astype(int), y.astype(int)
            right, bottom = np.minimum(left + 1, 4), np.minimum(top + 1, 4)
            fx, fy = (x - left)[:, :, None], (y - top)[:, :, None]
            top_fit = self.grid[top, left] * (1 - fx) + self.grid[top, right] * fx
            bottom_fit = self.grid[bottom, left] * (1 - fx) + self.grid[bottom, right] * fx
            gain, offset = np.moveaxis(top_fit * (1 - fy) + bottom_fit * fy, -1, 0)
        return np.clip(gain * source + offset, 0, 1)


def polar_lighting(path, span):
    """Fixed grazing sun near the 90°E horizon. Ray samples use the existing LOLA relief."""
    dem = np.memmap(path, dtype="<i2", mode="r", shape=(7624, 7624))

    def height(normal):
        x, y, z = np.moveaxis(normal, -1, 0)
        factor = 2 * RADIUS / (1 + z) / .12
        col, row = 3811.5 + y * factor, 3811.5 + x * factor
        left, top = col.astype(int), row.astype(int)
        fx, fy = col - left, row - top
        return .0005 * ((1 - fy) * ((1 - fx) * dem[top, left] + fx * dem[top, left + 1])
                        + fy * ((1 - fx) * dem[top + 1, left] + fx * dem[top + 1, left + 1]))

    lat, lon = np.radians(polar_coordinates(X * span * KM_PER_DEGREE, Y * span * KM_PER_DEGREE))
    normal = np.stack((np.cos(lat) * np.cos(lon), np.cos(lat) * np.sin(lon), np.sin(lat)), axis=-1)
    sun = np.array([0, np.cos(np.radians(.25)), np.sin(np.radians(.25))])
    ground = normal * (RADIUS + height(normal))[:, :, None]
    margin = np.full(X.shape, np.inf)
    for distance in np.geomspace(.18, 110, 40):
        ray = ground + sun * distance
        radius = np.linalg.norm(ray, axis=-1)
        margin = np.minimum(margin, radius - RADIUS - height(ray / radius[:, :, None]))
    return .055 + .945 * np.clip((margin + .012) / .035, 0, 1)


def encode(planes):
    pixels = np.concatenate([p.reshape(SIZE, SIZE, -1) for p in planes], axis=2)
    byte_data = np.rint(255 * np.clip(pixels, 0, 1)).astype(np.uint8)
    return base64.b64encode(zlib.compress(byte_data.tobytes(), level=6)).decode("ascii")


def median(values, mask):
    return round(float(np.median(values[mask])) * 255, 1) if np.any(mask) else None


def build_scene(cache, archives, scene, dem):
    with ExitStack() as stack:
        sources = Sources(cache, archives, scene, stack)
        wide = sources.sample(FOOTPRINTS["Wide"])
        nasa, wac, kaguya, wac_mask, kaguya_mask, raw, raw_mask = wide
        nasa_y, wac_y = nasa @ LUMA, wac @ LUMA
        wac_fit = Calibration(wac_y, nasa_y, wac_mask)
        kaguya_fit = Calibration(kaguya, wac_y * wac_mask + nasa_y * (1 - wac_mask), kaguya_mask)
        raw_fit = Calibration(raw, wac_y * wac_mask + nasa_y * (1 - wac_mask), raw_mask)
        tiles = {}
        for footprint, span in FOOTPRINTS.items():
            nasa, wac, kaguya, wac_mask, kaguya_mask, raw, raw_mask = (
                wide if footprint == "Wide" else sources.sample(span))
            nasa_y, wac_y = nasa @ LUMA, wac @ LUMA
            lighting = polar_lighting(dem, span) if scene.polar and dem.is_file() else np.ones_like(nasa_y)
            region_target = wac_y * wac_mask + nasa_y * (1 - wac_mask)
            kr = kaguya - lowpass(kaguya, kaguya_mask)
            # Ignore tiny differences and limit the finest signal at coverage edges.
            residual = np.sign(kr) * np.minimum(np.maximum(abs(kr) - .008, 0), .075) * blur(kaguya_mask)
            planes = [nasa, wac, kaguya, wac_mask, kaguya_mask, lighting, lowpass(nasa_y, np.ones_like(nasa_y)),
                      residual + 128 / 255]
            stats = {}
            for routine in ("raw", "global", "local", "original"):
                method = "local" if routine == "original" else routine
                wac_y_adjusted = wac_fit.correct(wac_y, span, method)
                # Fit Kaguya to WAC's original scale, then apply WAC's output curve
                # where WAC exists. This keeps both transitions on the same basis.
                kaguya_y_adjusted = kaguya_fit.correct(kaguya, span, method)
                if routine == "original":
                    corrected_raw = raw_fit.correct(raw, span, method)
                    kaguya_y_adjusted += (corrected_raw - kaguya_y_adjusted) * raw_mask
                kaguya_y_adjusted += (wac_fit.correct(kaguya_y_adjusted, span, method) - kaguya_y_adjusted) * wac_mask
                planes += [wac_y_adjusted, lowpass(wac_y_adjusted, wac_mask),
                           kaguya_y_adjusted, lowpass(kaguya_y_adjusted, kaguya_mask)]
                stats[routine] = {
                    "nasa": median(nasa_y, wac_mask > .95),
                    "wac": median(wac_y_adjusted, wac_mask > .95),
                    "kaguya": median(kaguya_y_adjusted, kaguya_mask > .95),
                    "kaguyaTarget": median(region_target + (wac_y_adjusted - wac_y) * wac_mask, kaguya_mask > .95),
                }
            raw_delta = raw - lowpass(raw, raw_mask)
            raw_detail = np.sign(raw_delta) * np.minimum(np.maximum(abs(raw_delta) - .008, 0), .075) * blur(raw_mask)
            planes.append(residual + (raw_detail - residual) * raw_mask + 128 / 255)
            tiles[footprint] = {
                "data": encode(planes), "stats": stats, "widthKm": round(span * KM_PER_DEGREE, 1),
                "coverage": round(100 * float(np.mean(kaguya_mask)), 1),
                "originalCoverage": round(100 * float(np.mean(raw_mask)), 1),
            }
            print(f"{scene.name} / {footprint}: {tiles[footprint]['coverage']}% Kaguya coverage", flush=True)
        return {"name": scene.name, "polar": scene.polar, "shadows": scene.polar and dem.is_file(), "tiles": tiles}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    local_data = Path(os.environ.get("LOCALAPPDATA", Path.home() / "AppData/Local"))
    parser.add_argument("--cache", type=Path, default=local_data / "Unphased/lunar-atlas")
    parser.add_argument("--kaguya-archive", type=Path, action="append",
                        help="Folder containing JAXA lonNNN directories. Repeat for additional drives.")
    parser.add_argument("--polar-dem", type=Path, default=Path.home() / "Documents/Lunar Atlas Source Archive"
                        / "LOLA/PDS/polar/120m/ldem_75n_120m.img")
    parser.add_argument("--out", type=Path, default=Path("artifacts/lunar-layer-blend/index.html"))
    args = parser.parse_args()
    archives = args.kaguya_archive or [Path.home() / "Documents/Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0"]
    scenes = [build_scene(args.cache, archives, scene, args.polar_dem) for scene in SCENES]
    template = Path(__file__).with_name("lunar-layer-blend.html").read_text(encoding="utf-8")
    payload = json.dumps({"size": SIZE, "scenes": scenes}, separators=(",", ":"))
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(template.replace("/* SAMPLE_DATA */", payload), encoding="utf-8")
    print(args.out.resolve())


if __name__ == "__main__":
    main()
