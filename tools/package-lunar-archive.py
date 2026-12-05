# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Package the local archive dashboard, optionally with its own Windows Python."""

import argparse
from importlib.metadata import distribution, PackageNotFoundError
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import NamedTemporaryFile, TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile

from lunar_download_catalog import wac_recipes_path

TOOLS = Path(__file__).resolve().parent
REPO = TOOLS.parent
FILES = (
    "open-lunar-atlas-archive.cmd", "view-lunar-archive.py", "view-kaguya-archive.py",
    "Get-KaguyaSources.ps1", "download-kaguya.py", "kaguya-archive.html",
    "lunar-archive.js", "lunar-archive-basemap.js", "lunar-download-controls.js",
    "lunar_archive.py", "kaguya_archive.py", "lunar_download_catalog.py", "lunar_downloads.py", "lunar_transfer.py",
    "lunar_preview.py", "lunar_cache.py", "lunar-cache.html", "lunar-cache-controls.js",
    "prepare-kaguya-copernicus.py", "prepare-lunar-photometry.py",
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
    for package in ("numpy", "Pillow"):
        installed = distribution(package)
        for name in installed.files or ():
            folder = name.parts[0].lower()
            if (not folder.startswith(("numpy", "pillow")) and folder != "pil"
                    or any(part in {"__pycache__", "tests"} for part in name.parts)
                    or name.suffix == ".pyc"):
                continue
            path = Path(installed.locate_file(name))
            if path.is_file():
                yield path, "python/Lib/site-packages/" + name.as_posix()


def windows_cache_builder(folder, standalone):
    plugin = REPO / "src/UnphasedNina/UnphasedNina.csproj"
    host = TOOLS / "AtlasCacheBuilder/AtlasCacheBuilder.csproj"
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise ValueError("Install the .NET SDK on the machine that packages the Atlas cache builder.")
    subprocess.run([dotnet, "build", str(plugin), "-c", "Release", "-v", "quiet"], cwd=REPO, check=True)
    subprocess.run([dotnet, "publish", str(host), "-c", "Release", "-r", "win-x64",
                    "--self-contained", str(standalone).lower(), "-o", str(folder), "-v", "quiet"],
                   cwd=REPO, check=True)
    for name in ("UnphasedNina.dll", "UnphasedCore.dll", "astronomy.dll"):
        shutil.copy2(plugin.parent / "bin/Release/net8.0-windows" / name, folder / name)
    files = [(path, "cache-builder/" + path.relative_to(folder).as_posix()) for path in folder.rglob("*")
             if path.is_file() and path.suffix != ".pdb"]
    assets = json.loads((host.parent / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    libraries = json.loads((folder / "AtlasCacheBuilder.deps.json").read_text(encoding="utf-8-sig"))["libraries"]
    for key, details in libraries.items():
        if not key.startswith("runtimepack.") and details.get("type") != "package":
            continue
        package = key.removeprefix("runtimepack.").lower()
        source = next((Path(root) / package for root in assets["packageFolders"]
                       if (Path(root) / package).is_dir()), None)
        if source:
            files.extend((path, f"cache-builder/notices/{package}/{path.name}") for path in source.iterdir()
                         if path.is_file() and path.name.upper().startswith(("LICENSE", "THIRD-PARTY-NOTICES")))
    return files


def package(path, bundle):
    files = [(TOOLS / name, name) for name in FILES]
    files.extend(((wac_recipes_path(), "LunarWacRecipes.json"), (TOOLS / "ARCHIVE-DOWNLOADER.md", "README.md"),
                  (REPO / "LICENSE.txt", "LICENSE.txt"), (REPO / "THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.txt")))
    if bundle:
        files.extend(windows_python())
    path.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="lunar-archive-package-", dir=path.parent) as staged:
        staging = Path(staged)
        if sys.platform == "win32":
            files.extend(windows_cache_builder(staging / "cache-builder", bundle))
        temporary = staging / path.name
        with ZipFile(temporary, "w", ZIP_DEFLATED, compresslevel=5) as archive:
            for source, name in files:
                archive.write(source, arcname=name)
        temporary.replace(path)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=REPO / "artifacts/Lunar-Atlas-Archive.zip")
    parser.add_argument("--bundle-python", action="store_true", help="Include the current Windows Python interpreter and standard library.")
    args = parser.parse_args()
    try:
        package(args.output.resolve(), args.bundle_python)
    except PackageNotFoundError as error:
        print(f"Install NumPy and Pillow in the Python used to package the archive: {error}", file=sys.stderr)
        return 1
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        print(error, file=sys.stderr)
        return 1
    print(args.output.resolve())
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
