# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Validate the installer itself, including native dependencies inside allowed filenames."""
import hashlib
from pathlib import Path, PurePosixPath
import re
import sys
from zipfile import ZipFile

GRAPHICS = re.compile(rb"(?:d3d[a-z0-9_]{0,32}|dxgi|dxguid|dxcompiler|dxil|directx|"
                      rb"d2d1|ddraw|dcomp|directwriteforwarder|sharpdx[\w.]*|vortice[\w.]*)\.dll", re.I)
WGPU = "wgpu_native-release.dll"
SKIA = "renderer/libSkiaSharp.dll"
SKIA_SHA256 = "976cf9987a20cb787e86dd168f35189d87ac2a33ac5f73e6745a133347709947"


def inspect(archive, runtime_hash):
    required = {WGPU: runtime_hash, "renderer/" + WGPU: runtime_hash, SKIA: SKIA_SHA256}
    seen = set()
    for entry in archive.infolist():
        name = entry.filename.replace("\\", "/")
        leaf = PurePosixPath(name).name
        if name.casefold() in seen or GRAPHICS.fullmatch(leaf.encode()):
            raise ValueError(f"Forbidden or duplicate library path: {name}")
        seen.add(name.casefold())
        with archive.open(entry) as stream:
            if stream.read(2) != b"MZ":
                if name in required or leaf.lower().endswith((".dll", ".exe")):
                    raise ValueError(f"Invalid executable: {name}")
                continue
            if not name.lower().endswith(".dll"):
                raise ValueError(f"Unexpected executable: {name}")
            data = b"MZ" + stream.read()
        # PE import and delay-load names are ASCII. Also catch literal UTF-16
        # managed lookups. Strings alone cannot prove the active backend.
        match = GRAPHICS.search(data.replace(b"\0", b""))
        if match:
            raise ValueError(f"Forbidden graphics reference in {name}: {match[0]!r}")
        if name in required and hashlib.sha256(data).hexdigest() != required.pop(name):
            raise ValueError(f"Unexpected native renderer: {name}")
    if required:
        raise ValueError(f"Missing native dependencies: {sorted(required)}")


def verify(installer, core):
    source = (Path(core) / "build/Restore-VulkanRuntime.ps1").read_text(encoding="utf-8")
    pin, = re.findall(r"(?im)^\s*\$runtimeSha256\s*=\s*'([0-9a-f]{64})'\s*$", source)
    with ZipFile(installer) as archive:
        inspect(archive, pin.lower())


if __name__ == "__main__":
    verify(*sys.argv[1:])
