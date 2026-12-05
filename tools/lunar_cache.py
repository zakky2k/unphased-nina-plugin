# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Compare archived originals with the caches consumed by Lunar Atlas."""

from dataclasses import dataclass
from importlib.util import find_spec
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from threading import Event, Lock, Thread
from zipfile import BadZipFile, ZipFile, is_zipfile

from kaguya_archive import product_location
from lunar_archive import LAYERS, wac_dimensions
from lunar_download_catalog import KAGUYA_LAYER, Product, SourceFile
from lunar_transfer import Busy, archive_lock

TOOLS = Path(__file__).resolve().parent
REFERENCE = "color-2025-full.tiles"
PILOT = "copernicus-kaguya-native-installed.tiles"
ACTIVE = {"building", "pausing"}
GLOBAL_CACHES = {
    "nasa-2025": (REFERENCE, 63_000_000),
    "nasa-2019-27k": ("color-2019-full.tiles", 79_000_000),
    "nasa-2019-16k": ("color-16k.jpg", 27_100_000),
    "nasa-2019-8k": ("color-8k.jpg", 7_700_000),
    "elevation-64": ("elevation-64.tiles", 461_000_000),
    "elevation-16": ("elevation-16.zlib", 30_000_000),
    "robbins": ("robbins-v1.gz", 18_000_000),
}


@dataclass(frozen=True)
class Target:
    product: Product
    path: Path
    required: tuple[tuple[str, SourceFile], ...]
    space: int

    @property
    def kaguya(self):
        return self.product.layer == KAGUYA_LAYER


def build_targets(catalog):
    base = {item.key: item for layer, items in catalog.items() if layer in GLOBAL_CACHES or
            layer == KAGUYA_LAYER or layer.startswith(("lola-", "wac-")) for item in items}
    targets = {}
    for product in base.values():
        layer = product.layer
        files = product.files
        if layer in GLOBAL_CACHES:
            path, size = GLOBAL_CACHES[layer]
        elif layer == KAGUYA_LAYER:
            path = Path("kaguya-native") / (product.id + ".tiles")
            size = 256 << 20
            files = files[-1:]
        elif layer.startswith("lola-"):
            path = f"polar-{layer.removeprefix('lola-')}{product.id}.tiles"
            size = files[-1].size
            files = files[-1:]
        else:
            pitch = int(layer.removeprefix("wac-"))
            path = f"wac-emp-{product.id.lower()}-{pitch}-installed.tiles"
            width, height = wac_dimensions(product.id.lower(), pitch)
            size = width * height * 5
        required = tuple((product.key, item) for item in files)
        if layer == "wac-304":
            coarse = base.get(f"wac-152:{product.id.lower()}")
            if coarse is None:
                continue
            required = tuple((coarse.key, item) for item in coarse.files) + required
        targets[product.key] = Target(product, Path(path), required, size)
    return targets


def find_original(index, key, expected):
    aliases = {expected.path.name.lower()}
    if key == "robbins:global":
        aliases.add(expected.path.stem.lower())
    return next((path for path in index.get(key, ()) if path.name.lower() in aliases), None)


def is_cache(path):
    try:
        if not path.is_file() or path.stat().st_size == 0:
            return False
        if path.suffix == ".tiles":
            return is_zipfile(path)
        with path.open("rb") as stream:
            prefix = stream.read(2)
            if path.suffix == ".zlib":
                return len(prefix) == 2 and prefix[0] & 15 == 8 and int.from_bytes(prefix, "big") % 31 == 0
            return prefix == (b"\x1f\x8b" if path.suffix == ".gz" else b"\xff\xd8")
    except OSError:
        return False


def native_pilot_products(root):
    try:
        with ZipFile(root / PILOT) as bundle:
            entry = bundle.getinfo("manifest.json")
            if entry.file_size > 65536:
                return set()
            manifest = json.loads(bundle.read(entry))
        if (manifest.get("key"), manifest.get("format")) != (
                "copernicus-kaguya-native", "unphased-regional-photo-v1"):
            return set()
        return {entry["product"] for entry in manifest["source"]["products"]
                if product_location(entry["product"]) is not None}
    except (OSError, BadZipFile, KeyError, TypeError, ValueError):
        return set()


def locate_builder():
    if os.name == "nt":
        for folder in (TOOLS / "cache-builder", TOOLS.parent / "artifacts/atlas-cache-builder"):
            app = folder / "AtlasCacheBuilder.exe"
            if app.is_file() and (folder / "UnphasedNina.dll").is_file():
                return app
    return None


def image_tools_available():
    return find_spec("numpy") is not None and find_spec("PIL") is not None


