# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Run, archive and compare Lunar Atlas benchmarks outside N.I.N.A."""

import argparse
from datetime import datetime
import hashlib
from html import escape
import json
import math
import os
from pathlib import Path
import platform
import re
import statistics
import subprocess
import sys
from tempfile import mkdtemp
import time
from urllib.parse import quote
from uuid import uuid4
from xml.etree import ElementTree

from history import (FORMAT, MANAGED_CAPTURE, RUNS_PER_CATEGORY, anchor_jobs, archive, evict_runs, group_runs,
                     load_run, ordered_runs, publish_captures, read_json, register_named_capture, report_lock,
                     retain_previews, retention_window, run_folder, run_key, saved_runs, write_json, write_text)
from kaguya_coverage import capture_coverage, coverage_panel
from presentation import (WORKLOAD_NAMES, definitions, detail, display_case, display_details, display_method,
                          display_panel, display_rows, html_table, section, write_page)

REPO = Path(__file__).resolve().parents[1]
HISTORY = REPO / "benchmarks/results"
PROJECT = REPO / "tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj"
TEST_NAMESPACE = "UnphasedNina.Tests.Features.atlas."
ACCEL = "LunarAccelerationBenchmark."
WORKLOADS = {
    "render": ("LunarRenderBenchmark.RenderLunarBenchmark", ()),
    "display-modes": ("Zakfo.Unphased.Tests.Features.planner.PlannerPanelWiringTests.BenchmarkAtlasDisplayModes",
                      ("terrain", "photo", "wac", "display-overlays")),
    "globe-motion": (ACCEL + "MeasureGlobePresentationAndCompareShadowBackend", ("terrain", "photo")),
    "globe-shadows": (ACCEL + "MeasureGlobeShadowCost", ("terrain", "photo")),
    "elevation": (ACCEL + "ProfileElevationSampling", ("terrain",)),
    "zoom-photo": (ACCEL + "MeasureSinusIridumPhotoAtIntermediateZoom", ("photo", "wac")),
    "daylight-detail": (ACCEL + "MeasureDaySideOnlyDetail", ("terrain", "photo", "wac")),
    "gpu-photo": (ACCEL + "MeasureSinusIridumGpuPhotoProjection", ("terrain", "photo", "wac")),
    "gpu-relief": ("LunarGpuViewportPrototype.CompareNativeElevationShadowRayMarch", ("terrain", "photo", "wac")),
    "gpu-residency": (ACCEL + "PhotoCacheReusesTilesAfterCrossDiskPan", ("photo", "wac")),
    "wac-build": (ACCEL + "ProfileCacheBuildAndCheckGpu", ("wac-originals",)),
}
PORTABLE = ("render", "globe-motion", "globe-shadows", "elevation")
INSTALLED = tuple(key for key in WORKLOADS if key != "wac-build")
PATTERNS = {
    "terrain": ("elevation-*.tiles", "elevation-*.zlib", "polar-*.tiles", "elevation-selected.txt", "polar-selected.txt"),
    "photo": ("color-*.tiles", "photo-selected.txt"),
    "wac": ("wac-emp-*-installed.tiles",),
    "display-overlays": ("copernicus-*-installed.tiles", "regional-photo-selected.txt", "wac-photo.enabled",
                         "photo-tone-27k.bin", "robbins-v1.gz"),
}


def default_plan(profile):
    return {
        "Scenes": [
            {"Name": "copernicus", "Instant": "2026-01-29T10:00:00Z", "Latitude": 9.62,
             "Longitude": -20.08, "Zoom": 12, "Width": 384, "Height": 256},
            {"Name": "hermite-a", "Instant": "2027-03-18T19:00:00Z", "Latitude": 87.9403,
             "Longitude": -51.0219, "Zoom": 48, "Width": 384, "Height": 256},
        ],
        "Elevation": ["bundled" if profile == "portable" else "elevation-64.tiles"],
        "Photos": ["bundled" if profile == "portable" else "color-2025-full.tiles"],
        "Caps": ["off"],
        "Policies": [{"Name": "coarse", "Fine": False, "Edges": False},
                     {"Name": "fine-edges", "Fine": True, "Edges": True}],
        "Repeats": 3,
    }


def capture(args, timeout=30):
    try:
        result = subprocess.run(args, cwd=REPO, capture_output=True, encoding="utf-8", errors="replace", check=True, timeout=timeout)
        return result.stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


def machine_info():
    query = """
    $pc = Get-CimInstance Win32_ComputerSystem
    [pscustomobject]@{
      cpu = @(Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors)
      gpu = @(Get-CimInstance Win32_VideoController | Select-Object Name, PNPDeviceID, DriverVersion,
          CurrentRefreshRate, CurrentHorizontalResolution, CurrentVerticalResolution)
      memoryBytes = $pc.TotalPhysicalMemory
    } | ConvertTo-Json -Compress -Depth 3
    """
    hardware = capture(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", query])
    packaged_revision = REPO / "benchmarks/revision.txt"
    revision = (packaged_revision.read_text(encoding="utf-8").strip() if packaged_revision.is_file()
                else capture(["git", "rev-parse", "HEAD"]))
    return {"name": platform.node(), "os": platform.platform(), "architecture": platform.machine(),
            "dotnetSdk": capture(["dotnet", "--version"]),
            "dotnetRuntimes": sorted(line.split(" [", 1)[0] for line in capture(["dotnet", "--list-runtimes"]).splitlines()),
            "hardware": json.loads(hardware) if hardware else {},
            "revision": revision,
            "workspaceChanges": [] if packaged_revision.is_file() else capture(["git", "status", "--short"]).splitlines()}


def source_hash():
    # Hash the renderer and test sources, including uncommitted edits, independent of checkout path and line endings.
    endings = {".cs", ".xaml", ".hlsl", ".csproj", ".props", ".targets", ".resx", ".json"}
    # Changes to report generation or file retention do not change the renderer.
    files = [REPO / "global.json"]
    for folder in (REPO / "src", PROJECT.parent, REPO / "build"):
        for directory, children, names in os.walk(folder):
            children[:] = [name for name in children if name not in {"bin", "obj", "TestResults"}]
            files.extend(Path(directory) / name for name in names
                         if Path(name).suffix in endings and not name.endswith("_wpftmp.csproj"))
    result = hashlib.sha256()
    for path in sorted(files):
        result.update(path.relative_to(REPO).as_posix().encode("utf-8") + b"\0")
        result.update(hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).digest())
    return result.hexdigest()


