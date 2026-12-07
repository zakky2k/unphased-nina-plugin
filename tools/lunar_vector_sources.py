# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Read the source vector data for the archive viewer and NINA map builder."""

import math
import struct
import xml.etree.ElementTree as ET
import zipfile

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


def vector_entry(archive, suffix, maximum):
    entries = [entry for entry in archive.infolist() if entry.filename.lower().endswith(suffix)]
    if len(entries) != 1 or not 0 < entries[0].file_size <= maximum:
        raise ValueError(f"Expected one bounded {suffix} member in the overlay archive.")
    return entries[0]


def features(source):
    with zipfile.ZipFile(source) as archive:
        with archive.open(vector_entry(archive, ".kml", 128 << 20)) as xml:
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
        data = archive.read(vector_entry(archive, ".shp", 32 << 20))
    offset = 100
    while offset < len(data):
        _, words = struct.unpack_from(">ii", data, offset)
        record = offset + 8
        offset = record + 2 * words
        if words < 2 or offset > len(data):
            raise ValueError("Invalid mare shapefile record length.")
        shape, = struct.unpack_from("<i", data, record)
        if shape != 5:
            continue
        parts, points = struct.unpack_from("<ii", data, record + 36)
        start = record + 44
        if not (0 < parts <= points and start + parts * 4 + points * 16 <= offset):
            raise ValueError("Invalid mare shapefile polygon.")
        indices = (*struct.unpack_from(f"<{parts}i", data, start), points)
        start += parts * 4
        if indices[0] != 0 or any(left >= right for left, right in zip(indices, indices[1:])):
            raise ValueError("Invalid mare shapefile polygon indices.")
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
