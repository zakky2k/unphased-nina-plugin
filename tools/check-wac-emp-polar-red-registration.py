#!/usr/bin/env python3
"""Compare polar 304 ppd WAC red with 152 ppd red in geographic windows."""

import argparse
import json
from pathlib import Path
import runpy

import numpy as np


WINDOWS = ((72, 0), (75, 90), (78, 270), (81, 45), (86.5, 288), (87.94, 308.98))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", required=True, type=Path, help="Local LROC/WAC_EMP archive directory")
    parser.add_argument("--hemisphere", choices=("north", "south"), default="north")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    tools = Path(__file__).parent
    prep = runpy.run_path(str(tools / "prepare-wac-emp-polar.py"))
    register = runpy.run_path(str(tools / "prepare-copernicus-photo-pilot.py"))["registration"]
    north = args.hemisphere == "north"
    cap = "N" if north else "S"
    bands = []
    for ppd in (152, 304):
        path = args.archive / f"{args.hemisphere}-{ppd}" / f"WAC_EMP_643NM_P900{cap}0000_{ppd}P.IMG"
        band = prep["Band"](path)
        geometry = prep["Geometry"](band.meta["samples"], band.meta["mapScaleKm"],
                                    band.meta["sampleOffset"] + .5, north=north,
                                    centre_row=band.meta["lineOffset"] + .5)
        bands.append((band, geometry))
    (coarse, coarse_geometry), (fine, fine_geometry) = bands

    def read(band, rows, columns):
        values = band.samples[rows, columns]
        valid = np.isfinite(values) & (values.view("<u4") < 0xff7ffffb)
        return np.where(valid, values, np.nan)

    reports = []
    for latitude, longitude in WINDOWS:
        latitude = latitude if north else -latitude
        x, y = coarse_geometry.forward(latitude, longitude)
        left, top = int(x) - 80, int(y) - 80
        rows, columns = np.mgrid[top:top + 160, left:left + 160]
        reference = read(coarse, rows, columns)
        ratio = coarse_geometry.scale_km / fine_geometry.scale_km
        fine_x = (columns + .5 - coarse_geometry.centre) * ratio + fine_geometry.centre - .5
        fine_y = (rows + .5 - coarse_geometry.centre_row) * ratio + fine_geometry.centre_row - .5
        ix, iy = np.floor(fine_x).astype(int), np.floor(fine_y).astype(int)
        wx, wy = fine_x - ix, fine_y - iy
        projected = ((1 - wx) * (1 - wy) * read(fine, iy, ix) + wx * (1 - wy) * read(fine, iy, ix + 1)
                     + (1 - wx) * wy * read(fine, iy + 1, ix) + wx * wy * read(fine, iy + 1, ix + 1))
        reports.append({"latitude": latitude, "longitudeEast": longitude,
                        "redValidFraction": float(np.isfinite(reference).mean()),
                        "windows": register(reference, projected)})

    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps({"hemisphere": args.hemisphere,
                                   "products": [band.meta["productId"] for band, _ in bands],
                                   "windows": reports}, indent=2) + "\n", encoding="utf-8")
    for report in reports:
        print(json.dumps(report))


if __name__ == "__main__":
    main()