def wait_for_idle(seconds):
    if seconds is None:
        return {"status": "unchecked"}
    print(f"Waiting up to {seconds} s for a quiet CPU before measuring…", flush=True)
    script = f"""
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $quiet = 0
    $samples = @()
    while ($clock.Elapsed.TotalSeconds -lt {seconds}) {{
        $cpu = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'"
        if ($null -eq $cpu) {{ break }}
        $samples += [int]$cpu.PercentProcessorTime
        if ($cpu.PercentProcessorTime -le 10) {{ $quiet++ }} else {{ $quiet = 0 }}
        if ($quiet -ge 3) {{ break }}
        Start-Sleep -Seconds 2
    }}
    $status = if ($quiet -ge 3) {{ 'reached' }} elseif ($samples.Count) {{ 'timed-out' }} else {{ 'unavailable' }}
    [pscustomobject]@{{ status = $status; cpuPercent = $samples }} | ConvertTo-Json -Compress
    """
    result = capture(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script], timeout=seconds + 15)
    return json.loads(result) if result else {"status": "unavailable"}


def run_conditions(label, idle_seconds):
    idle = wait_for_idle(idle_seconds)
    script = """
    $defender = Get-MpComputerStatus -ErrorAction SilentlyContinue
    $scanner = Get-Process -Name MsMpEng -ErrorAction SilentlyContinue | Select-Object -First 1
    [pscustomobject]@{
      ninaRunning = [bool](Get-Process -Name NINA -ErrorAction SilentlyContinue)
      defenderRealTime = $defender.RealTimeProtectionEnabled
      defenderWorkingSetBytes = $scanner.WorkingSet64
      session = $env:SESSIONNAME -replace '#[0-9]+$', ''
    } | ConvertTo-Json -Compress
    """
    snapshot = capture(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script])
    state = json.loads(snapshot) if snapshot else {}
    plan = re.search(r"[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}", capture(["powercfg.exe", "/GETACTIVESCHEME"]), re.I)
    return ({"label": label.strip(), "idle": idle["status"], "powerPlan": plan[0].lower() if plan else None,
             "ninaRunning": state.get("ninaRunning"), "defenderRealTime": state.get("defenderRealTime"),
             "session": state.get("session")},
            {"idleCpuPercent": idle.get("cpuPercent", []), "defenderWorkingSetBytes": state.get("defenderWorkingSetBytes")})


def fresh_folder(requested, prefix, *, parent=None, separate=False):
    if requested is not None:
        parent = requested.resolve()
        parent.mkdir(parents=True, exist_ok=True)
        if not separate and not any(parent.iterdir()):
            try:
                # Claim an empty explicit destination without overwriting an overlapping launch.
                (parent / ".benchmark-output").touch(exist_ok=False)
                return parent
            except FileExistsError:
                pass
    else:
        parent = (parent or REPO / "artifacts").resolve()
        parent.mkdir(parents=True, exist_ok=True)
    return Path(mkdtemp(prefix=f"{prefix}-{datetime.now():%Y%m%d-%H%M%S}-", dir=parent))


def run_command(command, log, env=None):
    with log.open("w", encoding="utf-8") as output:
        return subprocess.run(command, cwd=REPO, env=env, stdout=output, stderr=subprocess.STDOUT).returncode


def input_files(job, roles, cache, overlays, plan, wac_archive):
    files = {f"bundled/{name}": REPO / "assets" / name for name in
             ("lroc_color_4k.jpg", "lunar-elevation-1024.zlib", "lunar-map.tsv.gz")}
    missing = []

    def need(key, path):
        if path.is_file():
            files[key] = path
        else:
            missing.append(key)

    if job == "render":
        plan = {key.lower(): value for key, value in plan.items()}
        for key in (*plan["elevation"], *plan["photos"]):
            if key != "bundled":
                need(key, cache / key)
        for key in plan["caps"]:
            if key != "off":
                for hemisphere in "ns":
                    name = f"{key}{hemisphere}.tiles"
                    need(name, cache / name)
        for key in plan.get("overlays") or []:
            for suffix in (".tiles", ".json"):
                need(key + suffix, overlays / (key + suffix))
        for key in plan.get("wacsectors") or []:
            candidate = overlays / (key + ".tiles")
            need(key, candidate if candidate.is_file() else overlays / (key + "-installed.tiles"))
    if job == "display-modes":
        files["benchmark/LunarDisplayModeBenchmark.cs"] = (
            REPO / "tests/UnphasedNina.Tests/Features/planner/LunarDisplayModeBenchmark.cs")
        files.update((f"kaguya-native/{item.name}", item) for item in (cache / "kaguya-native").glob("*.tiles") if item.is_file())
    if "wac-originals" in roles:
        for band, pitch in ((643, 152), (566, 152), (415, 152), (643, 304)):
            name = f"WAC_EMP_{band}NM_E300N3150_{pitch}P.IMG"
            need(name, wac_archive / "equatorial/E300N3150" / name)
    for role in roles:
        for pattern in PATTERNS.get(role, ()):
            files.update((item.name, item) for item in cache.glob(pattern) if item.is_file())
    if job in {"zoom-photo", "gpu-photo", "gpu-residency"} and not any(cache.glob("wac-emp-*-installed.tiles")):
        missing.append("installed WAC_EMP sector caches")
    if job in {"gpu-photo", "gpu-relief"} and not (cache / "elevation-64.tiles").is_file():
        missing.append("elevation-64.tiles")
    if job == "gpu-relief" and not any(all((cache / f"polar-{size}{side}.tiles").is_file() for side in "ns")
                                        for size in (60, 120)):
        missing.append("a complete north and south LOLA cap pair")
    return files, missing


