# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Manage archive download jobs independently of the browser session."""

from collections import defaultdict
from contextlib import ExitStack, contextmanager
from dataclasses import dataclass, field
from http.client import HTTPException
import os
import subprocess
from threading import Event, Lock, Thread
import time
from urllib.error import HTTPError

from lunar_archive import CACHE_LOCATION, LAYERS
from lunar_download_catalog import (CUSTOM_LAYER, EARTH_FACING_LONGITUDES, GLOBAL_REGION, KAGUYA_LAYER,
                                    POLAR_BAND_MIN_LATITUDE, REGIONS, download_catalog, on_earth_facing_side)
from lunar_preview import COPERNICUS_BOUNDS, COPERNICUS_LAYER
from lunar_transfer import (Busy, Stopped, archive_destination, archive_lock, atomic_json, check_stop,
                            completed, download_product, read_json, state_folder)

ACTIVE = {"scanning", "running", "stopping"}
QUEUED = ACTIVE | {"paused"}
DIRECT_QUEUES = {CUSTOM_LAYER, COPERNICUS_LAYER}
QUEUE_PAGE_SIZE = 8
GB = 1_000_000_000


def default_preferences():
    return {"regions": [{"id": region, "enabled": True} for region in REGIONS],
            "reserveGB": 0, "polarSide": "all"}


def validate_preferences(value):
    if not isinstance(value, dict):
        raise ValueError("Send the region order and free space reserve.")
    order, reserve = value.get("regions"), value.get("reserveGB")
    if (not isinstance(order, list) or len(order) != len(REGIONS)
            or any(not isinstance(item, dict) or not isinstance(item.get("id"), str) or item["id"] not in REGIONS
                   or type(item.get("enabled")) is not bool for item in order)
            or len({item["id"] for item in order}) != len(REGIONS)):
        raise ValueError("List each download region once and choose which regions to enable.")
    if type(reserve) is not int or not 0 <= reserve <= 10000:
        raise ValueError("Enter a whole number between 0 and 10,000 GB for the free space reserve.")
    polar_side = value.get("polarSide", "all")
    if polar_side not in ("all", "earth-facing"):
        raise ValueError("Choose both polar caps or their Earth-facing side.")
    return {"regions": [{"id": item["id"], "enabled": item["enabled"]} for item in order],
            "reserveGB": reserve, "polarSide": polar_side}


def legacy_downloads(exclude=0):
    if os.name != "nt":
        return set()
    # A downloader launched before the dashboard was installed does not hold its archive lock.
    script = r"""
    Get-CimInstance Win32_Process -Filter "Name='pwsh.exe' OR Name='powershell.exe' OR Name='curl.exe'" |
        Where-Object { $_.ProcessId -ne $PID -and $_.ProcessId -ne EXCLUDE } | ForEach-Object {
            if ($_.CommandLine -match '(Get-KaguyaSources\.ps1|sln-l-tc-5-ortho-map-v2\.0)' -and
                $_.CommandLine -notmatch '(-ListOnly|-CheckOnly)\b') { 'kaguya-source' }
            if ($_.CommandLine -match '(Get-WacEmpSources\.ps1|WAC_EMP_[0-9]+NM_)' -and
                $_.CommandLine -notmatch '(-ListOnly|-CheckOnly|-LayoutOnly)\b') { 'wac-152'; 'wac-304' }
        }
    """.replace("EXCLUDE", str(int(exclude)))
    try:
        result = subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script],
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, timeout=5,
                                creationflags=subprocess.CREATE_NO_WINDOW, check=True)
        return set(result.stdout.split())
    except (OSError, subprocess.SubprocessError):
        return set()


def marker(root, layer):
    return state_folder(root, layer) / f"{layer}.json"


@dataclass
class Job:
    roots: tuple
    products: list
    source_layers: set
    source_roots: tuple
    phase: str = "scanning"
    detail: str = "Checking archived products…"
    unavailable: set = field(default_factory=set)
    order: list = field(default_factory=list)
    current: dict | None = None
    current_product: str | None = None
    region: str | None = None
    stop: Event = field(default_factory=Event)
    clear_requested: bool = False
    thread: Thread | None = None


