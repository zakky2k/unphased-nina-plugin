# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
import hashlib
from io import BytesIO
from pathlib import Path
import sys
import unittest
from unittest.mock import patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
import verify_graphics as guard


class InstallerGraphics(unittest.TestCase):
    def check(self, extra):
        payload = b"MZfixture"
        sha = hashlib.sha256(payload).hexdigest()
        entries = {guard.WGPU: payload, "renderer/" + guard.WGPU: payload, guard.SKIA: payload}
        buf = BytesIO()
        with ZipFile(buf, "w") as archive:
            for name, data in (entries | extra).items():
                archive.writestr(name, data)
        with ZipFile(buf) as archive, patch.object(guard, "SKIA_SHA256", sha):
            guard.inspect(archive, sha)

    def test_graphics_policy(self):
        self.check({"UnphasedTerrain.dll": b"MZvulkan-1.dll"})
        for name, data in [
            ("renderer/D3DCompiler_47.dll", b"MZ"),
            ("UnphasedTerrain.dll", b"MZdxgi.DLL"),
            ("renderer/atlas_gpu.dll", b"MZ" + "d3d12.dll".encode("utf-16le")),
            ("atlas-cache/extra.bin", b"MZpayload"),
            (guard.SKIA, b"MZold"),
            (guard.WGPU, b"MZold"),
            ("renderer/" + guard.WGPU, b"MZold"),
        ]:
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.check({name: data})


if __name__ == "__main__":
    unittest.main()