def fingerprint(job, plan, inputs, digests):
    names = {}
    for name, path in sorted(inputs.items()):
        if path not in digests:
            if name.startswith("kaguya-native/"):
                # The native archive can be hundreds of GB. Changes in its catalogue split the results.
                info = path.stat()
                digests[path] = f"{info.st_size}:{info.st_mtime_ns}"
            elif path.suffix == ".cs":
                digests[path] = hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()
            else:
                with path.open("rb") as source:
                    digests[path] = hashlib.file_digest(source, "sha256").hexdigest()
        names[name] = digests[path]
    spec = {"format": FORMAT, "job": job, "inputs": names, "plan": plan if job == "render" else None}
    content = json.dumps(spec, sort_keys=True, separators=(",", ":")).encode("utf-8")
    return hashlib.sha256(content).hexdigest(), names


def metric(name, samples, unit="ms"):
    if not samples or any(not math.isfinite(value) or value < 0 for value in samples):
        raise ValueError(f"Invalid samples for {name}.")
    return {"name": name, "unit": unit, "median": statistics.median(samples), "samples": samples}


def measurements(key, folder):
    if key == "render":
        report = read_json(folder / "render/results.json")
        for item in report["Results"]:
            scene = f'{item["Scene"]} · {item["Elevation"]} · {item["Caps"]}'
            for shadow in item["Shadows"]:
                yield metric(f'{scene} · {shadow["Policy"]} shadows', shadow["Milliseconds"])
            for photo in item["Photos"]:
                yield metric(f'{scene} · {photo["Photo"]} photo', photo["Milliseconds"])
    elif key == "globe-motion":
        for run in read_json(folder / "globe-motion.json"):
            name = f'{run["View"]} · {run["Presentation"]}'
            yield metric(f"{name} · presentation", [run["FramesPerSecond"]], "fps")
            yield metric(f"{name} · median frame", [run["MedianFrameMs"]])
            yield metric(f"{name} · p95 frame", [run["P95FrameMs"]])
        shadow = read_json(folder / "shadow-timing.json")
        yield metric("Hermite A · CPU shadow reference", shadow["CpuMilliseconds"])
        if shadow["Candidate"]:
            yield metric("Hermite A · candidate shadow", shadow["Candidate"]["Milliseconds"])
    else:
        for line in (folder / "samples.jsonl").read_text(encoding="utf-8").splitlines():
            sample = json.loads(line)
            yield metric(sample["Name"], sample["Samples"], sample["Unit"])


def display_measurements(report):
    groups = {}
    for case in report["Cases"]:
        groups.setdefault(display_case(case), set()).add(case["Acceleration"])
    profiles = {case["Acceleration"] for case in report["Cases"]}
    if (len(groups) != 16 or profiles not in ({"CPU only"}, {"CPU only", "GPU enabled"})
            or any(pair != profiles for pair in groups.values())):
        raise ValueError("The Atlas display matrix is incomplete.")
    if len(report["Cases"]) != len(groups) * len(profiles):
        raise ValueError("The Atlas display matrix contains duplicate cases.")
    for case in report["Cases"]:
        name = " · ".join((*display_case(case), case["Acceleration"]))
        for label, field in (("overview", "PreviewMs"), ("settled", "SettledMs")):
            yield metric(f"{name} · {label}", [sample[field] for sample in case["Samples"]])


def trx_cases(path):
    if not path.is_file():
        return []
    return [{"name": result.attrib["testName"], "outcome": result.attrib["outcome"],
             "message": result.findtext("{*}Output/{*}ErrorInfo/{*}Message", default="").strip()}
            for result in ElementTree.parse(path).findall(".//{*}UnitTestResult")]


def display_execution(report):
    cases = []
    for case in report["Cases"]:
        outcomes = sorted({tuple(sample[stage] > 0 for stage in ("GpuPhotos", "GpuShadows", "GpuSlopes"))
                           for sample in case["Samples"]})
        cases.append([case["Mode"], case["Zoom"], case["ShadowQuality"], case["Acceleration"],
                      case["ViewportWidth"], case["ViewportHeight"], outcomes])
    return {"wpfTier": report["Metadata"].get("WpfTier"), "cases": sorted(cases)}


def measure(key, test, root, cache, overlays, wac_archive, candidate, display_cpu_only):
    folder = root / key
    folder.mkdir()
    env = os.environ.copy()
    env.update({"UNPHASED_LUNAR_PERF_CACHE": str(cache), "UNPHASED_LUNAR_PERF_METRICS": str(folder / "samples.jsonl"),
                "UNPHASED_ATLAS_CACHE_FIXTURES": str(cache), "UNPHASED_LUNAR_BENCH_OVERLAYS": str(overlays),
                "UNPHASED_LUNAR_BENCH_PLAN": str(root / "plan.json"), "UNPHASED_LUNAR_BENCH_OUTPUT": str(folder / "render"),
                "UNPHASED_LUNAR_ACCEL_OUTPUT": str(folder), "UNPHASED_LUNAR_ACCEL_SHADOW_RESULT": str(candidate or ""),
                "UNPHASED_LUNAR_PERF_DISPLAY_CPU_ONLY": "1" if display_cpu_only else "0",
                "UNPHASED_WAC_SOURCE_ARCHIVE": str(wac_archive)})
    test_name = test if test.startswith("Zakfo.Unphased.") else TEST_NAMESPACE + test
    command = ["dotnet", "test", str(PROJECT), "-c", "Release", "--no-build", "--no-restore",
               "--filter", f"FullyQualifiedName={test_name}", "--results-directory", str(folder),
               "--logger", "trx;LogFileName=cases.trx", "--logger", "console;verbosity=detailed"]
    clock = time.perf_counter()
    code = run_command(command, folder / "run.log", env)
    cases = trx_cases(folder / "cases.trx")
    result = {"log": f"{key}/run.log", "cases": cases, "seconds": time.perf_counter() - clock}
    if code != 0 or not cases:
        return result | {"status": "failed", "reason": "Check the test log."}
    if not any(case["outcome"] == "Passed" for case in cases):
        reasons = {case["message"] for case in cases if case["message"]}
        return result | {"status": "skipped", "reason": " ".join(sorted(reasons)) or "See the test log for the skip reason."}
    try:
        if key == "display-modes":
            raw = read_json(folder / "display-modes.json")
            samples = list(display_measurements(raw))
            result.update(execution=display_execution(raw), display=display_details(raw))
            panel = display_panel(result | {"metrics": samples})
            contents = section("display", "Display-mode results", panel) + section(
                "method", "Method and samples", display_method(result) + '<p><a href="display-modes.json">Display samples</a></p>')
            write_page(folder, "Lunar Atlas display-mode benchmark", contents,
                       navigation=(("display", "Display modes"), ("method", "Method and samples")))
        else:
            samples = list(measurements(key, folder))
        if not samples or len({(row["name"], row["unit"]) for row in samples}) != len(samples):
            raise ValueError("The benchmark returned missing or duplicate measurements.")
    except (OSError, ValueError, KeyError) as error:
        return result | {"status": "failed", "reason": str(error)}
    return result | {"status": "passed", "metrics": samples}


