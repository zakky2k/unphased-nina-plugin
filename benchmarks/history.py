# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Keep individual benchmark records and aggregate compatible measurements."""

from collections import defaultdict
from contextlib import contextmanager
from datetime import datetime
import hashlib
import json
import math
import os
from pathlib import Path
import stat
from statistics import fmean
import sys
from tempfile import NamedTemporaryFile

FORMAT = 1
MANAGED_CAPTURE = ".managed-capture"
PREVIEWS_REMOVED = ".previews-removed"
PREVIEW_CAPTURES = 2


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False)


def digest(value):
    return hashlib.sha256(canonical(value).encode("utf-8")).hexdigest()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_text(path, value):
    staged = None
    try:
        with NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False) as stream:
            staged = Path(stream.name)
            stream.write(value)
        staged.replace(path)
    finally:
        if staged is not None:
            staged.unlink(missing_ok=True)


def write_json(path, value):
    write_text(path, json.dumps(value, ensure_ascii=False, indent=2) + "\n")


def load_run(path):
    source = path / "benchmark.json" if path.is_dir() else path
    run = read_json(source)
    if not isinstance(run, dict) or run.get("format") != FORMAT or not run.get("finished"):
        raise ValueError(f"Expected a completed benchmark run in {source}.")
    try:
        machine = run["machine"]
        if not isinstance(machine["name"], str) or not machine["name"] or not isinstance(run["started"], str):
            raise ValueError("Missing machine name or start time.")
        datetime.fromisoformat(run["started"])
        datetime.fromisoformat(run["finished"])
        ids = set()
        for job in run["jobs"]:
            if not isinstance(job["id"], str) or job["id"] in ids or job["status"] not in ("passed", "skipped", "failed"):
                raise ValueError("Invalid or duplicated workload.")
            ids.add(job["id"])
            if job["status"] != "passed":
                continue
            names = set()
            for metric in job["metrics"]:
                key = metric["name"], metric["unit"]
                if key in names or not math.isfinite(metric["median"]) or metric["median"] < 0 or not metric.get("samples"):
                    raise ValueError("Invalid or duplicated workload measurement.")
                names.add(key)
            if not job["inputHash"] or not names:
                raise ValueError("A passed workload needs inputs and measurements.")
    except (KeyError, TypeError, ValueError) as error:
        raise ValueError(f"Invalid benchmark in {source}. {error}") from error
    return run


def run_key(run):
    # Keep a copied manifest as the same run regardless of its path or JSON whitespace.
    return digest(run)


def run_folder(history, run):
    return history / "runs" / run_key(run)


def archive(history, run):
    path = run_folder(history, run) / "benchmark.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    if not path.is_file():
        write_json(path, run)
    return path.parent


def saved_runs(history):
    runs = []
    for path in sorted((history / "runs").glob("*/benchmark.json")):
        try:
            runs.append(load_run(path))
        except (OSError, ValueError) as error:
            print(f"Skipping unreadable history entry {path}. {error}", file=sys.stderr)
    return runs


def ordinary_directory(path):
    try:
        details = path.lstat()
    except FileNotFoundError:
        return False
    attributes = getattr(details, "st_file_attributes", 0)
    return stat.S_ISDIR(details.st_mode) and not attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT


def managed_capture(path):
    return ordinary_directory(path) and (path / MANAGED_CAPTURE).is_file()


def publish_captures(history):
    """Move completed, automatically allocated captures into their report entries."""
    history = history.resolve()
    staging, records = history / "captures", history / "runs"
    if not ordinary_directory(staging):
        return
    records.mkdir(exist_ok=True)
    if not ordinary_directory(records):
        return
    for source in staging.glob("atlas-*"):
        if not managed_capture(source) or source.resolve().parent != staging:
            continue
        try:
            run = load_run(source)
        except (OSError, ValueError):
            continue  # Preserve an unfinished capture and its logs for inspection.
        destination = run_folder(history, run)
        try:
            if destination.exists():
                # The manifest can already have been imported from another copy.
                if not ordinary_directory(destination):
                    continue
                destination /= "capture"
            if destination.resolve().parent not in (records, run_folder(history, run)):
                continue
            source.rename(destination)
        except OSError as error:
            print(f"Run files are still in {source}. Archiving will retry. {error}", file=sys.stderr)
        else:
            yield run, destination


def remove_previews(capture):
    # These are disposable images emitted by the benchmark, separate from the
    # plans, per-stage samples and test logs used to reproduce a result.
    render, globe = capture / "render", capture / "globe-motion"
    reference = globe / "cpu-shadow.png"
    if ordinary_directory(globe) and reference.is_file():
        reference.unlink()
    if ordinary_directory(render) and ordinary_directory(render / "render"):
        for folder, dirs, names in os.walk(render / "render", followlinks=False):
            folder = Path(folder)
            dirs[:] = [name for name in dirs if ordinary_directory(folder / name)]
            for name in names:
                if name.lower().endswith(".png"):
                    (folder / name).unlink()
    (capture / PREVIEWS_REMOVED).touch()


