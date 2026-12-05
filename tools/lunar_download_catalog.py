# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Published source files and geographic queues for the Lunar Atlas archive."""

from collections import defaultdict
from dataclasses import dataclass
import json
import math
from pathlib import Path

from kaguya_archive import SOURCE_BYTES
from lunar_archive import GLOBAL, GLOBAL_FILES, LAYERS, kaguya_bounds, polar_bounds, wac_bounds, wac_dimensions
from lunar_preview import COPERNICUS_BOUNDS, COPERNICUS_LAYER, WAC_CROPS, WacCrop

TOOLS = Path(__file__).resolve().parent
KAGUYA_PATH = Path("JAXA/Kaguya/TC-Ortho-v2.0")
KAGUYA_LAYER = "kaguya-source"
KAGUYA_URL = "https://data.darts.isas.jaxa.jp/pub/pds3/sln-l-tc-5-ortho-map-v2.0/"
SVS_URL = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/"
WAC_URL = "https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/DATA/MDR/WAC_EMP/"
LOLA_URL = "https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/polar/img/"
ROBBINS_URL = ("https://astrogeology.usgs.gov/ckan/dataset/f89f5478-b69a-486c-b9b5-30d7b0c5ad2b/"
               "resource/c4f25cc2-4f8a-4207-a845-5e176da3ac5a/download/lunar_crater_database_robbins_2018")
REGIONS = {
    "near": "Earth-facing mid-latitudes",
    "polar": "North and south poles",
    "far": "Far side",
}
GLOBAL_REGION = "global"
CUSTOM_LAYER = "custom"
EARTH_FACING_LONGITUDES = (-90, 90)
POLAR_BAND_MIN_LATITUDE = 51


@dataclass(frozen=True)
class SourceFile:
    path: Path
    url: str
    size: int | None
    sha256: str | None = None
    crop: WacCrop | None = None


@dataclass(frozen=True)
class Product:
    id: str
    layer: str
    region: str
    files: tuple[SourceFile, ...]
    priority: float = 0
    north: int | None = None
    west: int | None = None
    bounds: tuple[float, float, float, float] = GLOBAL

    @property
    def key(self):
        identifier = self.id.lower() if self.layer.startswith("wac-") else self.id
        return f"{self.layer}:{identifier}"

    @property
    def name(self):
        if self.layer == COPERNICUS_LAYER:
            return f"WAC · {self.files[0].crop.pitch} ppd window"
        if self.layer.startswith("lola-"):
            return "North cap" if self.id == "n" else "South cap"
        return LAYERS.get(self.layer, (self.layer,))[0] if self.id == "global" else self.id

    @property
    def bytes(self):
        return sum(item.size or 0 for item in self.files)

    @property
    def original_count(self):
        return len(self.files) if self.layer.startswith("wac-") or self.layer == COPERNICUS_LAYER else 1


def region_at(latitude, longitude):
    if abs(latitude) >= 60:
        return "polar"
    longitude = (longitude + 180) % 360 - 180
    west, east = EARTH_FACING_LONGITUDES
    return "near" if west < longitude < east else "far"


def on_earth_facing_side(product):
    west, east = EARTH_FACING_LONGITUDES
    return west <= product.bounds[0] and product.bounds[2] <= east


def latitude_token(latitude):
    return f"{'S' if latitude < 0 else 'N'}{abs(latitude):02}"


def kaguya_products(west=-180, east=180, south=-90, north=90, prefix=KAGUYA_PATH):
    if not (-180 <= west < east <= 360 and east - west <= 360 and -90 <= south < north <= 90):
        raise ValueError("Give increasing lunar bounds within −180° to 360° longitude and −90° to 90° latitude.")
    first = 3 * math.floor(west / 3)
    for column in range(first, min(math.ceil(east), first + 360), 3):
        longitude = column % 360
        volume = Path(f"lon{longitude:03}") / "data"
        for latitude in range(3 * math.floor(south / 3), math.ceil(north), 3):
            key = f"TCO_MAP_02_{latitude_token(latitude + 3)}E{longitude:03}{latitude_token(latitude)}E{longitude + 3:03}SC"
            url = f"{KAGUYA_URL}{volume.as_posix()}/{key}"
            files = (SourceFile(prefix / volume / f"{key}.lbl", url + ".lbl", None),
                     SourceFile(prefix / volume / f"{key}.img", url + ".img", SOURCE_BYTES))
            score = math.cos(math.radians(column + 1.5)) * math.cos(math.radians(latitude + 1.5))
            yield Product(key, KAGUYA_LAYER, region_at(latitude + 1.5, column + 1.5), files, score,
                          latitude + 3, longitude, kaguya_bounds(longitude, latitude + 3))


def wac_recipes_path():
    packaged = TOOLS / "LunarWacRecipes.json"
    return packaged if packaged.is_file() else TOOLS.parent / "src/UnphasedNina/Features/atlas/LunarWacRecipes.json"