def machine_label(machine):
    hardware = machine.get("hardware", {})
    parts = [machine["name"]]
    parts.extend(cpu["Name"].strip() for cpu in hardware.get("cpu", []))
    parts.extend(gpu["Name"].strip() for gpu in hardware.get("gpu", []))
    if memory := hardware.get("memoryBytes"):
        parts.append(f"{memory / 2**30:.0f} GiB RAM")
    return " · ".join(parts)


def condition_label(run):
    settings = run.get("conditions")
    if not settings:
        return "Legacy capture · background conditions unrecorded"
    defender = {True: "on", False: "off"}.get(settings.get("defenderRealTime"), "unrecorded")
    nina = {True: "open", False: "closed"}.get(settings.get("ninaRunning"), "unrecorded")
    return " · ".join((settings.get("label") or "Standard", f"idle {settings.get('idle', 'unrecorded')}",
                       f"Defender real-time {defender}", f"N.I.N.A. {nina}", settings.get("session") or "session unrecorded",
                       f"power plan {(settings.get('powerPlan') or 'unrecorded')[:12]}"))


def source_label(run):
    return (run.get("sourceHash") or run["machine"].get("revision") or "unrecorded")[:12]


def report_link(path, folder, label):
    path = path.resolve()
    try:
        href = quote(Path(os.path.relpath(path, folder.resolve())).as_posix())
    except ValueError:
        href = path.as_uri()
    return f'<a href="{escape(href)}">{escape(label)}</a>'


def run_entries(runs, folder, history):
    entries = []
    for run in ordered_runs(runs):
        timestamp = (report_link(run_folder(history, run) / "report.html", folder, run["started"])
                     if history is not None else escape(run["started"]))
        passed = sum(job["status"] == "passed" for job in run["jobs"])
        label = f'{run["machine"]["name"]} · {condition_label(run)} · {passed}/{len(run["jobs"])} workloads passed'
        entries.append(f"<li>{timestamp} · {escape(label)}</li>")
    return "<ul>" + "".join(entries) + "</ul>"


def machine_display_rows(comparisons, desktop_job):
    suffix = " · CPU only · settled"
    desktop_gpu = {m["name"]: m["mean"] for m in desktop_job.get("metrics", ()) if m["unit"] == "ms"}
    rows = []
    cases = set()
    for measurement in comparisons:
        name = measurement["name"]
        if measurement["job"] != "display-modes" or measurement["unit"] != "ms" or not name.endswith(suffix):
            continue
        case = name.removesuffix(suffix)
        mode, zoom, shadows = case.split(" · ")
        desktop, mini_pc = measurement["baseline"], measurement["candidate"]
        if not all(math.isfinite(value) and value > 0 for value in (desktop, mini_pc)):
            raise ValueError("The display comparison needs positive, finite settled timings.")
        cases.add((mode, zoom.rsplit(" ", 1)[0], shadows))
        rows.append({"mode": mode, "zoom": zoom, "shadows": shadows,
                     "desktopCpuMs": desktop, "miniPcCpuMs": mini_pc, "miniPcOverDesktop": mini_pc / desktop,
                     "desktopGpuEnabledMs": desktop_gpu.get(case + " · GPU enabled · settled")})
    modes = ("Atlas", "Photo", "Globe view", "Globe photo")
    expected = {(mode, zoom, shadows) for mode in modes for zoom in ("Full disk", "Maximum")
                for shadows in ("Low shadows", "High shadows")}
    if cases != expected or len(rows) != len(expected):
        raise ValueError("Updating the report needs two completed CPU display-mode sweeps with matching input hashes.")
    return sorted(rows, key=lambda row: (modes.index(row["mode"]), row["zoom"], row["shadows"]))


def machine_display_section(baseline, candidate, desktop_job, candidate_job, rows, records, folder, history):
    show_gpu = any(row["desktopGpuEnabledMs"] is not None for row in rows)
    headers = ("Display mode", "Zoom", "Baseline CPU, s", "Candidate CPU, s", "Candidate ÷ baseline")
    if show_gpu:
        headers += ("Baseline GPU enabled, s",)
    inputs = desktop_job["inputs"]
    cache = ("Bundled imagery and terrain." if inputs and all(name.startswith(("bundled/", "benchmark/")) for name in inputs)
             else "Matching Atlas cache inputs.")

    def timings(quality):
        items = []
        for row in rows:
            if row["shadows"] != quality:
                continue
            data = (row["mode"], row["zoom"], f'{row["desktopCpuMs"] / 1000:.2f}',
                    f'{row["miniPcCpuMs"] / 1000:.2f}', f'{row["miniPcOverDesktop"]:.2f}×')
            if show_gpu:
                gpu = row["desktopGpuEnabledMs"]
                data += (f"{gpu / 1000:.2f}" if gpu is not None else "—",)
            items.append(data)
        return html_table(headers, items)

    included = set(desktop_job["runIds"]) | set(candidate_job["runIds"])
    individual = run_entries([run for run in records if run_key(run) in included], folder, history)
    all_runs = f'<p>{report_link(history / "report.html", folder, "Full benchmark history")}</p>' if history is not None else ""
    baseline_count, candidate_count = len(desktop_job["runIds"]), len(candidate_job["runIds"])
    return f'''
<section id="machine-comparison">
  <h2>Machine benchmark comparison</h2>
  <p><strong>Baseline</strong> {escape(machine_label(baseline["machine"]))} · {baseline_count} {'run' if baseline_count == 1 else 'runs'}<br>
     <strong>Candidate</strong> {escape(machine_label(candidate["machine"]))} · {candidate_count} {'run' if candidate_count == 1 else 'runs'}</p>
  <p>{cache} Each value averages the medians of up to {RUNS_PER_CATEGORY} recent matching runs.
     Both CPU columns use software rendering.
     A ratio above 1× means the candidate took longer.</p>
  <h3>High-detail shadows</h3>
  {timings("High shadows")}
  <details><summary>Low-detail shadows</summary>
    <div class="details-body">{timings("Low shadows")}</div>
  </details>
  <details><summary>Individual runs</summary>{individual}{all_runs}</details>
</section>'''


