# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Rebuild assets/lroc_color_8k.jpg from the NASA SVS 4720 LROC global 8K color TIFF."""

import argparse
import hashlib
from pathlib import Path

from PIL import Image

SOURCE_URL = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles_8k.tif"
SOURCE_SHA256 = "4AF8B0CD4D50C30851359D98E7E72040240DD8D03256B58B345B5B76E9EDB4EF"
QUALITY = 90


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest().upper()


def main():
    root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="the lroc_color_poles_8k.tif downloaded from NASA SVS 4720")
    parser.add_argument("--output", type=Path, default=root / "assets" / "lroc_color_8k.jpg")
    arguments = parser.parse_args()

    actual = sha256(arguments.source)
    if actual != SOURCE_SHA256:
        raise SystemExit(f"source hash {actual} does not match {SOURCE_SHA256}; fetch {SOURCE_URL}")
    with Image.open(arguments.source) as image:
        image.load()
        if image.size != (8192, 4096):
            raise SystemExit(f"expected an 8192 x 4096 map, found {image.size[0]} x {image.size[1]}")
        image.convert("RGB").save(arguments.output, "JPEG", quality=QUALITY, subsampling=0, optimize=True)
    print(f"{arguments.output} is {arguments.output.stat().st_size} bytes, hash {sha256(arguments.output)}")


if __name__ == "__main__":
    main()