def wac_products():
    recipes = json.loads(wac_recipes_path().read_text(encoding="utf-8-sig"))
    for code, recipe in sorted(recipes.items()):
        west, south, east, north = wac_bounds(code.lower())
        region = region_at((south + north) / 2, (west + east) / 2)
        polar = code.startswith("P")
        for pitch, bands in ((152, (643, 566, 415)), (304, (643,))):
            width, height = wac_dimensions(code.lower(), pitch)
            if polar:
                sector = f"{'north' if code == 'P900N0000' else 'south'}-{pitch}"
            else:
                sector = f"equatorial/{code}"
            files = []
            for index, band in enumerate(bands):
                name = f"WAC_EMP_{band}NM_{code}_{pitch}P.IMG"
                files.append(SourceFile(Path("LROC/WAC_EMP") / sector / name, WAC_URL + name,
                                        width * (height + 1) * 4, recipe["hashes"][3 if pitch == 304 else index]))
            yield Product(code, f"wac-{pitch}", region, tuple(files), bounds=(west, south, east, north))


def global_products():
    # These are the source pins used by LunarAtlasAssets.cs and the source archive inventory.
    checksums = {
        "lroc_color_16bit_srgb.tif": "4be1ed002f72c2a96ab245af64cf8a84c560d5498a2a7e7e3b568d38e2833752",
        "lroc_color_poles.tif": "15a6b44b26dc963123ea6e14c4e1e193daa00162d8b40ac36bf3cc0e0740d287",
        "lroc_color_poles_16k.tif": "dbff4356479764d89f9fd7722140043eeddbc2cafbad4dec5950858e2df77ac54",
        "lroc_color_poles_8k.tif": "4af8b0cd4d50c30851359d98e7e72040240dd8d03256b58b345b5b76e9edb4ef",
        "ldem_64_uint.tif": "0f40bce8b42864deddb6943a38474879e691d5b20647aa5e54c2612b23106499",
        "ldem_16_uint.tif": "45a2b32d56e81ed30db07fead8abc842b249b6511219d9ca2c53f81bc2dc5d62",
    }
    for filename, digest in checksums.items():
        layer, size = GLOBAL_FILES[filename]
        folder = "elevation" if layer.startswith("elevation-") else "colour"
        file = SourceFile(Path("NASA-SVS/4720") / folder / filename, SVS_URL + filename, size, digest)
        yield Product("global", layer, GLOBAL_REGION, (file,))
    name = "lunar_crater_database_robbins_2018.zip"
    file = SourceFile(Path("USGS/Robbins") / name, ROBBINS_URL, GLOBAL_FILES[name][1],
                      "694137e141138892555d0f976446875331d3317ea506ddf055d91b917ca307ab")
    yield Product("global", "robbins", GLOBAL_REGION, (file,))


def lola_products():
    checksums = {
        ("120", "n"): (4918, "58ff3ddda471f707bc7536f394554e39fa631d93643c5f230a39acf4ef1d0e20",
                       "75c4f50576e763761dbcc73638d1eb65a3c3c73a54127fc8b5e1672829cf7fb1"),
        ("120", "s"): (4991, "5c59b16ec8a610792b1776fa082e409c8cc9f6743757710d14876ef366acd99a",
                        "ae3afc3c75c33d43666ca06c83ca08f0b12ef03b7d36d2d791d972730794391b"),
        ("60", "n"): (4918, "8462a2bb6f4700fed2dd5040a255a3b0fc1f8a1ab3e8a4270667bdd08c5883c9",
                      "16412a3729955825284306010bfcb015f0d3bc716c34160eb2d6efc134162776"),
        ("60", "s"): (4991, "012070ba153284dbbe106df602c6f7c3e005438f044644d36662b62630658dac",
                      "d6d65d69c81af3936cc667ced1c0bb1dcd2486f8bbb6215ede0645177dac6ce2"),
    }
    for (metres, hemisphere), (label_bytes, label_hash, image_hash) in checksums.items():
        folder = Path("LOLA/PDS/polar") / f"{metres}m"
        name = f"ldem_75{hemisphere}_{metres}m"
        image_bytes = 116_250_752 if metres == "120" else 465_003_008
        yield Product(hemisphere, f"lola-{metres}", "polar", tuple(
            SourceFile(folder / (name + suffix), LOLA_URL + name + suffix, size, digest)
            for suffix, size, digest in ((".lbl", label_bytes, label_hash), (".img", image_bytes, image_hash))),
            bounds=polar_bounds(hemisphere == "n", 75))


def download_catalog():
    catalog = defaultdict(list)
    for products in (kaguya_products(), wac_products(), global_products(), lola_products()):
        for product in products:
            catalog[product.layer].append(product)
    west, south, east, north = COPERNICUS_BOUNDS
    for pitch in (152, 304):
        files = tuple(SourceFile(crop.path, WAC_URL + crop.source_path.name, crop.size, crop.sha256, crop)
                      for crop in WAC_CROPS if crop.pitch == pitch)
        catalog[COPERNICUS_LAYER].append(Product(f"wac-{pitch}", COPERNICUS_LAYER, GLOBAL_REGION, files,
                                                bounds=COPERNICUS_BOUNDS))
    for product in catalog[KAGUYA_LAYER]:
        left, bottom, right, top = product.bounds
        if left < east and right > west and bottom < north and top > south:
            catalog[COPERNICUS_LAYER].append(product)
    return dict(catalog)