def update_machine_report(path, section):
    start = "<!-- lunar-atlas:machine-comparison:start -->"
    end = "<!-- lunar-atlas:machine-comparison:end -->"
    report = path.read_text(encoding="utf-8")
    block = f"{start}\n{section.strip()}\n{end}"
    markers = report.count(start), report.count(end)
    if markers == (1, 1) and report.index(start) < report.index(end):
        report = report[:report.index(start)] + block + report[report.index(end) + len(end):]
    elif markers == (0, 0) and "</main>" in report:
        before, tag, after = report.rpartition("</main>")
        report = f"{before}\n{block}\n{tag}{after}"
    else:
        raise ValueError("The release HTML needs a main section or one machine-comparison block.")
    if 'href="#machine-comparison"' not in report:
        report = report.replace("</nav>", '<a href="#machine-comparison">Machine comparison</a></nav>', 1)

    write_text(path, report)


def workload_panel(jobs, field, *, include_display=False, raw=False):
    contents = []
    for job in jobs:
        if job["id"] == "display-modes" and not include_display:
            continue
        name = WORKLOAD_NAMES.get(job["id"], job["id"])
        if job["status"] != "passed":
            reason = job.get("reason", "")
            contents.append(f'<p><strong>{escape(name)} · {escape(job["status"])}</strong> {escape(reason)}</p>')
            continue
        rows = []
        for item in job["metrics"]:
            row = (item["name"], item["unit"], f'{item[field]:,.2f}')
            row += (", ".join(f"{value:,.2f}" for value in item["samples"]),) if raw else (item["runs"],) if field == "mean" else ()
            rows.append(row)
        extra = ("Samples",) if raw else ("Runs",) if field == "mean" else ()
        headers = ("Measurement", "Unit", "Average" if field == "mean" else "Median", *extra)
        contents.append(detail(f"{name} · {len(rows)} measurements", html_table(headers, rows, name)))
    return "".join(contents)


def method_panel(report, display):
    machine = report["machine"]
    renderer = report.get("renderer", {})
    hardware = machine.get("hardware", {})
    displays = [f'{item["Name"]} · {item["DriverVersion"]}' +
                (f' · {item["CurrentRefreshRate"]} Hz' if item.get("CurrentRefreshRate") else "")
                for item in hardware.get("gpu", ()) if item.get("DriverVersion")]
    details = definitions((("Run started", report["started"]), ("Profile", report.get("profile")),
                           ("Operating system", machine.get("os")), (".NET SDK", machine.get("dotnetSdk")),
                           ("GPU and driver", " / ".join(displays)), ("Conditions", condition_label(report)),
                           ("Source revision", machine.get("revision")), ("Renderer source digest", report.get("sourceHash")),
                           ("Tested assembly", renderer.get("version")), ("Assembly SHA-256", renderer.get("sha256"))))
    return details + ("<h3>Display setup</h3>" + setup if (setup := display_method(display)) else "")


def run_facts(report, display):
    jobs = report["jobs"]
    passed = sum(job["status"] == "passed" for job in jobs)
    redraws = sum(len(item["samples"]) for item in display.get("metrics", ()) if item["name"].endswith(" · settled"))
    facts = [(f"{passed}/{len(jobs)}", "Workloads passed")]
    if speedup := photo_speedup(display, "median"):
        facts.append(speedup)
    if redraws:
        facts.append((f"{redraws:,}", "Timed display redraws"))
    if coverage := report.get("kaguya"):
        facts.append((f'{len(coverage["installed"]):,}', "Installed Kaguya products"))
    return facts


def photo_speedup(display, field):
    for (mode, zoom, shadows), timings in display_rows(display, field).items():
        gpu = timings.get(("GPU enabled", "settled"))
        if mode == "Photo" and zoom.startswith("Maximum ") and shadows == "High shadows" and gpu and gpu[0]:
            cpu = timings["CPU only", "settled"][0]
            return f"{cpu / gpu[0]:.2f}×", "Max-zoom Photo CPU ÷ GPU with high-detail shadows"
    return None


def write_run_page(root, report, details=None):
    files = (("plan.json", "Replay plan"), ("build.log", "Build log"),
             ("display-modes/report.html", "Display-mode report"), ("display-modes/display-modes.json", "Display samples"))
    links = ([report_link(details / path, root, label) for path, label in files if (details / path).is_file()]
             if details is not None else [])
    for job in report["jobs"]:
        if details is not None and job.get("log") and (details / job["log"]).is_file():
            links.append(report_link(details / job["log"], root, f'{job["id"]} log'))
    display = next((job for job in report["jobs"] if job["id"] == "display-modes"), {})
    panel = display_panel(display)
    stage_results = workload_panel(report["jobs"], "median", include_display=not panel)
    sections, nav = [], []
    if panel:
        sections.append(section("display", "Display-mode results", panel))
        nav.append(("display", "Display modes"))
    if stage_results:
        sections.append(section("stages", "Render-stage benchmarks", stage_results))
        nav.append(("stages", "Render stages"))
    if coverage := report.get("kaguya"):
        sections.append(coverage_panel(coverage, display=bool(panel)))
        nav.append(("kaguya", "Kaguya coverage"))
    links.insert(0, '<a href="benchmark.json">Benchmark data and input digests</a>')
    method = method_panel(report, display) + f"<p>{' · '.join(links)}</p>"
    method += "<h3>Complete measurements</h3>" + workload_panel(report["jobs"], "median", include_display=True, raw=True)
    sections.append(section("method", "Method and complete measurements", method))
    nav.append(("method", "Method and samples"))
    subtitle = f'{report.get("profile", "").capitalize()} capture'
    if version := report.get("renderer", {}).get("version"):
        subtitle = f'{version.split("+", 1)[0]} · {subtitle}'
    write_page(root, "Lunar Atlas benchmark run", "".join(sections), subtitle=subtitle,
               metadata=machine_label(report["machine"]), navigation=nav, facts=run_facts(report, display))