def retain_previews(history, runs):
    history = history.resolve()
    if not ordinary_directory(history / "runs"):
        return
    captures = []
    for run in sorted(runs, key=lambda run: datetime.fromisoformat(run["finished"]).timestamp(), reverse=True):
        folder = run_folder(history, run)
        if not ordinary_directory(folder):
            continue
        capture = folder if managed_capture(folder) else folder / "capture"
        if managed_capture(capture):
            captures.append(capture)
    for capture in captures[PREVIEW_CAPTURES:]:
        if (capture / PREVIEWS_REMOVED).is_file():
            continue
        try:
            remove_previews(capture)
        except OSError as error:
            print(f"Could not remove older benchmark previews in {capture}. Cleanup will retry. {error}", file=sys.stderr)


@contextmanager
def report_lock(history, *, wait=True):
    history.mkdir(parents=True, exist_ok=True)
    with (history / ".report.lock").open("a+b") as stream:
        try:
            if os.name == "nt":
                import msvcrt
                stream.seek(0)
                msvcrt.locking(stream.fileno(), msvcrt.LK_LOCK if wait else msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                flags = fcntl.LOCK_EX if wait else fcntl.LOCK_EX | fcntl.LOCK_NB
                fcntl.flock(stream, flags)
        except (BlockingIOError, PermissionError) as error:
            if not wait:
                raise RuntimeError("A benchmark is already running in this checkout.") from error
            raise
        # Closing the descriptor releases the cross-process lock on both platforms.
        yield


def conditions_key(run):
    machine = run["machine"]
    hardware = machine.get("hardware") or {}
    source = run.get("sourceHash") or machine.get("revision")
    # A missing hardware or source record cannot establish compatibility.
    if not source or not hardware.get("cpu") or not hardware.get("memoryBytes") or "gpu" not in hardware or not run.get("conditions"):
        return run_key(run)
    return digest({
        "machine": machine["name"].casefold(),
        "cpu": sorted(hardware["cpu"], key=canonical),
        "gpu": sorted(hardware["gpu"], key=canonical),
        "memoryBytes": hardware["memoryBytes"],
        "os": machine.get("os"),
        "architecture": machine.get("architecture"),
        "dotnetSdk": machine.get("dotnetSdk"),
        "dotnetRuntimes": machine.get("dotnetRuntimes"),
        "source": source,
        "profile": run.get("profile"),
        "conditions": run.get("conditions"),
    })


def workload_key(job):
    return digest({"workload": job["id"], "inputs": job["inputHash"], "execution": job.get("execution"),
                   "metrics": sorted((item["name"], item["unit"]) for item in job["metrics"])})


def ordered_runs(runs):
    return sorted({run_key(run): run for run in runs}.values(),
                  key=lambda run: datetime.fromisoformat(run["started"]).timestamp(), reverse=True)


def average_jobs(runs):
    variants = defaultdict(list)
    for run in runs:
        for job in run["jobs"]:
            if job["status"] == "passed":
                variants[workload_key(job)].append((run_key(run), job))
    results = {}
    for key, records in variants.items():
        samples = defaultdict(list)
        for _, job in records:
            for measurement in job["metrics"]:
                samples[measurement["name"], measurement["unit"]].append(measurement["median"])
        first = records[0][1]
        results[key] = {"key": key, "id": first["id"], "status": "passed", "inputHash": first["inputHash"],
                        "inputs": first.get("inputs", {}), "execution": first.get("execution"),
                        "runIds": [key for key, _ in records],
                        "metrics": [{"name": name, "unit": unit, "mean": fmean(values), "runs": len(values)}
                                    for (name, unit), values in samples.items()]}
    return results


def group_runs(runs):
    groups = defaultdict(list)
    for run in ordered_runs(runs):
        groups[conditions_key(run)].append(run)
    return [{"key": key, "machine": members[0]["machine"], "conditions": members[0].get("conditions"),
             "profile": members[0].get("profile"), "sourceHash": members[0].get("sourceHash"),
             "runIds": [run_key(run) for run in members], "workloads": list(average_jobs(members).values())}
            for key, members in groups.items()]


def anchor_jobs(anchor, runs):
    """Use the selected run to choose the condition and input variant for each workload."""
    key = conditions_key(anchor)
    variants = average_jobs([run for run in ordered_runs([anchor, *runs]) if conditions_key(run) == key])
    return {job["id"]: variants[workload_key(job)] if job["status"] == "passed" else job for job in anchor["jobs"]}
