# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build lunar-map.tsv.gz from the pinned USGS/LROC sources and curated human sites."""

import argparse
import gzip
import hashlib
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
                major = name in LANDMARKS or (kind in {"Mare", "Oceanus"} and diameter >= 150)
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


HUMAN_KINDS = {"Landing site", "Crash site", "Impact site"}
SOURCES = {
    "Moon Gazetteer": "1e94aaa2aa7feeece73708609ced2460208eb58f051eecd52f359cdb75285ae5",
    "LROC mare boundaries": "a85073f6fe05a0b9b38db6cb1d2f667e51c134517debcd1f3b40fda9a58cde88",
}


def verify_source(path, key):
    with path.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != SOURCES[key]:
            raise SystemExit(f"SHA-256 mismatch for {key}: {path}")


def validate(lines):
    names = set()
    sites = []
    named = polygons = 0
    for line in lines:
        fields = line.split("\t")
        if fields[0] == "M":
            values = list(map(float, fields[1:]))
            if len(values) < 6 or len(values) % 2 or any(
                    not (-90 <= lat <= 90 and -180 <= lon <= 180)
                    for lat, lon in zip(values[::2], values[1::2])):
                raise ValueError("Invalid mare polygon")
            polygons += 1
            continue
        name, kind, lat, lon, diameter, major = fields
        if (not name.strip() or name.casefold() in names or
                kind not in set(KINDS.values()) | HUMAN_KINDS or
                not (-90 <= float(lat) <= 90 and -180 <= float(lon) <= 180) or
                not (math.isfinite(float(diameter)) and float(diameter) >= 0) or major not in {"0", "1"}):
            raise ValueError(f"Invalid or duplicate feature: {line}")
        names.add(name.casefold())
        if kind in HUMAN_KINDS:
            sites.append(line)
        else:
            named += 1
    return named, polygons, sites


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path, nargs="?")
    parser.add_argument("mare_shapes", type=Path, nargs="?")
    parser.add_argument("output", type=Path, nargs="?", default=Path("assets/lunar-map.tsv.gz"))
    parser.add_argument("--sites", type=Path, default=Path("assets/landing-sites.tsv"))
    parser.add_argument("--validate", action="store_true", help="Check the existing bundled archive and curated layer")
    parser.add_argument("--check", action="store_true", help="Compare regenerated content with the existing archive")
    args = parser.parse_args()
    curated = [line for line in args.sites.read_text(encoding="utf-8-sig").splitlines() if line and not line.startswith("#")]
    named, polygons, sites = validate(curated)
    if named or polygons:
        parser.error("The curated input must contain only human sites")
    if args.validate:
        content = gzip.decompress(args.output.read_bytes()).decode("utf-8")
    else:
        if args.catalog is None or args.mare_shapes is None:
            parser.error("Supply both pinned archives to generate the map")
        verify_source(args.catalog, "Moon Gazetteer")
        verify_source(args.mare_shapes, "LROC mare boundaries")
        named = sorted((row for row in features(args.catalog) if row[1] not in HUMAN_KINDS),
                       key=lambda row: (not row[5], -row[4], row[0]))
        lines = curated + [f"{name}\t{kind}\t{lat:.4f}\t{lon:.4f}\t{diam:.2f}\t{int(major)}"
                           for name, kind, lat, lon, diam, major in named]
        lines.extend("M\t" + "\t".join(f"{lat:.2f}\t{lon:.2f}" for lon, lat in ring)
                     for ring in maria(args.mare_shapes))
        content = "\n".join(lines) + "\n"
    named, polygons, actual_sites = validate(content.splitlines())
    if actual_sites != curated:
        raise SystemExit("Bundled human sites differ from the curated input")
    if args.check and gzip.decompress(args.output.read_bytes()).decode("utf-8") != content:
        raise SystemExit("Regenerated map differs from the bundled map")
    if not (args.validate or args.check):
        with args.output.open("wb") as output, gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as archive:
            archive.write(content.encode("utf-8"))
    print(f"{named} named natural features, {len(actual_sites)} curated sites, {polygons} mare polygons")


if __name__ == "__main__":
    main()