def write_run(root, report):
    write_run_page(root, report, root)
    # Publish the completed manifest after the rest of the capture is in place.
    write_json(root / "benchmark.json", report)


def history_report(history, runs):
    sections = []
    groups = group_runs(runs)
    for index, group in enumerate(groups, 1):
        count = len(group["runIds"])
        title = f'{machine_label(group["machine"])} · {count} {"run" if count == 1 else "runs"}'
        workloads = []
        for job in group["workloads"]:
            rows = [(metric["name"], f'{metric["mean"]:.2f} {metric["unit"]}', metric["runs"]) for metric in job["metrics"]]
            label = f'{WORKLOAD_NAMES.get(job["id"], job["id"])} · inputs {job["inputHash"][:8]} · series {job["key"][:8]}'
            panel = display_panel(job, "mean", chart=False) if job["id"] == "display-modes" else ""
            workloads.append(detail(label, panel or html_table(("Measurement", "Average", "Runs"), rows, label)))
        factors = f'{group["profile"]} · source {source_label(group)} · {condition_label(group)}'
        identifier = "averages" if index == 1 else f"series-{index}"
        sections.append(section(identifier, title, f'<p class="note">{escape(factors)}</p>'
                                + ("".join(workloads) or "<p>No passed workloads in this group.</p>")))
    history_html = run_entries(runs, history, history) if runs else "<p>No runs recorded yet.</p>"
    write_json(history / "summary.json", {"format": FORMAT, "runsPerCategory": RUNS_PER_CATEGORY, "series": groups})
    method = (f'<p>History keeps the {RUNS_PER_CATEGORY} newest runs per benchmark category. Each average gives equal weight '
              f'to up to {RUNS_PER_CATEGORY} recent matching run medians. '
              'Matching uses the machine, renderer source, run conditions, workload inputs and observed acceleration.</p>')
    links = (("averages", "Machine averages"),) if sections else ()
    write_page(history, "Lunar Atlas benchmark history", "".join(sections) + section("runs", "Individual runs", history_html)
               + section("method", "Averaging and retention", method + '<p><a href="summary.json">Combined results data</a></p>'),
               subtitle="Machine averages and retained runs", navigation=(*links, ("runs", "Individual runs"), ("method", "Method")),
               facts=((len({run["machine"]["name"] for run in runs}), "Machines"), (len(groups), "Condition groups"),
                      (len(runs), "Retained runs")))


def record_history(history, imports, named_capture=None):
    with report_lock(history):
        for report, location in publish_captures(history):
            folder = run_folder(history, report)
            if location != folder.resolve() or not (folder / "report.html").is_file():
                write_run_page(folder, report, location)
        for report in imports:
            folder = archive(history, report)
            if not (folder / "report.html").is_file():
                write_run_page(folder, report)
        if named_capture is not None:
            register_named_capture(history, *named_capture)
        runs, expired = retention_window(saved_runs(history))
        evict_runs(history, expired)
        history_report(history, runs)
        retain_previews(history, runs)
        return runs


