# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Archived source windows for the Copernicus preview."""

from dataclasses import dataclass
from math import ceil
from pathlib import Path

COPERNICUS_LAYER = "copernicus-preview"
COPERNICUS_BOUNDS = (-23.83, 7.27, -16.33, 11.97)
COPERNICUS_SECTOR = "E300N3150"


@dataclass(frozen=True)
class WacCrop:
    pitch: int
    wave: int
    first_row: int
    first_column: int
    height: int
    width: int
    north_sample: float
    west_sample: float
    sha256: str

    @property
    def path(self):
        return Path("Previews/Copernicus") / f"WAC_EMP_{self.wave}NM_COPERNICUS_{self.pitch}P.IMG"

    @property
    def source_path(self):
        return (Path("LROC/WAC_EMP/equatorial") / COPERNICUS_SECTOR
                / f"WAC_EMP_{self.wave}NM_{COPERNICUS_SECTOR}_{self.pitch}P.IMG")

    @property
    def stride(self):
        return self.pitch * 90 * 4

    @property
    def source_bytes(self):
        return (self.pitch * 60 + 1) * self.stride

    @property
    def row_bytes(self):
        return self.width * 4

    @property
    def size(self):
        return self.height * self.row_bytes

    def row_offset(self, row):
        return (1 + self.first_row + row) * self.stride + 4 * self.first_column

    def metadata(self, url):
        return {"source": url, "sector": COPERNICUS_SECTOR, "band_nm": self.wave, "sha256": self.sha256,
                "first_row": self.first_row, "first_column": self.first_column, "width": self.width,
                "height": self.height, "sample_type": "little-endian float32",
                "north_sample_deg": self.north_sample, "west_sample_deg": self.west_sample,
                "pixels_per_degree": self.pitch}


def wac_crop(pitch, wave, digest):
    # Published E300N3150 PC_REAL labels have one header record and these projection offsets.
    sample_offset, line_offset = (-41041.5, 9118.5) if pitch == 152 else (-82080.5, 18239.5)
    west, south, east, north = COPERNICUS_BOUNDS
    left = ceil((west + 360) * pitch + sample_offset)
    right = ceil((east + 360) * pitch + sample_offset)
    top = ceil(line_offset - north * pitch)
    bottom = ceil(line_offset - south * pitch)
    return WacCrop(pitch, wave, top, left, bottom - top, right - left, (line_offset - top) / pitch,
                   (left - sample_offset) / pitch - 360, digest)


# Fingerprints of the exact windows cut from the checksum-verified PDS originals.
WAC_CROPS = (
    wac_crop(152, 643, "a032cc2094f1c1f32e2c6c712bd5defec1ae569c64d622c05785875066081c6d"),
    wac_crop(152, 566, "ee34be44fc0fb065d8b51d705f3bdede560b44690936e40224226560d307f81b"),
    wac_crop(152, 415, "c7a89705ab07219c8cec5bacb4918c658c332fe7ce7c632175510f79c223cf3c"),
    wac_crop(304, 643, "a449720618cd5e338ac22d12b5d4d4ef6a04453439dc1a3366c18d8bf48d8af2"),
)
WAC_CROPS_BY_NAME = {crop.path.name.lower(): crop for crop in WAC_CROPS}
