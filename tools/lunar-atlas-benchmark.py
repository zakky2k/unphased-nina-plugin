# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Run and compare repeatable Windows Lunar Atlas workloads outside N.I.N.A."""

import argparse
from datetime import datetime
import hashlib
from html import escape
import json
import math
import os
from pathlib import Path
import platform
import statistics
import subprocess
import sys
from tempfile import NamedTemporaryFile
import time
from xml.etree import ElementTree

REPO = Path(__file__).resolve().parents[1]
PROJECT = REPO / "tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj"
TEST_NAMESPACE = "UnphasedNina.Tests.Features.atlas."
FORMAT = 1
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


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def capture(args):
    try:
        result = subprocess.run(args, cwd=REPO, capture_output=True, encoding="utf-8", errors="replace", check=True, timeout=30)
        return result.stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


def machine_info():
    query = """
    $pc = Get-CimInstance Win32_ComputerSystem
    [pscustomobject]@{
      cpu = @(Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors)
      gpu = @(Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion, CurrentRefreshRate)
      memoryBytes = $pc.TotalPhysicalMemory
    } | ConvertTo-Json -Compress -Depth 3
    """
    hardware = capture(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", query])
    return {"name": platform.node(), "os": platform.platform(), "architecture": platform.machine(),
            "dotnetSdk": capture(["dotnet", "--version"]), "hardware": json.loads(hardware) if hardware else {},
            "revision": capture(["git", "rev-parse", "HEAD"]),
            "workspaceChanges": capture(["git", "status", "--short"]).splitlines()}


def fresh_folder(requested, prefix):
    folder = (requested or REPO / "artifacts" / f"{prefix}-{datetime.now():%Y%m%d-%H%M%S-%f}").resolve()
    folder.mkdir(parents=True, exist_ok=True)
    if any(folder.iterdir()):
        raise ValueError(f"Choose an empty output folder. {folder} already contains files.")
    return folder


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
    elif key == "display-modes":
        report = read_json(folder / "display-modes.json")
        write_display_report(folder, report)
        for case in report["Cases"]:
            name = (f'{case["Mode"]} · {case["Zoom"]} {case["Magnification"]:,.0%} · '
                    f'{case["ShadowQuality"]} shadows · {case["Acceleration"]}')
            for label, field in (("overview", "PreviewMs"), ("settled", "SettledMs")):
                yield metric(f"{name} · {label}", [sample[field] for sample in case["Samples"]])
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


def trx_cases(path):
    if not path.is_file():
        return []
    return [{"name": result.attrib["testName"], "outcome": result.attrib["outcome"],
             "message": result.findtext("{*}Output/{*}ErrorInfo/{*}Message", default="").strip()}
            for result in ElementTree.parse(path).findall(".//{*}UnitTestResult")]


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
        samples = list(measurements(key, folder))
        if not samples or len({(row["name"], row["unit"]) for row in samples}) != len(samples):
            raise ValueError("The benchmark returned missing or duplicate measurements.")
    except (OSError, ValueError, KeyError) as error:
        return result | {"status": "failed", "reason": str(error)}
    return result | {"status": "passed", "metrics": samples}


def html_table(headers, rows):
    head = "".join(f"<th scope='col'>{escape(label)}</th>" for label in headers)
    body = "".join("<tr>" + "".join(f"<td>{escape(str(value))}</td>" for value in row) + "</tr>" for row in rows)
    return f"<table><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table>"


def html_report(folder, title, caption, headers, rows):
    page = f"""<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>{escape(title)}</title>
<style>
  :root {{ color-scheme: light dark; font: 16px/1.5 system-ui, sans-serif; }}
  main {{ max-width: 70rem; margin: auto; padding: 1.4rem; }}
  table {{ width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }}
  th, td {{ text-align: left; padding: .5rem; border-bottom: 1px solid color-mix(in srgb, currentColor 20%, transparent); }}
</style>
<main><h1>{escape(title)}</h1><p>{escape(caption)}</p>{html_table(headers, rows)}</main>
"""
    (folder / "report.html").write_text(page, encoding="utf-8")


def write_display_report(folder, report):
    groups = {}
    for case in report["Cases"]:
        key = case["Mode"], case["Zoom"], case["Magnification"], case["ShadowQuality"]
        groups.setdefault(key, {})[case["Acceleration"]] = case
    profiles = {case["Acceleration"] for case in report["Cases"]}
    if (len(groups) != 16 or profiles not in ({"CPU only"}, {"CPU only", "GPU enabled"})
            or any(pair.keys() != profiles for pair in groups.values())):
        raise ValueError("The Atlas display matrix is incomplete.")
    if len(report["Cases"]) != len(groups) * len(profiles):
        raise ValueError("The Atlas display matrix contains duplicate cases.")
    cpu_only = profiles == {"CPU only"}

    def resolution(sample):
        if sample["ShadowCropWidth"]:
            return f'{sample["ShadowCropWidth"]}×{sample["ShadowCropHeight"]} crop'
        return f'{sample["DiskMaskPixels"]}×{sample["DiskMaskPixels"]} disk'

    rows = []
    for (mode, zoom, magnification, quality), pair in groups.items():
        cpu = pair["CPU only"]["Samples"]
        before = statistics.median(sample["SettledMs"] for sample in cpu)
        label = (mode, f"{zoom} ({magnification:,.0%})", quality)
        if cpu_only:
            overview = statistics.median(sample["PreviewMs"] for sample in cpu)
            rows.append((*label, f"{overview:,.0f} ms", f"{before:,.0f} ms", resolution(cpu[0])))
            continue
        gpu = pair["GPU enabled"]["Samples"]
        after = statistics.median(sample["SettledMs"] for sample in gpu)
        compute = []
        for stage, key in (("Photo", "GpuPhotos"), ("Shadows", "GpuShadows"), ("Slopes", "GpuSlopes")):
            if count := sum(sample[key] > 0 for sample in gpu):
                compute.append(f"{stage} {count}/{len(gpu)}")
        cpu_size, gpu_size = resolution(cpu[0]), resolution(gpu[0])
        sizes = cpu_size if cpu_size == gpu_size else f"{cpu_size} → {gpu_size}"
        rows.append((*label, f"{before:,.0f} ms", f"{after:,.0f} ms",
                     f"{before / after:.2f}×" if after > 0 else "—", ", ".join(compute) or "CPU renderer", sizes))

    metadata = report["Metadata"]
    caption = (f'Warm redraws · {metadata["ReferenceUtc"]} · maximum zoom centred on Copernicus · '
               f'{metadata["Photo"]} · {metadata["Elevation"]} · {metadata["Polar"]}. '
               'Medians include the renderer’s normal settle delays.')
    columns = ("CPU overview", "CPU settled", "Shadow raster") if cpu_only else (
        "CPU settled", "GPU enabled settled", "Speedup", "GPU compute", "Shadow raster")
    if not cpu_only:
        caption += " GPU stages show the number of samples that used compute."
    html_report(folder, "Lunar Atlas display-mode benchmark", caption, ("Mode", "Zoom", "Shadows", *columns), rows)


def machine_label(machine):
    hardware = machine.get("hardware", {})
    parts = [machine["name"]]
    parts.extend(cpu["Name"].strip() for cpu in hardware.get("cpu", []))
    parts.extend(gpu["Name"].strip() for gpu in hardware.get("gpu", []))
    if memory := hardware.get("memoryBytes"):
        parts.append(f"{memory / 2**30:.0f} GiB RAM")
    return " · ".join(parts)


def machine_display_rows(comparisons, desktop_job):
    suffix = " · CPU only · settled"
    desktop_gpu = {m["name"]: m["median"] for m in desktop_job.get("metrics", ()) if m["unit"] == "ms"}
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


def machine_display_section(baseline, candidate, desktop_job, rows):
    show_gpu = any(row["desktopGpuEnabledMs"] is not None for row in rows)
    headers = ("Display mode", "Zoom", "Desktop CPU, s", "Mini PC CPU, s", "Mini PC ÷ desktop")
    if show_gpu:
        headers += ("Desktop GPU enabled, s",)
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

    return f'''
<section id="machine-comparison">
  <h2>Desktop and mini PC comparison</h2>
  <p><strong>Desktop</strong> {escape(machine_label(baseline["machine"]))}<br>
     <strong>Mini PC</strong> {escape(machine_label(candidate["machine"]))}</p>
  <p>{cache} Settled redraw medians use the same scene and zoom on both machines.
     A ratio above 1× means the mini PC took longer. Both CPU columns use software rendering.</p>
  <h3>High-detail shadows</h3>
  <div class="table-wrap" style="overflow-x:auto">{timings("High shadows")}</div>
  <details><summary>Low-detail shadows</summary>
    <div class="table-wrap" style="overflow-x:auto">{timings("Low shadows")}</div>
  </details>
  <p>Desktop run {escape(baseline["started"])}. Mini PC run {escape(candidate["started"])}.</p>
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

    staged = None
    try:
        with NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False) as temporary:
            staged = Path(temporary.name)
            temporary.write(report)
        staged.replace(path)
    finally:
        if staged is not None:
            staged.unlink(missing_ok=True)


def write_run(root, report):
    write_json(root / "benchmark.json", report)
    rows = []
    for job in report["jobs"]:
        if job["status"] == "passed":
            rows.extend((job["id"], item["name"], f'{item["median"]:.2f} {item["unit"]}', len(item["samples"]))
                        for item in job["metrics"])
        else:
            rows.append((job["id"], job.get("reason", ""), job["status"], ""))
    machine = report["machine"]
    html_report(root, "Lunar Atlas benchmark", f'{machine_label(machine)} · {machine["revision"][:12]} · {report["profile"]}',
                ("Workload", "Measurement", "Median or status", "Samples"), rows)


def run(args):
    root = fresh_folder(args.output, "lunar-benchmark")
    default_cache = Path(os.environ["LOCALAPPDATA"]) / "Unphased/lunar-atlas"
    cache = (args.cache or (default_cache if args.profile == "installed" else root / "bundled-cache")).resolve()
    overlays = (args.overlays or cache).resolve()
    wac = (args.wac_source or Path.home() / "Documents/Lunar Atlas Source Archive/LROC/WAC_EMP").resolve()
    plan = read_json(args.plan) if args.plan else default_plan(args.profile)
    write_json(root / "plan.json", plan)
    report = {"format": FORMAT, "started": datetime.now().astimezone().isoformat(), "machine": machine_info(),
              "profile": args.profile, "cache": str(cache), "jobs": []}
    print(f"Building the Release benchmark runner. Output {root}", flush=True)
    if run_command(["dotnet", "build", str(PROJECT), "-c", "Release"], root / "build.log"):
        raise RuntimeError(f"Benchmark build failed. See {root / 'build.log'}.")
    workloads = list(dict.fromkeys(args.only or (PORTABLE if args.profile == "portable" else INSTALLED)))
    if args.wac_source and not args.only:
        workloads.append("wac-build")
    digests = {}
    for key in workloads:
        test, roles = WORKLOADS[key]
        files, missing = input_files(key, roles, cache, overlays, plan, wac)
        if missing:
            result = {"status": "skipped", "reason": "Missing " + ", ".join(missing)}
        else:
            print(f"Running {key}…", flush=True)
            identity, inputs = fingerprint(key, plan, files, digests)
            result = measure(key, test, root, cache, overlays, wac, args.shadow_candidate, args.display_cpu_only)
            result.update({"inputHash": identity, "inputs": inputs})
        print(f'{key} {result["status"]}. {result.get("reason", "")}', flush=True)
        report["jobs"].append({"id": key} | result)
        write_run(root, report)
    report["finished"] = datetime.now().astimezone().isoformat()
    write_run(root, report)
    print(f"Results {root / 'report.html'}", flush=True)
    states = {job["status"] for job in report["jobs"]}
    return 0 if "passed" in states and "failed" not in states else 1


def compare(args):
    def load(path):
        report = read_json(path / "benchmark.json" if path.is_dir() else path)
        if report["format"] != FORMAT:
            raise ValueError(f"Unsupported benchmark format in {path}.")
        return report

    baseline, candidate = load(args.baseline), load(args.candidate)
    before = {job["id"]: job for job in baseline["jobs"]}
    after = {job["id"]: job for job in candidate["jobs"]}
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
            a, b = old_metrics[name, unit]["median"], new_metrics[name, unit]["median"]
            delta = 100 * (b / a - 1) if a > 0 else None
            comparisons.append({"job": key, "name": name, "unit": unit, "baseline": a, "candidate": b, "deltaPercent": delta})
            rows.append((key, name, f"{a:.2f} {unit}", f"{b:.2f} {unit}", f"{delta:+.1f}%" if delta is not None else "—"))
    pair = None
    if args.update_report:
        revisions = {run["machine"].get("revision") for run in (baseline, candidate)} - {None, ""}
        if len(revisions) > 1:
            raise ValueError("Run both machines from the same Atlas source revision before updating the report.")
        pair = machine_display_rows(comparisons, before.get("display-modes", {}))
    root = fresh_folder(args.output, "lunar-comparison")
    caption = (f'{machine_label(baseline["machine"])} ({baseline["started"]}) → '
               f'{machine_label(candidate["machine"])} ({candidate["started"]}). Lower milliseconds and higher fps are faster.')
    html_report(root, "Lunar Atlas comparison", caption, ("Workload", "Measurement", "Baseline", "Candidate", "Change"), rows)
    report = {"format": FORMAT, "baseline": baseline["machine"], "candidate": candidate["machine"], "comparisons": comparisons}
    if pair is not None:
        section = machine_display_section(baseline, candidate, before["display-modes"], pair)
        update_machine_report(root / "report.html", section)
        report["machineDisplayComparison"] = pair
    write_json(root / "comparison.json", report)
    if pair is not None:
        update_machine_report(args.update_report, section)
        print(f"Updated {args.update_report.resolve()}", flush=True)
    print(f"{len(comparisons)} matched measurements. Results {root / 'report.html'}", flush=True)
    return 0 if comparisons else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    runner = commands.add_parser("run", help="Build and run the fixed workloads")
    runner.add_argument("--profile", choices=("portable", "installed"), default="portable")
    runner.add_argument("--only", choices=tuple(WORKLOADS), action="append", help="Run only this workload. May be repeated.")
    runner.add_argument("--cache", type=Path, help="Use an Atlas cache directory for this run.")
    runner.add_argument("--plan", type=Path, help="Use a custom JSON render plan.")
    runner.add_argument("--overlays", type=Path, help="Directory for render-plan overlays.")
    runner.add_argument("--wac-source", type=Path, help="Include a cache-build workload using these WAC originals.")
    runner.add_argument("--shadow-candidate", type=Path, help="Compare a Hermite A candidate mask and timings during globe-motion.")
    runner.add_argument("--display-cpu-only", action="store_true", help="Run only the software CPU profile in display-modes.")
    runner.add_argument("--output", type=Path, help="Write the run to an empty directory.")
    comparison = commands.add_parser("compare", help="Compare benchmark.json files or run folders")
    comparison.add_argument("baseline", type=Path)
    comparison.add_argument("candidate", type=Path)
    comparison.add_argument("--output", type=Path, help="Write the comparison to an empty directory.")
    comparison.add_argument("--update-report", type=Path, help="Refresh the machine comparison in an existing release HTML report.")
    args = parser.parse_args()
    try:
        if args.command == "run" and os.name != "nt":
            raise ValueError("The Atlas renderer benchmarks require Windows.")
        return run(args) if args.command == "run" else compare(args)
    except (OSError, ValueError, RuntimeError) as error:
        print(error, file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