def tested_assembly():
    dll = PROJECT.parent / "bin/Release/net8.0-windows/UnphasedNina.dll"
    if not dll.is_file():
        return {}
    command = "(Get-Item -LiteralPath '" + str(dll).replace("'", "''") + "').VersionInfo.ProductVersion"
    version = capture(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", command])
    with dll.open("rb") as stream:
        return {"version": version, "sha256": hashlib.file_digest(stream, "sha256").hexdigest()}


def run_once(args):
    managed = args.output is None and args.history is not None
    staging = args.history / "captures" if managed else None
    root = fresh_folder(args.output, "atlas" if managed else "lunar-benchmark",
                        parent=staging, separate=args.repeat > 1)
    if managed:
        (root / MANAGED_CAPTURE).touch()
    cache = args.cache or root / "bundled-cache"
    if args.cache is None and args.profile == "installed":
        cache = Path(os.environ["LOCALAPPDATA"]) / "Unphased/lunar-atlas"
    cache = cache.resolve()
    overlays = (args.overlays or cache).resolve()
    wac = (args.wac_source or Path.home() / "Documents/Lunar Atlas Source Archive/LROC/WAC_EMP").resolve()
    shadow_candidate = args.shadow_candidate.resolve() if args.shadow_candidate else None
    report = {"format": FORMAT, "runId": uuid4().hex, "started": datetime.now().astimezone().isoformat(),
              "machine": {"name": platform.node()}, "profile": args.profile,
              "cache": str(cache), "jobs": []}
    interrupted = False
    try:
        plan = read_json(args.plan) if args.plan else default_plan(args.profile)
        write_json(root / "plan.json", plan)
        report["machine"] = machine_info()
        report["sourceHash"] = source_hash()
        print(f"Building the Release benchmark runner. Output {root}", flush=True)
        if run_command(["dotnet", "build", str(PROJECT), "-c", "Release"], root / "build.log"):
            raise RuntimeError(f"Benchmark build failed. See {root / 'build.log'}.")
        report["renderer"] = tested_assembly()
        if args.profile == "installed":
            try:
                report["kaguya"] = capture_coverage(cache, args.source_archive)
            except OSError as error:
                print(f"Kaguya coverage snapshot could not be read. {error}", file=sys.stderr)
        workloads = list(dict.fromkeys(args.only or (PORTABLE if args.profile == "portable" else INSTALLED)))
        if args.wac_source and not args.only:
            workloads.append("wac-build")
        digests, prepared = {}, {}
        for key in workloads:
            files, missing = input_files(key, WORKLOADS[key][1], cache, overlays, plan, wac)
            if key == "globe-motion" and shadow_candidate:
                for name in ("gpu-timing.json", "gpu-shadow.png"):
                    files[f"shadow-candidate/{name}"] = shadow_candidate / name
            if missing:
                prepared[key] = {"status": "skipped", "reason": "Missing " + ", ".join(missing)}
            else:
                print(f"Fingerprinting {key} inputs…", flush=True)
                identity, inputs = fingerprint(key, plan, files, digests)
                prepared[key] = {"inputHash": identity, "inputs": inputs}
            if key == "display-modes":
                prepared[key]["displayCpuOnly"] = args.display_cpu_only
        report["conditions"], report["environmentNotes"] = run_conditions(args.conditions, args.wait_for_idle)
        if report["conditions"]["idle"] in ("unavailable", "timed-out"):
            print(f'Idle check {report["conditions"]["idle"]}. This run will have a separate condition group.', flush=True)
        for key, setup in prepared.items():
            if "status" not in setup:
                print(f"Running {key}…", flush=True)
                setup.update(measure(key, WORKLOADS[key][0], root, cache, overlays, wac,
                                     shadow_candidate, args.display_cpu_only))
            print(f'{key} {setup["status"]}. {setup.get("reason", "")}', flush=True)
            report["jobs"].append({"id": key} | setup)
            write_run(root, report)
        if source_hash() != report["sourceHash"]:
            for job in report["jobs"]:
                if job["status"] == "passed":
                    job.update(status="failed", reason="Sources changed during measurement.")
    except KeyboardInterrupt:
        interrupted = True
        report["jobs"].append({"id": "runner", "status": "failed", "reason": "Run interrupted."})
    except (OSError, ValueError, RuntimeError) as error:
        print(error, file=sys.stderr)
        report["jobs"].append({"id": "runner", "status": "failed", "reason": str(error)})
    report["finished"] = datetime.now().astimezone().isoformat()
    write_run(root, report)
    if args.history is not None:
        try:
            record_history(args.history, [report], named_capture=None if managed else (report, root))
        finally:
            if managed and not root.is_dir():
                folder = run_folder(args.history, report)
                root = folder if (folder / MANAGED_CAPTURE).is_file() else folder / "capture"
            print(f"Results {root.resolve() / 'report.html'}", flush=True)
        print(f"Combined history {args.history.resolve() / 'report.html'}", flush=True)
    else:
        print(f"Results {root / 'report.html'}", flush=True)
    states = {job["status"] for job in report["jobs"]}
    if interrupted:
        return 130
    return 0 if "passed" in states and "failed" not in states else 1


def run(args):
    with report_lock(HISTORY / ".runner", wait=False):
        for index in range(args.repeat):
            if args.repeat > 1:
                print(f"Run {index + 1} of {args.repeat}", flush=True)
            code = run_once(args)
            if code:
                return code
    return 0


def report_command(args):
    imports = []
    for path in args.runs:
        if (path / "runs").is_dir() and not (path / "benchmark.json").is_file():
            imports.extend(saved_runs(path))
        else:
            imports.append(load_run(path))
    runs = record_history(args.history, imports)
    print(f"{len(runs)} individual runs. Combined history {args.history.resolve() / 'report.html'}", flush=True)
    return 0


def compare(args):
    baseline, candidate = load_run(args.baseline), load_run(args.candidate)
    anchors = [baseline, candidate]
    records = record_history(args.history, anchors) if args.history is not None else list(
        {run_key(anchor): anchor for anchor in anchors}.values())
    before, after = (anchor_jobs(anchor, records) for anchor in anchors)
    rows, comparisons = [], []
    for key in sorted(before.keys() | after.keys()):
        old, new = before.get(key, {}), after.get(key, {})
        if old.get("status") != "passed" or new.get("status") != "passed":
            rows.append((key, "Workload completed in only one run or neither", "", "", ""))
            continue
        if old["inputHash"] != new["inputHash"]:
            rows.append((key, "Input caches or plan differ", "", "", ""))
            continue
        old_metrics = {(value["name"], value["unit"]): value for value in old["metrics"]}
        new_metrics = {(value["name"], value["unit"]): value for value in new["metrics"]}
        for name, unit in sorted(old_metrics.keys() | new_metrics.keys()):
            if (name, unit) not in old_metrics or (name, unit) not in new_metrics:
                rows.append((key, name, "", "", "Measurement available in one run"))
                continue
            old_value, new_value = old_metrics[name, unit], new_metrics[name, unit]
            a, b = old_value["mean"], new_value["mean"]
            delta = 100 * (b / a - 1) if a > 0 else None
            n, m = old_value["runs"], new_value["runs"]
            comparisons.append({"job": key, "name": name, "unit": unit, "baseline": a, "candidate": b,
                                "baselineRuns": n, "candidateRuns": m, "deltaPercent": delta})
            rows.append((key, name, f"{a:.2f} {unit} (n={n})", f"{b:.2f} {unit} (n={m})", f"{delta:+.1f}%" if delta is not None else "—"))
    pair = None
    revisions = ({run["sourceHash"] for run in anchors} if all(run.get("sourceHash") for run in anchors)
                 else {run["machine"].get("revision") for run in anchors} - {None, ""})
    if len(revisions) <= 1:
        try:
            pair = machine_display_rows(comparisons, before.get("display-modes", {}))
        except ValueError:
            if args.update_report:
                raise
    elif args.update_report:
        raise ValueError("Run both machines from the same Atlas source revision before updating the report.")
    root = fresh_folder(args.output, "lunar-comparison")
    display = after.get("display-modes", {})
    candidate_panel = display_panel(display, "mean") if display.get("status") == "passed" else ""
    stages = workload_panel(after.values(), "mean", include_display=not candidate_panel)
    sections, nav = [], []
    if candidate_panel:
        sections.append(section("display", "Candidate display-mode results", candidate_panel))
        nav.append(("display", "Display modes"))
    if stages:
        sections.append(section("stages", "Candidate render-stage benchmarks", stages))
        nav.append(("stages", "Render stages"))
    if pair is not None:
        sections.append(machine_display_section(baseline, candidate, before["display-modes"], after["display-modes"],
                                                pair, records, root, args.history))
        nav.append(("machine-comparison", "Machine comparison"))
    header = ("Workload", "Measurement", "Baseline average", "Candidate average", "Change")
    caption = (f'Values average the medians of up to {RUNS_PER_CATEGORY} recent matching runs. '
               'Lower milliseconds and higher fps are faster.')
    sections.append(section("comparison", "Comparison with the baseline", f'<p>{caption}</p>' +
                            html_table(header, rows, "Matching results and workload availability")))
    nav.append(("comparison", "Baseline comparison"))
    coverage = candidate.get("kaguya")
    if args.coverage_cache:
        if not args.coverage_cache.is_dir():
            raise ValueError("Choose an existing Atlas cache folder for the coverage snapshot.")
        coverage = capture_coverage(args.coverage_cache, args.source_archive)
    if coverage:
        sections.append(coverage_panel(coverage, candidate.get("kaguya"), display=bool(candidate_panel), current=bool(args.coverage_cache)))
        nav.append(("kaguya", "Kaguya coverage"))
    included = {identifier for job in (*before.values(), *after.values()) for identifier in job.get("runIds", ())}
    selected = run_entries([run for run in records if run_key(run) in included], root, args.history)
    links = [(path / "benchmark.json" if path.is_dir() else path, label) for path, label in
             ((args.baseline, "Baseline benchmark data"), (args.candidate, "Candidate benchmark data"))]
    links.append((REPO / "docs/LUNAR-RENDER-BENCHMARK.md", "Benchmark methodology"))
    method = (method_panel(candidate, display) + detail("Individual runs", selected) +
              f'<p>{" · ".join(report_link(path, root, label) for path, label in links)}</p>' +
              detail("All candidate samples", workload_panel(candidate["jobs"], "median", include_display=True, raw=True)))
    sections.append(section("method", "Method and complete measurements", method))
    nav.append(("method", "Method and samples"))
    facts = [(len(comparisons), "Matched measurements"), (len(before), "Baseline workloads"), (len(after), "Candidate workloads")]
    if candidate_panel and (speedup := photo_speedup(display, "mean")):
        facts.append(speedup)
    if coverage:
        facts.append((f'{len(coverage["installed"]):,}', "Installed Kaguya products"))
    write_page(root, "Lunar Atlas benchmark comparison", "".join(sections), subtitle="Baseline and candidate measurements",
               metadata=f'{machine_label(baseline["machine"])} → {machine_label(candidate["machine"])}', navigation=nav, facts=facts)
    report = {"format": FORMAT, "baseline": baseline["machine"], "candidate": candidate["machine"], "comparisons": comparisons}
    if pair is not None:
        report["machineDisplayComparison"] = pair
    if coverage:
        report["kaguya"] = coverage
    write_json(root / "comparison.json", report)
    if args.update_report:
        machine_section = machine_display_section(baseline, candidate, before["display-modes"], after["display-modes"],
                                                  pair, records, args.update_report.parent, args.history)
        update_machine_report(args.update_report, machine_section)
        print(f"Updated {args.update_report.resolve()}", flush=True)
    print(f"{len(comparisons)} matched measurements. Results {root / 'report.html'}", flush=True)
    return 0 if comparisons else 1


def positive_int(value):
    result = int(value)
    if result < 1:
        raise argparse.ArgumentTypeError("Enter a positive integer.")
    return result


def add_history_arguments(parser):
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--history", type=Path, default=HISTORY, help="Use this history folder. Defaults to benchmarks/results.")
    group.add_argument("--no-history", dest="history", action="store_const", const=None,
                       help="Keep this capture or comparison outside the shared history.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    runner = commands.add_parser("run", help="Build and run the fixed workloads")
    runner.add_argument("--profile", choices=("portable", "installed"), default="portable")
    runner.add_argument("--only", choices=tuple(WORKLOADS), action="append", help="Run only this workload. May be repeated.")
    runner.add_argument("--cache", type=Path, help="Use an Atlas cache directory for this run.")
    runner.add_argument("--source-archive", type=Path, action="append", default=[],
                        help="Source archive to scan for an installed benchmark coverage snapshot. Repeat for extra archives.")
    runner.add_argument("--plan", type=Path, help="Use a custom JSON render plan.")
    runner.add_argument("--overlays", type=Path, help="Directory for render-plan overlays.")
    runner.add_argument("--wac-source", type=Path, help="Include a cache-build workload using these WAC originals.")
    runner.add_argument("--shadow-candidate", type=Path, help="Compare a Hermite A candidate mask and timings during globe-motion.")
    runner.add_argument("--display-cpu-only", action="store_true", help="Run only the software CPU profile in display-modes.")
    runner.add_argument("--output", type=Path, help="Keep a full capture here. Use new subfolders for repeats or a populated directory.")
    runner.add_argument("--repeat", type=positive_int, default=1, help="Run the same workload suite this many times.")
    runner.add_argument("--conditions", default="", help="Label a repeatable background or power configuration.")
    runner.add_argument("--wait-for-idle", type=positive_int, metavar="SECONDS", help="Wait for quiet CPU readings after setup.")
    add_history_arguments(runner)
    runner.set_defaults(handler=run)
    comparison = commands.add_parser("compare", help="Compare benchmark.json files or run folders")
    comparison.add_argument("baseline", type=Path)
    comparison.add_argument("candidate", type=Path)
    comparison.add_argument("--output", type=Path, help="Write the comparison here or create a subfolder if it already contains files.")
    comparison.add_argument("--update-report", type=Path, help="Refresh the machine comparison in an existing release HTML report.")
    comparison.add_argument("--coverage-cache", type=Path, help="Include a current Kaguya snapshot from this Atlas cache.")
    comparison.add_argument("--source-archive", type=Path, action="append", default=[],
                            help="Source archive to scan alongside --coverage-cache. Repeat for extra archives.")
    add_history_arguments(comparison)
    comparison.set_defaults(handler=compare)
    summary = commands.add_parser("report", help="Import completed runs and regenerate the averaged report")
    summary.add_argument("runs", nargs="*", type=Path, help="Completed benchmark.json files, run folders, or histories to import.")
    summary.add_argument("--history", type=Path, default=HISTORY, help="Folder for the run history and averaged reports.")
    summary.set_defaults(handler=report_command)
    args = parser.parse_args()
    try:
        if args.command == "run" and os.name != "nt":
            raise ValueError("The Atlas renderer benchmarks require Windows.")
        return args.handler(args)
    except (OSError, ValueError, RuntimeError) as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