class Downloads:
    def __init__(self, settings, catalog=None, transfer=download_product, probe=legacy_downloads):
        self.settings = settings
        self.catalog = catalog if catalog is not None else download_catalog()
        self.products = {item.key: item for products in self.catalog.values() for item in products}
        self.selection_file = settings.with_name("lunar-archive-custom.json")
        self.transfer = transfer
        self.probe = probe
        self.lock = Lock()
        self.probe_lock = Lock()
        self.external = set()
        self.probed_at = -10
        self.jobs = {}
        self.archived = defaultdict(set)
        self.saved_sizes = defaultdict(dict)
        self.reserved = defaultdict(int)
        self.revision = 0
        self.order_revision = 0
        try:
            self.preferences = validate_preferences(read_json(settings, default_preferences()))
        except ValueError:
            self.preferences = default_preferences()

    def external_layers(self, refresh=False):
        with self.probe_lock:
            if refresh or time.monotonic() - self.probed_at >= 10:
                self.external = self.probe()
                self.probed_at = time.monotonic()
            return self.external

    def update_preferences(self, value):
        settings = validate_preferences(value)
        with self.lock:
            atomic_json(self.settings, settings)
            self.preferences = settings

    def archived_keys(self, archive):
        with self.lock:
            return self.archived[archive].copy()

    def record_inventory(self, archive, layers, before):
        saved = {}
        for layer in layers:
            for entry in layer["products"]:
                product = self.products.get(entry["id"])
                if product is None:
                    continue
                originals = {file["name"].lower(): file["bytes"] for file in entry["files"]
                             if not file["cache"] and file["location"] != CACHE_LOCATION}
                if product.layer.startswith("wac-") or product.layer == COPERNICUS_LAYER:
                    downloaded = all(file.path.name.lower() in originals for file in product.files)
                else:
                    downloaded = bool(originals)
                entry["downloaded"] = downloaded
                if downloaded:
                    size = sum(originals.get(file.path.name.lower(), 0) for file in product.files)
                    saved[product.key] = size or sum(originals.values())
        with self.lock:
            # Keep transfers that finished while the filesystem scan was in progress.
            self.archived[archive] = saved.keys() | (self.archived[archive] - before)
            self.saved_sizes[archive] = saved

    def read_selections(self):
        previous = read_json(self.selection_file, {})
        return {
            path: list(dict.fromkeys(key for key in keys if isinstance(key, str) and key in self.products))
            for path, keys in previous.items() if isinstance(keys, list)
        } if isinstance(previous, dict) else {}

    def update_selection(self, archive, key, selected, band_south=None, band_side="all", ids=None):
        if type(selected) is not bool:
            raise ValueError("Choose a published tile and whether to include it in custom downloads.")
        if band_side not in ("all", "earth-facing") or (band_south is None and band_side != "all"):
            raise ValueError("Choose the full polar ring or its Earth-facing side.")
        if band_south is not None:
            if (key is not None or ids is not None or type(band_south) is not int or band_south % 3
                    or not (-90 <= band_south <= -POLAR_BAND_MIN_LATITUDE - 3
                            or POLAR_BAND_MIN_LATITUDE <= band_south <= 87)):
                raise ValueError(f"Choose a 3-degree Kaguya latitude band between {POLAR_BAND_MIN_LATITUDE} and 90 degrees.")
            west, east = EARTH_FACING_LONGITUDES if band_side == "earth-facing" else (-180, 180)
            targets = [item.key for item in self.catalog.get(KAGUYA_LAYER, ())
                       if item.bounds[1] == band_south and item.bounds[3] == band_south + 3
                       and west <= item.bounds[0] and item.bounds[2] <= east]
        elif ids is not None:
            if (key is not None or not isinstance(ids, list) or not 0 < len(ids) <= len(self.products)
                    or any(not isinstance(item, str) or item not in self.products for item in ids)):
                raise ValueError("Choose published tiles to include in custom downloads.")
            targets = ids
        elif isinstance(key, str) and key in self.products:
            targets = [key]
        else:
            raise ValueError("Choose a published tile to include in custom downloads.")
        with self.lock, archive_lock(self.settings.parent, "custom-selections"):
            job = self.jobs.get(CUSTOM_LAYER)
            if job and job.phase in ACTIVE:
                raise Busy("Stop custom downloads before changing the selection.")
            path = str(archive)
            selections = self.read_selections()
            keys = selections.get(path, [])
            if selected:
                blocked = self.blocked_products(read_json(marker(archive, CUSTOM_LAYER), {}))
                additions = [target for target in targets if target not in self.archived[archive] and target not in blocked]
                selection = list(dict.fromkeys([*keys, *additions]))
            else:
                dismissed = set(targets)
                selection = [item for item in keys if item not in dismissed]
            if selection == keys:
                return
            selections[path] = selection
            atomic_json(self.selection_file, selections)

    def footprints(self):
        def footprint(item, layer):
            bounds = item.bounds
            if layer == COPERNICUS_LAYER:
                west, south, east, north = COPERNICUS_BOUNDS
                bounds = (max(west, bounds[0]), max(south, bounds[1]), min(east, bounds[2]), min(north, bounds[3]))
            return {"id": item.key, "name": item.name, "bounds": bounds, "sourceLayer": item.layer,
                    "region": item.region,
                    "originals": item.original_count}

        return [
            {"id": layer, "name": LAYERS.get(layer, (layer,))[0],
             "color": LAYERS.get(layer, ("", "#478de4"))[1],
             "products": [footprint(item, layer) for item in products]}
            for layer, products in self.catalog.items()
        ]

    @staticmethod
    def checkpoint_key(layer, product):
        return product.key if layer in DIRECT_QUEUES else product.id

    def region_order(self):
        return [GLOBAL_REGION, *(item["id"] for item in self.preferences["regions"] if item["enabled"])]

    def in_region_scope(self, product, enabled):
        return product.region in enabled and (product.region != "polar"
               or self.preferences["polarSide"] == "all" or on_earth_facing_side(product))

    def ordered_products(self, layer, products, manual):
        if layer in DIRECT_QUEUES:
            ordered = list(products)
        else:
            ranks = {region: rank for rank, region in enumerate(self.region_order())}
            ordered = sorted((item for item in products if self.in_region_scope(item, ranks)),
                             key=lambda item: (ranks[item.region], -item.priority, item.id))
        if manual:
            pending = {item.key: item for item in ordered}
            ordered = [pending.pop(key) for key in manual if key in pending] + list(pending.values())
        return ordered

    def queue_status(self, layer, archive):
        job = self.jobs.get(layer)
        if job and job.roots[0] == archive:
            return job, job.phase, job.unavailable, False, job.order
        checkpoint = read_json(marker(archive, layer), {}) if archive.is_dir() else {}
        cleared = isinstance(checkpoint, dict) and checkpoint.get("queued") is False
        phase = "paused" if isinstance(checkpoint, dict) and checkpoint and not cleared else "idle"
        return None, phase, self.blocked_products(checkpoint), cleared, self.stored_order(checkpoint)

    def queue_products(self, layer, archive):
        if layer == CUSTOM_LAYER:
            return [self.products[key] for key in self.read_selections().get(str(archive), ())]
        return self.catalog[layer]

    def waiting_products(self, layer, archive, products, phase, blocked, current, order):
        if layer != CUSTOM_LAYER and phase not in QUEUED and phase != "complete":
            return []
        saved = self.archived[archive]
        pending = (item for item in products if item.key != current and item.key not in saved
                   and self.checkpoint_key(layer, item) not in blocked)
        return self.ordered_products(layer, pending, order)

    @staticmethod
    def queue_item(product, status, position=None):
        tile = {"id": product.key, "name": product.name, "bounds": product.bounds, "status": status}
        if position is not None:
            tile["position"] = position
        return tile

    def get_queue(self, archive, layer, offset=0, size=QUEUE_PAGE_SIZE, view="all"):
        if layer not in self.catalog and layer != CUSTOM_LAYER:
            raise ValueError("Choose a downloadable layer.")
        if view not in ("all", "queued", "downloaded") or not 5 <= size <= 20 or offset < 0:
            raise ValueError("Choose a queue filter and page size from 5 to 20.")
        with self.lock:
            job, phase, blocked, _, order = self.queue_status(layer, archive)
            current = job.current_product if job and phase in ACTIVE else None
            products = self.queue_products(layer, archive)
            entries = []
            if view != "downloaded":
                waiting = self.waiting_products(layer, archive, products, phase, blocked, current, order)
                status = "Queued" if phase in QUEUED or phase == "complete" else "Chosen"
                entries.extend((item, status, position) for position, item in enumerate(waiting, 1))
            if view != "queued":
                saved = self.archived[archive]
                entries.extend((item, "Downloaded") for item in products if item.key in saved and item.key != current)
                if view == "all" and layer == CUSTOM_LAYER:
                    entries.extend((item, "Unavailable") for item in products if item.key not in saved
                                   and item.key != current and item.key in blocked)
            total = len(entries)
            offset = min(offset, max(0, (total - 1) // size) * size)
            return {"archivePath": str(archive), "offset": offset, "total": total, "pageSize": size,
                    "items": [self.queue_item(*entry) for entry in entries[offset:offset + size]]}

    def queue_orders(self, archive):
        with self.lock:
            queues = {}
            for layer in (CUSTOM_LAYER, *self.catalog):
                job, phase, blocked, _, order = self.queue_status(layer, archive)
                current = job.current_product if job and phase in ACTIVE else None
                products = self.queue_products(layer, archive)
                waiting = self.waiting_products(layer, archive, products, phase, blocked, current, order)
                if waiting:
                    queues[layer] = [item.key for item in waiting]
            return {"archivePath": str(archive), "queues": queues}

    def reorder(self, layer, archive, ids, placement, anchor):
        if layer not in self.catalog and layer != CUSTOM_LAYER:
            raise ValueError("Choose a downloadable layer.")
        if (placement not in ("before", "after", "up", "down") or not isinstance(ids, list)
                or not 0 < len(ids) <= len(self.products)
                or any(not isinstance(key, str) or key not in self.products for key in ids)
                or (placement in ("before", "after") and (not isinstance(anchor, str) or anchor in ids))):
            raise ValueError("Choose waiting tiles and where to move them.")
        with self.lock:
            job, phase, blocked, _, manual = self.queue_status(layer, archive)
            if phase in ("scanning", "stopping"):
                raise Busy("Wait for the queue to finish scanning or stopping before reordering it.")
            current = job.current_product if job and phase in ACTIVE else None
            products = self.queue_products(layer, archive)
            waiting = self.waiting_products(layer, archive, products, phase, blocked, current, manual)
            order = [item.key for item in waiting]
            moving = set(ids)
            if not moving.issubset(order) or placement in ("before", "after") and anchor not in order:
                raise Busy("The waiting tiles changed. Select them again before moving them.")

            rest = [key for key in order if key not in moving]
            block = [key for key in order if key in moving]
            if placement in ("before", "after"):
                insert = rest.index(anchor) + (placement == "after")
            elif placement == "up":
                insert = max(0, order.index(block[0]) - 1)
            else:
                insert = min(len(rest), order.index(block[-1]) + 2 - len(block))
            reordered = rest[:insert] + block + rest[insert:]
            if reordered == order:
                return
            saved_order = [current, *reordered] if current else reordered
            path = marker(archive, layer)
            data = {"queued": phase in QUEUED or phase == "complete", "unavailable": sorted(blocked),
                    "order": saved_order}
            if job and phase in ACTIVE:
                atomic_json(path, data)
            else:
                with archive_lock(archive, f"queue-{layer}"):
                    atomic_json(path, data)
            if job:
                job.order = saved_order
            self.order_revision += 1

    def get_state(self, archive):
        external = self.external_layers()
        with self.lock:
            enabled = set(self.region_order())
            saved = self.archived[archive]
            layers, chosen, queued, downloading = [], set(), set(), set()
            custom = [self.products[key] for key in self.read_selections().get(str(archive), ())]
            for layer, products in (*self.catalog.items(), (CUSTOM_LAYER, custom)):
                selected = products if layer in DIRECT_QUEUES else [
                    item for item in products if self.in_region_scope(item, enabled)]
                running = self.jobs.get(layer)
                job, phase, blocked, cleared, _ = self.queue_status(layer, archive)
                detail = job.detail if job else ""
                tile_keys = {item.key for item in products}
                selected_keys = {item.key for item in selected}
                downloaded = len(tile_keys & saved)
                unavailable = ({item.key for item in products if self.checkpoint_key(layer, item) in blocked}
                               if layer != CUSTOM_LAYER
                               else blocked & self.products.keys()) - saved
                remaining = selected_keys - saved - unavailable
                current = job.current_product if job and job.phase in ACTIVE else None
                transferring = current is not None and current not in saved and current not in unavailable
                if transferring:
                    downloading.add(current)
                waiting = remaining - {current}
                if phase not in ACTIVE:
                    all_saved = bool(products) and downloaded == len(products)
                    if all_saved or (not remaining and selected_keys and not job):
                        phase, detail = "complete", ""
                    elif remaining and phase == "complete":
                        phase, detail = "paused", "More products are selected. Resume to add them."
                if cleared and layer != CUSTOM_LAYER:
                    waiting.clear()
                waiting_is_queued = phase in QUEUED
                (queued if waiting_is_queued else chosen).update(waiting)
                queue_count = len(waiting) + int(transferring) if waiting_is_queued else 0
                if layer == CUSTOM_LAYER:
                    queue_count = len(products)
                bytes_remaining = sum(self.products[key].bytes for key in remaining)
                bytes_saved = 0
                if layer == CUSTOM_LAYER:
                    sizes = self.saved_sizes[archive]
                    bytes_saved = sum(sizes.get(key, self.products[key].bytes) for key in tile_keys & saved)
                    if transferring and job.current:
                        bytes_saved += job.current["bytes"]
                        bytes_remaining = max(0, bytes_remaining - job.current["bytes"])
                own_counts = None
                if layer in DIRECT_QUEUES:
                    own_counts = (0, len(waiting), int(transferring)) if waiting_is_queued else (
                        len(waiting), 0, int(transferring))
                other_archive = running and running is not job and running.phase in ACTIVE
                if other_archive:
                    job, phase, detail = running, running.phase, running.detail
                clearable = not other_archive and (phase in QUEUED or
                    (bool(products) if layer == CUSTOM_LAYER else bool(waiting) and not cleared))
                if cleared and layer != CUSTOM_LAYER and remaining:
                    detail = "Queue cleared. Use Start to add eligible downloads."
                if phase not in ACTIVE and (layer in external or layer in DIRECT_QUEUES
                                            and any(item.key in remaining and item.layer in external for item in selected)):
                    phase, detail = "external", "A PowerShell transfer is using this layer."
                name = "Custom downloads" if layer == CUSTOM_LAYER else LAYERS.get(layer, (layer,))[0]
                layers.append((tile_keys, own_counts, {"id": layer, "name": name, "phase": phase, "detail": detail,
                                         "catalogTotal": len(products), "downloaded": downloaded,
                                         "total": len(selected), "remaining": len(remaining),
                                         "queueCount": queue_count,
                                         "viewCount": queue_count + (downloaded if layer != CUSTOM_LAYER else 0),
                                         "bytes": bytes_remaining, "downloadedBytes": bytes_saved,
                                         "clearable": clearable, "clearing": bool(job and job.clear_requested),
                                         "completed": len(selected_keys & saved),
                                         "unavailableKeys": sorted(unavailable),
                                         "archivePath": str(job.roots[0]) if job else str(archive),
                                         "currentProduct": job.current_product if job else None,
                                         "currentTile": self.queue_item(self.products[job.current_product], "Downloading")
                                                        if job and job.current_product else None,
                                         "current": job.current if job else None, "region": job.region if job else None}))
            queued -= downloading
            chosen -= queued | downloading
            pending = chosen | queued | downloading
            for tile_keys, own_counts, layer in layers:
                counts = own_counts if own_counts is not None else (len(tile_keys & chosen), len(tile_keys & queued),
                                                                  len(tile_keys & downloading))
                layer.update(chosen=counts[0], queued=counts[1], downloading=counts[2],
                             unavailable=sum(key in tile_keys and key not in pending for key in layer["unavailableKeys"]))
            return {"preferences": self.preferences, "regions": REGIONS, "layers": [layer for _, _, layer in layers],
                    "revision": self.revision, "orderRevision": self.order_revision, "polarBands": KAGUYA_LAYER in self.catalog,
                    "polarBandEarthFacing": EARTH_FACING_LONGITUDES,
                    "polarBandMinLatitude": POLAR_BAND_MIN_LATITUDE,
                    "archivePath": str(archive),
                    "selection": [{"id": item.key, "name": item.name, "layer": LAYERS.get(item.layer, (item.layer,))[0]}
                                  for item in custom]}

    def action(self, layer, action, archive, overflow=(), source_roots=()):
        if (layer not in self.catalog and layer != CUSTOM_LAYER) or action not in ("start", "resume", "stop", "clear"):
            raise ValueError("Choose a downloadable layer and Start, Stop, Resume, or Clear queue.")
        external = self.external_layers(refresh=True) if action in ("start", "resume") else set()
        with self.lock:
            active = self.jobs.get(layer)
            if action == "clear":
                if active and active.phase in ACTIVE:
                    if active.roots[0] != archive:
                        raise Busy("Open the archive with the active queue before clearing it.")
                    active.clear_requested = True
                    active.stop.set()
                    active.phase, active.detail = "stopping", "Clearing the queue and saving the partial file…"
                else:
                    with archive_lock(archive, f"queue-{layer}"):
                        self.clear_queue(layer, archive)
                return
            if action == "stop":
                if active and active.phase in ACTIVE and not active.clear_requested:
                    active.stop.set()
                    active.phase, active.detail = "stopping", "Saving the current partial file…"
                return
            products = ([self.products[key] for key in self.read_selections().get(str(archive), ())]
                        if layer == CUSTOM_LAYER else self.catalog[layer])
            if not products:
                raise ValueError("Select at least one tile on the globe.")
            source_layers = {item.layer for item in products if item.key not in self.archived[archive]}
            if source_layers & external:
                raise Busy("This layer is currently downloading in PowerShell. Resume here after that batch stops.")
            if any(job.phase in ACTIVE and (name == layer or job.source_layers & source_layers)
                   for name, job in self.jobs.items()):
                raise Busy("Stop the active download that shares this source layer before starting this queue.")
            roots = tuple(dict.fromkeys((archive, *overflow)))
            job = Job(roots, products, source_layers, tuple(dict.fromkeys((*roots, *source_roots))))
            self.jobs[layer] = job
            job.thread = Thread(target=self.run, args=(layer, job), daemon=True, name=f"download-{layer}")
            job.thread.start()

    def checkpoint(self, layer, job):
        atomic_json(marker(job.roots[0], layer), {"queued": True, "unavailable": sorted(job.unavailable),
                                                 "order": job.order})

    def clear_queue(self, layer, archive):
        path = marker(archive, layer)
        unavailable = self.blocked_products(read_json(path, {}))
        atomic_json(path, {"queued": False, "unavailable": sorted(unavailable)})
        if layer == CUSTOM_LAYER:
            with archive_lock(self.settings.parent, "custom-selections"):
                selections = self.read_selections()
                if selections.pop(str(archive), None):
                    atomic_json(self.selection_file, selections)
        if (job := self.jobs.get(layer)) and job.roots[0] == archive:
            del self.jobs[layer]

    @staticmethod
    def blocked_products(checkpoint):
        names = checkpoint.get("unavailable", []) if isinstance(checkpoint, dict) else []
        return {name for name in names if isinstance(name, str)} if isinstance(names, list) else set()

    @staticmethod
    def stored_order(checkpoint):
        order = checkpoint.get("order") if isinstance(checkpoint, dict) else None
        return list(dict.fromkeys(key for key in order if isinstance(key, str))) if isinstance(order, list) else []

    def scan(self, layer, job):
        archive = job.roots[0]
        checkpoint = read_json(marker(archive, layer), {})
        missing = self.blocked_products(checkpoint)
        archived = self.archived_keys(archive)
        pending = {}
        done, verified = set(), set()
        for item in job.products:
            check_stop(job.stop)
            key = self.checkpoint_key(layer, item)
            if item.key in archived or any(completed(item, root) for root in job.roots):
                done.add(key)
                verified.add(item.key)
            elif key not in missing:
                pending[item.key] = item
        with self.lock:
            self.archived[archive].update(verified)
            job.unavailable = missing - done
            job.order = self.stored_order(checkpoint)
            self.checkpoint(layer, job)
        return pending

    @contextmanager
    def destination(self, product, roots):
        with self.lock:
            reserve = self.preferences["reserveGB"] * GB
            root, key, needed = archive_destination(product, roots, reserve, self.reserved)
            self.reserved[key] += needed
        try:
            yield root
        finally:
            with self.lock:
                self.reserved[key] -= needed

    def run(self, layer, job):
        phase, detail = "paused", "Download stopped. Resume to continue from saved files."
        with ExitStack() as locks:
            owns_queue = False
            try:
                locks.enter_context(archive_lock(job.roots[0], f"queue-{layer}"))
                owns_queue = True
                for root in sorted(job.roots, key=str):
                    for source in sorted(job.source_layers):
                        locks.enter_context(archive_lock(root, source))
                pending = self.scan(layer, job)
                phase, detail = self.run_queue(layer, job, pending)
            except Stopped:
                pass
            except (OSError, ValueError, HTTPException) as error:
                phase, detail = "paused", str(error)
            finally:
                with self.lock:
                    if job.clear_requested and owns_queue:
                        try:
                            self.clear_queue(layer, job.roots[0])
                        except OSError as error:
                            phase, detail = "paused", f"The queue could not be cleared. {error}"
                    locks.close()
                    job.phase, job.detail, job.current, job.region = phase, detail, None, None
                    job.current_product, job.clear_requested = None, False

    def run_queue(self, layer, job, pending):
        while True:
            with self.lock:
                check_stop(job.stop)
                ordered = self.ordered_products(layer, pending.values(), job.order)
                if not ordered:
                    if pending:
                        return "paused", "Remaining products are outside the enabled coverage. Expand coverage and resume."
                    return "complete", "Selected downloads finished."
                product = ordered[0]
                del pending[product.key]
                job.phase, job.region, job.detail = "running", product.region, product.id
                job.current = None
                job.current_product = product.key

            def progress(name, size, total, note):
                with self.lock:
                    job.current = {"file": name, "bytes": size, "total": total, "note": note}

            try:
                with self.destination(product, job.roots) as root:
                    if product.layer == COPERNICUS_LAYER:
                        self.transfer(product, root, job.stop, progress, source_roots=job.source_roots)
                    else:
                        self.transfer(product, root, job.stop, progress)
            except HTTPError as error:
                error.close()
                if product.layer != KAGUYA_LAYER or error.code != 404:
                    raise
                with self.lock:
                    job.unavailable.add(self.checkpoint_key(layer, product))
                    job.current_product = job.current = None
                    self.checkpoint(layer, job)
            else:
                with self.lock:
                    self.archived[job.roots[0]].add(product.key)
                    job.current_product = job.current = None
                    self.revision += 1

    def close(self):
        with self.lock:
            active = [job for job in self.jobs.values() if job.phase in ACTIVE]
            for job in active:
                job.stop.set()
        for job in active:
            job.thread.join(timeout=16)
