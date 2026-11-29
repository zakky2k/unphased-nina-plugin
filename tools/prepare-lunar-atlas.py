# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build lunar-map.tsv.gz from the USGS Moon KMZ and LROC mare 180 shapefile ZIP."""

import argparse
import gzip
import math
import struct
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

KINDS = {
    "AA": "Crater", "SF": "Crater", "ME": "Mare", "OC": "Oceanus", "MO": "Mountain",
    "VA": "Valley", "RI": "Rille", "RU": "Scarp", "ST": "Landing site", "SI": "Bay",
    "LA": "Lake", "DO": "Ridge", "CA": "Crater chain", "TA": "Landing site",
}
LANDMARKS = {
    "Aristarchus", "Aristoteles", "Clavius", "Copernicus", "Gassendi", "Grimaldi",
    "Kepler", "Langrenus", "Petavius", "Plato", "Ptolemaeus", "Theophilus", "Tycho",
    "Montes Apenninus", "Vallis Alpes", "Rupes Recta",
}
NS = "{http://www.opengis.net/kml/2.2}"


def features(source):
    with zipfile.ZipFile(source) as archive:
        with archive.open(next(name for name in archive.namelist() if name.endswith(".kml"))) as xml:
            for _, point in ET.iterparse(xml, events=("end",)):
                if point.tag != NS + "Placemark":
                    continue
                fields = {entry.attrib["name"]: entry.text for entry in point.iter(NS + "SimpleData")}
                name = point.findtext(NS + "name")
                coordinates = point.findtext(f"{NS}Point/{NS}coordinates")
                kind = KINDS.get(fields.get("code"))
                if not (name and kind and coordinates and fields.get("approval") == "Adopted by IAU"):
                    point.clear()
                    continue
                longitude, latitude = map(float, coordinates.split(",")[:2])
                diameter = float(fields.get("diameter") or 0)
                satellite = fields.get("code") == "SF"
                major = name in LANDMARKS or (kind in {"Mare", "Oceanus"} and diameter >= 150)
                if (not satellite or diameter >= 16) and (kind != "Crater" or diameter >= 12):
                    yield (name, kind, latitude, longitude, diameter, major)
                point.clear()


def area(ring):
    return sum(x * next_y - next_x * y for (x, y), (next_x, next_y) in zip(ring, ring[1:])) / 2


def simplify(line, tolerance=0.16):
    if len(line) <= 2:
        return line
    x, y = line[0]
    dx, dy = line[-1][0] - x, line[-1][1] - y
    length2 = dx * dx + dy * dy
    distances = []
    for px, py in line[1:-1]:
        t = min(1, max(0, ((px - x) * dx + (py - y) * dy) / length2)) if length2 else 0
        distances.append(math.hypot(px - x - t * dx, py - y - t * dy))
    maximum = max(distances)
    if maximum <= tolerance:
        return [line[0], line[-1]]
    split = distances.index(maximum) + 1
    return simplify(line[:split + 1], tolerance)[:-1] + simplify(line[split:], tolerance)


def maria(source):
    with zipfile.ZipFile(source) as archive:
        data = archive.read(next(name for name in archive.namelist() if name.lower().endswith(".shp")))
    offset = 100
    while offset < len(data):
        _, words = struct.unpack_from(">ii", data, offset)
        record = offset + 8
        offset = record + 2 * words
        shape, = struct.unpack_from("<i", data, record)
        if shape != 5:
            continue
        parts, points = struct.unpack_from("<ii", data, record + 36)
        start = record + 44
        indices = (*struct.unpack_from(f"<{parts}i", data, start), points)
        start += parts * 4
        for left, right in zip(indices, indices[1:]):
            ring = list(struct.iter_unpack("<dd", data[start + 16 * left:start + 16 * right]))
            # Keep clockwise exterior rings for the overview. Drop small patches and holes.
            if len(ring) < 4 or area(ring) >= -0.15:
                continue
            pivot = len(ring) // 2
            reduced = simplify(ring[:pivot + 1])[:-1] + simplify(ring[pivot:])[:-1]
            if len(reduced) >= 3:
                yield reduced


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog")
    parser.add_argument("mare_shapes")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    named = sorted(features(args.catalog), key=lambda row: (not row[5], -row[4], row[0]))
    outlines = list(maria(args.mare_shapes))
    lines = [f"{name}\t{kind}\t{lat:.4f}\t{lon:.4f}\t{diam:.2f}\t{int(major)}\n"
             for name, kind, lat, lon, diam, major in named]
    lines.extend("M\t" + "\t".join(f"{lat:.2f}\t{lon:.2f}" for lon, lat in ring) + "\n" for ring in outlines)
    args.output.write_bytes(gzip.compress("".join(lines).encode("utf-8"), mtime=0))
    print(f"{len(named)} named features, {len(outlines)} mare polygons, {args.output.stat().st_size} bytes")


if __name__ == "__main__":
    main()
