# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Package the local archive dashboard, optionally with its own Windows Python."""

import argparse
import os
from pathlib import Path
import sys
from tempfile import NamedTemporaryFile
from zipfile import ZIP_DEFLATED, ZipFile

from lunar_download_catalog import wac_recipes_path

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parent
FILES = (
    "open-lunar-atlas-archive.cmd", "view-lunar-archive.py", "view-kaguya-archive.py",
    "Get-KaguyaSources.ps1", "download-kaguya.py", "kaguya-archive.html",
    "lunar-archive.js", "lunar-archive-basemap.js", "lunar-download-controls.js",
    "lunar_archive.py", "kaguya_archive.py", "lunar_download_catalog.py", "lunar_downloads.py", "lunar_transfer.py",
)


def windows_python():
    root = Path(sys.base_prefix)
    if sys.platform != "win32" or not (root / "Lib").is_dir() or not (root / "python.exe").is_file():
        raise ValueError("Build the Windows bundle from a full Windows Python installation.")
    for path in (root / "python.exe", root / "LICENSE.txt", *sorted(root.glob("*.dll"))):
        yield path, f"python/{path.name}"
    for library in (root / "Lib", root / "DLLs"):
        for folder, dirs, names in os.walk(library):
            dirs[:] = [name for name in sorted(dirs) if name not in {"__pycache__", "site-packages", "test",
                                                                   "ensurepip", "idlelib", "tkinter", "turtledemo"}]
            for name in sorted(names):
                path = Path(folder) / name
                yield path, "python/" + path.relative_to(root).as_posix()


def package(path, bundle):
    files = [(TOOLS / name, name) for name in FILES]
    files.extend(((wac_recipes_path(), "LunarWacRecipes.json"), (TOOLS / "ARCHIVE-DOWNLOADER.md", "README.md"),
                  (REPO / "LICENSE.txt", "LICENSE.txt"), (REPO / "THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.txt")))
    if bundle:
        files.extend(windows_python())
    path.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(dir=path.parent, suffix=".zip", delete=False) as staged:
        temporary = Path(staged.name)
    try:
        with ZipFile(temporary, "w", ZIP_DEFLATED, compresslevel=5) as archive:
            for source, name in files:
                archive.write(source, arcname=name)
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=REPO / "artifacts/Lunar-Atlas-Archive.zip")
    parser.add_argument("--bundle-python", action="store_true", help="Include the current Windows Python interpreter and standard library.")
    args = parser.parse_args()
    try:
        package(args.output.resolve(), args.bundle_python)
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 1
    print(args.output.resolve())
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