class CacheBuilds:
    def __init__(self, root, catalog, converter=None):
        self.root = root
        self.targets = build_targets(catalog)
        self.archive = (None, {})
        self.lock = Lock()
        self.stop = Event()
        self.closing = Event()
        self.worker = None
        self.child = None
        self.revision = 0
        self.converter = converter
        self.job = {"phase": "idle", "built": 0, "skipped": 0, "failed": 0, "total": 0,
                    "current": None, "detail": "", "errors": []}

    def observe(self, archive, sources):
        self.archive = archive, sources

    def progress(self):
        with self.lock:
            return dict(self.job, errors=self.job["errors"].copy(), revision=self.revision)

    def update(self, **fields):
        with self.lock:
            self.job.update(fields)

    def error(self, detail):
        with self.lock:
            if len(self.job["errors"]) < 20:
                self.job["errors"].append(str(detail))

    def supports(self, target):
        if self.converter is not None:
            return True
        return image_tools_available() if target.kaguya else locate_builder() is not None

    def installed(self, target, pilots):
        if is_cache(self.root / target.path):
            return target.path
        product = target.product
        if target.kaguya and product.id in pilots:
            return Path(PILOT)
        if product.layer == "wac-152":
            combined = Path(target.path.name.replace("-152-installed.tiles", "-304-installed.tiles"))
            if is_cache(self.root / combined):
                return combined
            if product.id == "P900N0000":
                for name in ("wac-emp-north-152-installed.tiles", "wac-emp-north-152.tiles"):
                    if is_cache(self.root / name):
                        return Path(name)
        return None

    def sources_for(self, target, index):
        return [find_original(index, key, source) for key, source in target.required]

    def inventory(self):
        archive, sources = self.archive
        pilots = native_pilot_products(self.root)
        layers = {}
        image_tools = self.converter is not None or image_tools_available()
        native_tools = self.converter is not None or locate_builder() is not None
        for key, target in self.targets.items():
            product = target.product
            layer = layers.setdefault(product.layer, {"id": product.layer, "name": LAYERS[product.layer][0],
                "products": [], "cached": 0, "archived": 0, "ready": 0})
            found = self.sources_for(target, sources)
            archived = all(path for path, (owner, _) in zip(found, target.required) if owner == key)
            cache = self.installed(target, pilots)
            conflict = not cache and (self.root / target.path).exists()
            ready = not cache and not conflict and all(found)
            status = "cached" if cache else "conflict" if conflict else "ready" if ready else "needs-source" if archived else "missing"
            layer["cached"] += bool(cache)
            layer["archived"] += archived
            layer["ready"] += ready
            layer["products"].append({"id": key, "name": product.name, "bounds": product.bounds, "status": status,
                "archived": archived, "path": (cache or target.path).as_posix(), "shared": bool(cache and cache != target.path)})
        return {"archivePath": str(archive), "cachePath": str(self.root), "layers": list(layers.values()),
                "imageTools": image_tools, "nativeTools": native_tools, "progress": self.progress()}

    def start(self, archive, layer, product_id, reserve):
        if layer is not None and (not isinstance(layer, str) or not any(
                item.product.layer == layer for item in self.targets.values())):
            raise ValueError("Choose a supported cache catalogue.")
        if product_id is not None and (not isinstance(product_id, str) or product_id not in self.targets or layer):
            raise ValueError("Choose a supported Atlas cache product.")
        current, index = self.archive
        if str(current) != archive:
            raise Busy("The archive folder changed. Refresh cache coverage before building.")
        with self.lock:
            if self.job["phase"] in ACTIVE:
                raise Busy("An Atlas cache build is already running.")
            if self.closing.is_set():
                raise Busy("The Atlas cache builder is closing.")
            pilots = native_pilot_products(self.root)
            todo = []
            unavailable = False
            for key, target in self.targets.items():
                if (product_id and product_id != key) or (layer and target.product.layer != layer):
                    continue
                if self.installed(target, pilots) or (self.root / target.path).exists():
                    continue
                originals = self.sources_for(target, index)
                if all(originals):
                    if self.supports(target):
                        todo.append((target, originals))
                    else:
                        unavailable = True
            if not todo:
                raise ValueError("Install the packaged cache builders to use these originals." if unavailable else
                                 "There are no ready missing caches in this selection.")
            # Build the combined WAC sector before trying to build a standalone 152 ppd cache.
            order = {"nasa-2025": 0, "wac-304": 1, "wac-152": 2, KAGUYA_LAYER: 4}
            todo.sort(key=lambda row: order.get(row[0].product.layer, 3))
            self.stop.clear()
            self.job = {"phase": "building", "built": 0, "skipped": 0, "failed": 0, "total": len(todo),
                        "current": None, "detail": "Starting the cache build", "errors": [], "sourceArchive": archive}
            if unavailable:
                self.job["errors"].append("Some ready products need a cache builder that is unavailable.")
            self.worker = Thread(target=self.run, args=(todo, reserve), daemon=True, name="atlas-cache-build")
            self.worker.start()

    def pause(self):
        with self.lock:
            if self.job["phase"] == "building":
                self.stop.set()
                self.job.update(phase="pausing", detail="Pausing after the current cache")

    def run(self, todo, reserve):
        built = skipped = failed = 0
        brightness = False
        try:
            self.root.mkdir(parents=True, exist_ok=True)
            with archive_lock(self.root, "atlas-cache"):
                pilots = native_pilot_products(self.root)
                for target, originals in todo:
                    if self.stop.is_set():
                        break
                    item = target.product
                    self.update(current={"id": item.key, "name": item.name, "layer": LAYERS[item.layer][0]},
                                detail="Checking sources and storage")
                    try:
                        if self.installed(target, pilots):
                            skipped += 1
                        else:
                            if shutil.disk_usage(self.root).free < target.space + reserve:
                                self.error("There is insufficient cache drive space above the free space reserve.")
                                self.stop.set()
                                break
                            self.build(target, originals)
                            built += 1
                            brightness |= item.layer == "nasa-2025" or item.layer.startswith("wac-") or target.kaguya
                    except (OSError, ValueError) as error:
                        failed += 1
                        self.error(f"{item.name} · {error}")
                    with self.lock:
                        self.job.update(built=built, skipped=skipped, failed=failed)
                        self.revision += 1
                overlays = (self.root / PILOT).is_file() or any((self.root / "kaguya-native").glob("*.tiles")) or any(
                    self.root.glob("wac-emp-*.tiles"))
                if brightness and overlays and not self.closing.is_set() and (self.root / REFERENCE).is_file():
                    self.calibrate()
            phase = "paused" if self.stop.is_set() else "complete" if not failed else "failed"
            self.update(phase=phase, current=None, detail="")
        except Busy:
            self.error("Another Atlas cache build is already running in this cache folder.")
            self.update(phase="failed", current=None, detail="")
        except (OSError, ValueError) as error:
            self.error(error)
            self.update(phase="failed", current=None, detail="")

    def report(self, detail):
        with self.lock:
            if self.job["phase"] != "pausing":
                self.job["detail"] = detail

    def run_process(self, commands, data=None):
        with subprocess.Popen(commands, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, encoding="utf-8", errors="replace", env={**os.environ, "PYTHONUTF8": "1"},
                              creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)) as child:
            with self.lock:
                self.child = child
                if self.closing.is_set():
                    child.terminate()
            try:
                if data:
                    child.stdin.write(json.dumps(data, ensure_ascii=True) + "\n")
                child.stdin.close()
                detail = ""
                for line in child.stdout:
                    if text := line.strip():
                        detail = text
                        self.report(text[:400])
                if child.wait():
                    raise ValueError((detail or "The cache builder stopped.")[:400])
            finally:
                with self.lock:
                    self.child = None

    def build(self, target, originals):
        destination = self.root / target.path
        destination.parent.mkdir(parents=True, exist_ok=True)
        with TemporaryDirectory(prefix=".atlas-build-", dir=self.root) as folder:
            staged = Path(folder) / destination.name
            if self.converter:
                self.converter(target, staged, originals)
            elif target.kaguya:
                self.run_process([sys.executable, "-B", str(TOOLS / "prepare-kaguya-copernicus.py"),
                                  "--image", str(originals[0]), "--out", str(staged)])
            else:
                self.run_process([str(locate_builder())], {"Name": target.path.name, "Staging": str(staged),
                                                          "Originals": [str(path) for path in originals]})
            if not is_cache(staged):
                raise ValueError("The converter did not produce a readable Atlas cache.")
            self.report("Installing the verified cache")
            # Publish without replacing a cache installed by another Atlas session.
            if os.name == "nt":
                staged.rename(destination)
            else:
                os.link(staged, destination)

    def calibrate(self):
        self.update(current=None, detail="Updating brightness calibration to NASA 27K")
        if not image_tools_available():
            self.error("Brightness calibration needs NumPy and Pillow. The generated imagery caches are installed.")
        else:
            try:
                self.run_process([sys.executable, "-B", str(TOOLS / "prepare-lunar-photometry.py"),
                                  "--cache", str(self.root)])
            except (OSError, ValueError) as error:
                self.error(f"Brightness calibration · {error}")

    def close(self):
        self.closing.set()
        self.pause()
        with self.lock:
            if self.child is not None and self.child.poll() is None:
                self.child.terminate()
        if self.worker is not None:
            self.worker.join(timeout=5)
