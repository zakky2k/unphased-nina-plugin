# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Rebuild the glyph sprite pair the plugin ships from the master sheet.

assets/photorealistic-glyphs.png stays the master: it is what a reviewer can open, and it carries the
alpha channel. What ships is that sheet split in two - an RGB JPEG for the photographs, plus a zlib
alpha plane for the outlines - because a PNG of photographs pays twice: once for the photographic
content and once for the alpha it stores inside every pixel. The alpha plane alone compresses to a
fraction of its raw size, since it is flat outside each glyph and soft only at the rims.
"""

import argparse
import hashlib
import zlib
from pathlib import Path

from PIL import Image, ImageChops

QUALITY = 90


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest().upper()


def mean_error(expected, shipped):
    """Mean and worst per-channel difference between the master sheet and what the plugin will load."""
    difference = ImageChops.difference(expected, shipped)
    bands = len(difference.getbands())
    # PIL flattens the histogram per band, so the sample value is the position inside each block of 256.
    total = sum(index % 256 * count for index, count in enumerate(difference.histogram()))
    worst = max(band[1] for band in difference.getextrema())
    return total / (difference.width * difference.height * bands), worst


def main():
    root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=root / "assets" / "photorealistic-glyphs.png")
    parser.add_argument("--jpeg", type=Path, default=root / "assets" / "photorealistic-glyphs.jpg")
    parser.add_argument("--alpha", type=Path, default=root / "assets" / "photorealistic-glyphs-alpha.zlib")
    parser.add_argument("--quality", type=int, default=QUALITY)
    arguments = parser.parse_args()

    with Image.open(arguments.source) as sheet:
        if sheet.mode != "RGBA":
            raise SystemExit(f"{arguments.source} must be an RGBA sheet, found {sheet.mode}")
        rgb = sheet.convert("RGB")
        rgb.save(arguments.jpeg, "JPEG", quality=arguments.quality, subsampling=0, optimize=True)
        plane = sheet.getchannel("A").tobytes()
        arguments.alpha.write_bytes(zlib.compress(plane, 9))
        with Image.open(arguments.jpeg) as encoded:
            reassembled = Image.merge("RGBA", (*encoded.convert("RGB").split(), sheet.getchannel("A")))
            average, worst = mean_error(sheet, reassembled)

    print(f"{arguments.source} {arguments.source.stat().st_size} bytes, {sheet.size[0]} x {sheet.size[1]}")
    print(f"{arguments.jpeg} {arguments.jpeg.stat().st_size} bytes, hash {sha256(arguments.jpeg)}")
    print(f"{arguments.alpha} {arguments.alpha.stat().st_size} bytes from {len(plane)} raw, "
          f"hash {sha256(arguments.alpha)}")
    print(f"reassembled sheet mean error {average:.2f}, worst {worst} levels")


if __name__ == "__main__":
    main()
