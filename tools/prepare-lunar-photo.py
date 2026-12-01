# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Rebuild the bundled lunar photo texture from the NASA SVS 4720 LROC global 8K color TIFF.

The bundled copy is the small one, because every install carries it offline: the deeper maps are
opt-in downloads that the user chooses in the atlas options. Resampling happens here, once, from the
pinned NASA source, so the shipped derivative is reproducible from a single documented command.
"""

import argparse
import hashlib
from pathlib import Path

from PIL import Image

SOURCE_URL = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles_8k.tif"
SOURCE_SHA256 = "4AF8B0CD4D50C30851359D98E7E72040240DD8D03256B58B345B5B76E9EDB4EF"
SOURCE_WIDTH, SOURCE_HEIGHT = 8192, 4096

# The texture every install ships: 4096 x 2048 at quality 85, which is more than the screen path
# ever samples (its relief raster is capped at 1536 px) and about a quarter of the 8K file.
BUNDLED_WIDTH = 4096
BUNDLED_QUALITY = 85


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
    parser.add_argument("--output", type=Path, default=root / "assets" / "lroc_color_4k.jpg")
    parser.add_argument("--width", type=int, default=BUNDLED_WIDTH,
                        help="map width to write; 8192 keeps the map as NASA published it, unresampled")
    parser.add_argument("--quality", type=int, default=BUNDLED_QUALITY)
    arguments = parser.parse_args()

    actual = sha256(arguments.source)
    if actual != SOURCE_SHA256:
        raise SystemExit(f"source hash {actual} does not match {SOURCE_SHA256}; fetch {SOURCE_URL}")
    if not 1024 <= arguments.width <= SOURCE_WIDTH or arguments.width % 2:
        raise SystemExit(f"--width must be an even number between 1024 and {SOURCE_WIDTH}")
    with Image.open(arguments.source) as image:
        image.load()
        if image.size != (SOURCE_WIDTH, SOURCE_HEIGHT):
            raise SystemExit(f"expected a {SOURCE_WIDTH} x {SOURCE_HEIGHT} map, found {image.size[0]} x {image.size[1]}")
        converted = image.convert("RGB")
        if arguments.width != SOURCE_WIDTH:
            converted = converted.resize((arguments.width, arguments.width // 2), Image.LANCZOS)
        converted.save(arguments.output, "JPEG", quality=arguments.quality, subsampling=0, optimize=True)
    print(f"{arguments.output} is {arguments.output.stat().st_size} bytes, hash {sha256(arguments.output)}")


if __name__ == "__main__":
    main()
