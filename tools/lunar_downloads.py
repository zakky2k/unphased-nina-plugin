# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Manage archive download jobs independently of the browser session."""

from collections import defaultdict, deque
from contextlib import ExitStack, contextmanager
from dataclasses import dataclass, field
from http.client import HTTPException
import os
import subprocess
from threading import Event, Lock, Thread
import time
from urllib.error import HTTPError

from lunar_archive import LAYERS
from lunar_download_catalog import GLOBAL_REGION, KAGUYA_LAYER, REGIONS, download_catalog
from lunar_transfer import (Busy, Stopped, archive_destination, archive_lock, atomic_json, check_stop,
                            completed, download_product, read_json, state_folder)

ACTIVE = {"scanning", "running", "stopping"}
GB = 1_000_000_000


def default_preferences():
    return {"regions": [{"id": region, "enabled": True} for region in REGIONS], "reserveGB": 0}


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
    return {"regions": [{"id": item["id"], "enabled": item["enabled"]} for item in order], "reserveGB": reserve}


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
    phase: str = "scanning"
    detail: str = "Checking archived products…"
    complete: set = field(default_factory=set)
    unavailable: set = field(default_factory=set)
    current: dict | None = None
    region: str | None = None
    stop: Event = field(default_factory=Event)
    thread: Thread | None = None


class Downloads:
    def __init__(self, settings, catalog=None, transfer=download_product, probe=legacy_downloads):
        self.settings = settings
        self.catalog = catalog if catalog is not None else download_catalog()
        self.transfer = transfer
        self.probe = probe
        self.lock = Lock()
        self.probe_lock = Lock()
        self.external = set()
        self.probed_at = -10
        self.jobs = {}
        self.reserved = defaultdict(int)
        self.revision = 0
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

    def get_state(self, archive):
        external = self.external_layers()
        with self.lock:
            enabled = {item["id"] for item in self.preferences["regions"] if item["enabled"]} | {GLOBAL_REGION}
            layers = []
            for layer, products in self.catalog.items():
                selected = [item for item in products if item.region in enabled]
                job = self.jobs.get(layer)
                if job and job.roots[0] != archive and job.phase not in ACTIVE:
                    job = None
                if job:
                    complete = sum(item.id in job.complete for item in selected)
                    unavailable = sum(item.id in job.unavailable for item in selected)
                    phase = job.phase
                    detail = job.detail
                    if phase == "complete" and complete + unavailable < len(selected):
                        phase, detail = "paused", "More products are enabled. Resume to add them."
                else:
                    checkpoint = read_json(marker(archive, layer), {}) if archive.is_dir() else {}
                    phase = "paused" if isinstance(checkpoint, dict) and checkpoint else "idle"
                    detail, complete, unavailable = "", None, None
                if layer in external and phase not in ACTIVE:
                    phase, detail = "external", "A PowerShell transfer is using this layer."
                layers.append({"id": layer, "name": LAYERS.get(layer, (layer,))[0], "phase": phase, "detail": detail,
                               "total": len(selected), "bytes": sum(item.bytes for item in selected),
                               "completed": complete, "unavailable": unavailable,
                               "archivePath": str(job.roots[0]) if job else str(archive),
                               "current": job.current if job else None, "region": job.region if job else None})
            return {"preferences": self.preferences, "regions": REGIONS, "layers": layers, "revision": self.revision}

    def action(self, layer, action, archive, overflow=()):
        if layer not in self.catalog or not isinstance(action, str) or action not in {"start", "resume", "stop"}:
            raise ValueError("Choose a downloadable layer and Start, Stop, or Resume.")
        external = self.external_layers(refresh=True) if action != "stop" else set()
        with self.lock:
            active = self.jobs.get(layer)
            if action == "stop":
                if active and active.phase in ACTIVE:
                    active.stop.set()
                    active.phase, active.detail = "stopping", "Saving the current partial file…"
                return
            if layer in external:
                raise Busy("This layer is currently downloading in PowerShell. Resume here after that batch stops.")
            if active and active.phase in ACTIVE:
                raise Busy("This layer already has an active download.")
            roots = tuple(dict.fromkeys((archive, *overflow)))
            job = Job(roots)
            self.jobs[layer] = job
            job.thread = Thread(target=self.run, args=(layer, job), daemon=True, name=f"download-{layer}")
            job.thread.start()

    def checkpoint(self, layer, job):
        atomic_json(marker(job.roots[0], layer), {"unavailable": sorted(job.unavailable)})

    def scan(self, layer, job):
        path = marker(job.roots[0], layer)
        old = read_json(path, {})
        unavailable = old.get("unavailable", []) if isinstance(old, dict) else []
        missing = {item for item in unavailable if isinstance(item, str)} if isinstance(unavailable, list) else set()
        queues = defaultdict(deque)
        done = set()
        for item in sorted(self.catalog[layer], key=lambda value: (-value.priority, value.id)):
            check_stop(job.stop)
            if any(completed(item, root) for root in job.roots):
                done.add(item.id)
            elif item.id not in missing:
                queues[item.region].append(item)
        with self.lock:
            job.complete, job.unavailable = done, missing - done
        self.checkpoint(layer, job)
        return queues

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
        try:
            with ExitStack() as locks:
                for root in sorted(job.roots, key=str):
                    locks.enter_context(archive_lock(root, layer))
                queues = self.scan(layer, job)
                phase, detail = self.run_queue(layer, job, queues)
        except Stopped:
            pass
        except (OSError, ValueError, HTTPException) as error:
            phase, detail = "paused", str(error)
        finally:
            with self.lock:
                job.phase, job.detail, job.current, job.region = phase, detail, None, None

    def run_queue(self, layer, job, queues):
        while True:
            with self.lock:
                check_stop(job.stop)
                order = [GLOBAL_REGION] + [item["id"] for item in self.preferences["regions"] if item["enabled"]]
                product = next((queues[region].popleft() for region in order if queues[region]), None)
                if product is None:
                    if any(queues.values()):
                        return "paused", "Remaining products are in disabled regions. Enable a region and resume."
                    return "complete", "Selected downloads finished."
                job.phase, job.region, job.detail = "running", product.region, product.id
                job.current = None

            def progress(name, size, total, note):
                with self.lock:
                    job.current = {"file": name, "bytes": size, "total": total, "note": note}

            try:
                with self.destination(product, job.roots) as root:
                    self.transfer(product, root, job.stop, progress)
            except HTTPError as error:
                error.close()
                if layer != KAGUYA_LAYER or error.code != 404:
                    raise
                with self.lock:
                    job.unavailable.add(product.id)
                self.checkpoint(layer, job)
            else:
                with self.lock:
                    job.complete.add(product.id)
                    self.revision += 1

    def close(self):
        with self.lock:
            active = [job for job in self.jobs.values() if job.phase in ACTIVE]
            for job in active:
                job.stop.set()
        for job in active:
            job.thread.join(timeout=16)
