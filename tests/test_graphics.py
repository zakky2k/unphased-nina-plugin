# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
import hashlib
import json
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
        for name in ("UnphasedTerrain.dll", "renderer/atlas_gpu.dll"):
            entries[name] = b"MZ" + guard.WGPU.encode() + b"\0"
        entries[guard.RENDERER] = b"MZSkiaSharp"
        entries[guard.DEPS] = json.dumps({"libraries": {"Unphased.Orrery/1.0": {}, "SkiaSharp/3.119.1": {}}})
        buf = BytesIO()
        with ZipFile(buf, "w") as archive:
            for name, data in (entries | extra).items():
                if data is not None:
                    archive.writestr(name, data)
        with ZipFile(buf) as archive, patch.object(guard, "SKIA_SHA256", sha):
            guard.inspect(archive, sha)

    def test_compiled_orrery(self):
        self.check({"orrery/states.bin": b"data"})
        for name, data in [
            (guard.RENDERER, None),
            (guard.DEPS, None),
            ("renderer/adapter.js", b"stub"),
            ("orrery/scene.JS", b"stub"),
            ("orrery/saturn-ring-profile.js", b"stub"),
            ("renderer/ClearScriptV8.win-x64.dll", b"MZ"),
            ("renderer/Newtonsoft.Json.dll", b"MZ"),
            (guard.RENDERER, b"MZMicrosoft.ClearScript.V8"),
            (guard.RENDERER, b"MZ" + "Newtonsoft.Json".encode("utf-16le")),
            (guard.DEPS, b'{"libraries":{"Unphased.Orrery/1.0":{},"Microsoft.ClearScript.V8/7.5.1.1":{}}}'),
            (guard.DEPS, b'{"libraries":{"Unphased.Orrery/1.0":{}},"targets":{"net8.0":{"Newtonsoft.Json/13.0.3":{}}}}'),
            (guard.DEPS, b'{}'),
        ]:
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.check({name: data})

    def test_graphics_policy(self):
        self.check({"UnphasedTerrain.dll": b"MZvulkan-1.dll\0" + guard.WGPU.encode() + b"\0"})
        for name, data in [
            ("UnphasedTerrain.dll", None),
            ("renderer/atlas_gpu.dll", b"MZwgpu_native-release.dll\0"),
            ("wgpu_native-release.dll", b"MZold"),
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
