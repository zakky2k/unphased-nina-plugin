# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Inventory complete JAXA TC Ortho Map v2.0 products on local archive drives."""

from dataclasses import dataclass
from pathlib import Path
import re

SOURCE_SIZE = 12288
SOURCE_BYTES = SOURCE_SIZE * SOURCE_SIZE * 2
PRODUCT = re.compile(r"TCO_MAP_02_([NS])(\d{2})E(\d{3})([NS])(\d{2})E(\d{3})SC")


@dataclass(frozen=True)
class ArchiveProduct:
    image: Path
    west: int
    north: int


def product_location(stem):
    match = PRODUCT.fullmatch(stem)
    if not match:
        return None
    sign, latitude, longitude, south_sign, south_latitude, east = match.groups()
    north = int(latitude) * (-1 if sign == "S" else 1)
    south = int(south_latitude) * (-1 if south_sign == "S" else 1)
    longitude = int(longitude)
    if not (-90 < north <= 90 and north % 3 == longitude % 3 == 0
            and 0 <= longitude < 360 and north - south == int(east) - longitude == 3):
        return None
    return (longitude + 180) % 360 - 180, north


def has_complete_source(image, size):
    return size == SOURCE_BYTES and all(image.with_suffix(suffix).is_file() for suffix in (".lbl", ".sha256"))


def complete_products(archives):
    products = {}
    for archive in archives:
        for image in archive.glob("lon*/data/*.img"):
            location = product_location(image.stem)
            if location is None or image.stem in products:
                continue
            try:
                if not has_complete_source(image, image.stat().st_size):
                    continue
            except FileNotFoundError:
                continue
            west, north = location
            products[image.stem] = ArchiveProduct(image, west, north)
    return products
