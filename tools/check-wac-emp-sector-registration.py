#!/usr/bin/env python3
"""Measure local 304-to-152 ppd red registration in a downloaded WAC_EMP sector."""

import argparse
import json
from pathlib import Path
import runpy

import numpy as np


ORIGINS = ("pds-label", "stated-bounds")
WINDOW_SIZE = 112


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", required=True, type=Path, help="Local LROC/WAC_EMP archive directory")
    parser.add_argument("--sector", required=True, choices=[
        f"E300{hemisphere}{longitude:04}" for hemisphere in "NS" for longitude in (450, 1350, 2250, 3150)
    ])
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    tools = Path(__file__).parent
    prep = runpy.run_path(str(tools / "prepare-wac-emp-polar.py"))
    register = runpy.run_path(str(tools / "prepare-copernicus-photo-pilot.py"))["registration"]
    variants = ((643, 152), (566, 152), (415, 152), (643, 304))
    bands = []
    for wavelength, ppd in variants:
        product = f"WAC_EMP_{wavelength}NM_{args.sector}_{ppd}P"
        path = args.archive / "equatorial" / args.sector / (product + ".IMG")
        band = prep["Band"](path)
        pairs = band.meta["pairs"]
        projection = "image_map_projection."

        def value(key):
            return prep["number"](pairs, projection + key)

        if (band.meta["productId"].strip('"') != product or path.stat().st_size !=
                band.meta["dataOffset"] + band.meta["lines"] * band.meta["samples"] * 4
                or pairs[projection + "map_projection_type"].strip('"') != "EQUIRECTANGULAR"
                or value("center_latitude") != 0 or value("center_longitude") != 0
                or value("map_resolution") != ppd or band.meta["rotation"] != 0):
            raise ValueError(f"{path}: unexpected geographic layout or byte count")
        west, north = value("westernmost_longitude"), value("maximum_latitude")
        bands.append((band, {
            "product": product, "ppd": ppd, "westEdge": west, "northEdge": north,
            "pds-label": [band.meta["sampleOffset"], band.meta["lineOffset"]],
            "stated-bounds": [-west * ppd - .5, north * ppd - .5],
        }))

    coarse, coarse_grid = bands[0]
    fine, fine_grid = bands[-1]
    geometry_keys = ("westEdge", "northEdge", "pds-label", "stated-bounds")
    if any(grid[key] != coarse_grid[key] for _, grid in bands[:3] for key in geometry_keys):
        raise ValueError("The three 152 ppd products disagree on their grid.")
    if any(fine_grid[key] != coarse_grid[key] for key in ("westEdge", "northEdge")):
        raise ValueError("The 152 and 304 ppd tiles disagree on their stated bounds.")

    def samples(band, rows, columns):
        raw = band.samples[rows, columns]
        valid = np.isfinite(raw) & (raw.view("<u4") < 0xff7ffffb)
        return np.where(valid, raw, np.nan)

    windows = []
    for south in (8, 30, 52):
        for east in (12, 45, 78):
            latitude, longitude = coarse_grid["northEdge"] - south, coarse_grid["westEdge"] + east
            x, y = coarse_grid["pds-label"]
            left = round(longitude * 152 + x) - WINDOW_SIZE // 2
            top = round(-latitude * 152 + y) - WINDOW_SIZE // 2
            rows, columns = np.mgrid[top:top + WINDOW_SIZE, left:left + WINDOW_SIZE]
            red = samples(coarse, rows, columns)
            matches = {}
            for mode in ORIGINS:
                cx, cy = coarse_grid[mode]
                fx, fy = fine_grid["pds-label"]
                px = (columns - cx) * 2 + fx
                py = (rows - cy) * 2 + fy
                ix, iy = np.floor(px).astype(int), np.floor(py).astype(int)
                wx, wy = px - ix, py - iy
                resampled = ((1 - wy) * ((1 - wx) * samples(fine, iy, ix) + wx * samples(fine, iy, ix + 1))
                             + wy * ((1 - wx) * samples(fine, iy + 1, ix) + wx * samples(fine, iy + 1, ix + 1)))
                matches[mode] = register(red, resampled)
            windows.append({"latitude": latitude, "longitudeEast": longitude, "matches": matches})
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps({"sector": args.sector, "grids": [grid for _, grid in bands],
                                   "windows": windows}, indent=2) + "\n", encoding="utf-8")
    for mode in ORIGINS:
        parts = [part for window in windows for part in window["matches"][mode]]
        strong = [part for part in parts if part.get("peak", 0) >= .6 and "fractionalShiftOn152Grid" in part]
        if not strong:
            print(f"{mode}: no strong interior peaks")
            continue
        offsets = np.asarray([part["fractionalShiftOn152Grid"] for part in strong])
        print(f"{mode}: {len(strong)}/{len(parts)} strong matches, nominal median "
              f"{np.median([part['nominal'] for part in strong]):.3f}, median shift "
              f"{np.median(offsets, axis=0).round(2).tolist()}, range "
              f"{offsets.min(axis=0).round(2).tolist()} to {offsets.max(axis=0).round(2).tolist()}")


if __name__ == "__main__":
    main()
