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
from statistics import fmean
from tempfile import NamedTemporaryFile

FORMAT = 1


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
    return [load_run(path) for path in sorted((history / "runs").glob("*/benchmark.json"))]


@contextmanager
def report_lock(history):
    history.mkdir(parents=True, exist_ok=True)
    with (history / ".report.lock").open("a+b") as stream:
        if os.name == "nt":
            import msvcrt
            stream.seek(0)
            msvcrt.locking(stream.fileno(), msvcrt.LK_LOCK, 1)
        else:
            import fcntl
            fcntl.flock(stream, fcntl.LOCK_EX)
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
