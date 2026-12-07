# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Build lunar-map.tsv.gz from the pinned USGS/LROC sources and curated human sites."""

import argparse
import gzip
import hashlib
import math
from pathlib import Path

from lunar_vector_sources import HUMAN_KINDS, KINDS, features, maria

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
