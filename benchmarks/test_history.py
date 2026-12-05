# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

from copy import deepcopy
from pathlib import Path
import runpy
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from history import (MANAGED_CAPTURE, anchor_jobs, archive, group_runs, load_run, report_lock, retention_window,
                     run_folder, run_key, saved_runs, write_json)
from kaguya_coverage import footprint_area
from presentation import display_panel


def capture(minute, times, host="Host", inputs="bundle"):
    return {
        "format": 1,
        "started": f"2026-12-05T12:{minute:02}:00+01:00",
        "finished": f"2026-12-05T12:{minute:02}:30+01:00",
        "sourceHash": "renderer",
        "profile": "portable",
        "machine": {"name": host, "hardware": {"cpu": [{"Name": "CPU"}], "gpu": [{"Name": "GPU"}], "memoryBytes": 2**34}},
        "conditions": {"label": "Quiet", "defenderRealTime": True, "idle": "reached"},
        "jobs": [{"id": "display-modes", "status": "passed", "inputHash": inputs,
                  "execution": {"gpu": True},
                  "metrics": [{"name": "Photo", "unit": "ms", "median": times[0], "samples": times[1:]}]}],
    }


class BenchmarkHistoryTest(unittest.TestCase):
    def test_equal_weight_for_run_medians_and_duplicate_imports(self):
        first = capture(1, [10, 10])
        second = capture(2, [30, 20, 30, 40])
        with TemporaryDirectory() as directory:
            history = Path(directory)
            with report_lock(history):
                archive(history, first)
                archive(history, deepcopy(first))
                archive(history, second)
            runs = saved_runs(history)
            self.assertEqual(len(runs), 2)
            averaged = group_runs(runs)[0]["workloads"][0]["metrics"][0]
            self.assertEqual(averaged, {"name": "Photo", "unit": "ms", "mean": 20, "runs": 2})

    def test_host_hardware_source_and_background_conditions_split_groups(self):
        original = capture(1, [10, 10])
        other_host = capture(2, [60, 60], host="Other host")
        other_ram = capture(3, [20, 20])
        other_ram["machine"]["hardware"]["memoryBytes"] *= 2
        other_cpu = capture(4, [20, 20])
        other_cpu["machine"]["hardware"]["cpu"][0]["Name"] = "Different CPU"
        other_gpu = capture(5, [20, 20])
        other_gpu["machine"]["hardware"]["gpu"][0]["Name"] = "Different GPU"
        other_source = capture(6, [20, 20])
        other_source["sourceHash"] = "different renderer"
        other_background = capture(7, [20, 20])
        other_background["conditions"]["defenderRealTime"] = False
        other_label = capture(8, [20, 20])
        other_label["conditions"]["label"] = "Interactive"
        changed = [other_host, other_ram, other_cpu, other_gpu, other_source, other_background, other_label]
        self.assertEqual(len(group_runs([original, *changed])), 8)

    def test_selection_uses_matching_workload_and_observed_acceleration(self):
        anchor = capture(1, [10, 10])
        compatible = capture(2, [20, 20])
        different_cache = capture(3, [90, 90], inputs="installed")
        fallback = capture(4, [110, 110])
        fallback["jobs"][0]["execution"]["gpu"] = False
        failed = capture(5, [210, 210])
        failed["jobs"][0]["status"] = "failed"
        runs = [anchor, compatible, different_cache, fallback, failed]
        self.assertEqual(len(group_runs(runs)[0]["workloads"]), 3)
        metric = anchor_jobs(anchor, runs)["display-modes"]["metrics"][0]
        self.assertEqual(metric["mean"], 15)
        self.assertEqual(metric["runs"], 2)

    def test_limit_is_independent_for_hardware_and_acceleration(self):
        cpu = [capture(minute, [minute * 10, minute * 10]) for minute in range(1, 7)]
        for run in cpu:
            run["jobs"][0]["execution"]["gpu"] = False
        gpu = [capture(minute, [minute * 10, minute * 10]) for minute in range(1, 7)]
        different_processor = deepcopy(cpu[0])
        different_processor["machine"]["hardware"]["cpu"][0]["Name"] = "New CPU"
        different_memory = deepcopy(cpu[0])
        different_memory["machine"]["hardware"]["memoryBytes"] *= 2
        different_gpu = deepcopy(cpu[0])
        different_gpu["machine"]["hardware"]["gpu"] = []
        different_cache = deepcopy(cpu[0])
        different_cache["jobs"][0]["inputHash"] = "installed"
        other_categories = [different_processor, different_memory, different_gpu, different_cache]
        retained, expired = retention_window([*cpu, *other_categories, *gpu, deepcopy(cpu[-1])])
        self.assertEqual({run_key(run) for run in expired}, {run_key(cpu[0]), run_key(gpu[0])})
        self.assertEqual(len(retained), 14)
        self.assertTrue(all(run in retained for run in other_categories))
        for anchor in (cpu[0], gpu[0]):
            job = anchor_jobs(anchor, [*cpu, *gpu])["display-modes"]
            self.assertEqual(job["metrics"][0], {"name": "Photo", "unit": "ms", "mean": 40, "runs": 5})

    def test_legacy_and_incomplete_runs(self):
        first, second = capture(1, [10, 10]), capture(2, [20, 20])
        for run in (first, second):
            del run["conditions"]
        self.assertEqual(len(group_runs([first, second])), 2)
        with TemporaryDirectory() as directory:
            manifest = Path(directory) / "benchmark.json"
            del first["finished"]
            write_json(manifest, first)
            with self.assertRaisesRegex(ValueError, "completed benchmark"):
                load_run(manifest)

    def test_cpu_only_display_report_has_overview_and_no_gpu_timing_column(self):
        workload = capture(1, [10, 10])["jobs"][0]
        workload["metrics"] = [
            {"name": f"Photo · Full disk 100% · High shadows · CPU only · {stage}", "unit": "ms", "median": value}
            for stage, value in (("overview", 20), ("settled", 35))
        ]
        page = display_panel(workload)
        self.assertIn("CPU settled, s", page)
        self.assertIn("Overview timings and shadow raster sizes", page)
        self.assertNotIn("GPU enabled settled, s", page)
        self.assertNotIn("GPU compute used", page)

    def test_coverage_area_weights_latitude_and_earth_facing_hemisphere(self):
        near_hemisphere = [(west, north) for west in range(-90, 90, 3) for north in range(-87, 91, 3)]
        moon, near = footprint_area(near_hemisphere)
        self.assertAlmostEqual(moon, .5)
        self.assertAlmostEqual(near, 1)
        self.assertLess(footprint_area([(0, 90)])[0], footprint_area([(0, 3)])[0])


class CaptureStorageTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.runner = runpy.run_path(str(Path(__file__).with_name("lunar-atlas-benchmark.py")))

    def test_existing_named_output_and_repeats_get_fresh_capture_folders(self):
        fresh_folder = self.runner["fresh_folder"]
        with TemporaryDirectory() as directory:
            requested = Path(directory) / "baseline"
            original = fresh_folder(requested, "atlas")
            (original / "benchmark.json").write_text("prior result", encoding="utf-8")
            folders = [fresh_folder(requested, "atlas"), fresh_folder(requested, "atlas"),
                       fresh_folder(requested, "atlas", separate=True)]

            self.assertEqual(original, requested.resolve())
            self.assertEqual(len(set(folders)), 3)
            self.assertTrue(all(folder.parent == original for folder in folders))
            self.assertEqual((requested / "benchmark.json").read_text(encoding="utf-8"), "prior result")

    def test_completed_captures_keep_history_and_trim_only_older_render_previews(self):
        record_history = self.runner["record_history"]
        with TemporaryDirectory() as directory:
            history = Path(directory)
            records = [capture(minute, [minute * 10, minute * 10]) for minute in (1, 2, 3)]
            for index, record in enumerate(records):
                folder = history / "captures" / f"atlas-{index}"
                renders = folder / "render/render/copernicus/bundled/off"
                renders.mkdir(parents=True)
                (folder / MANAGED_CAPTURE).touch()
                (renders / "mask-fine.png").write_bytes(b"preview")
                (folder / "render/render/results.json").write_text("{}", encoding="utf-8")
                (folder / "globe-motion").mkdir()
                (folder / "globe-motion/cpu-shadow.png").write_bytes(b"shadow")
                (folder / "display-modes").mkdir()
                (folder / "display-modes/display-modes.json").write_text("{}", encoding="utf-8")
                (folder / "build.log").write_text("build", encoding="utf-8")
                write_json(folder / "plan.json", {"test": "test plan"})
                write_json(folder / "benchmark.json", record)
            # A result which was already imported can receive the rest of its files later.
            archive(history, records[1])
            unmanaged = history / "captures/atlas-manual"
            unmanaged.mkdir()
            write_json(unmanaged / "benchmark.json", capture(4, [90, 90]))
            busy = history / "captures/atlas-unfinished"
            busy.mkdir()
            (busy / MANAGED_CAPTURE).touch()
            partial = capture(5, [50, 50])
            del partial["finished"]
            write_json(busy / "benchmark.json", partial)
            (busy / "render.png").write_bytes(b"partial")

            runs = record_history(history, [])
            record_history(history, [records[0]])
            self.assertEqual(len(runs), 3)
            self.assertEqual(len(saved_runs(history)), 3)
            self.assertEqual(group_runs(runs)[0]["workloads"][0]["metrics"][0]["mean"], 20)
            expected = (("oldest", run_folder(history, records[0]), False),
                        ("imported", run_folder(history, records[1]) / "capture", True),
                        ("latest", run_folder(history, records[2]), True))
            for label, folder, has_preview in expected:
                with self.subTest(label=label):
                    self.assertTrue((folder / "plan.json").is_file())
                    self.assertTrue((folder / "build.log").is_file())
                    self.assertTrue((folder / "display-modes/display-modes.json").is_file())
                    self.assertTrue((folder / "render/render/results.json").is_file())
                    self.assertEqual((folder / "render/render/copernicus/bundled/off/mask-fine.png").is_file(), has_preview)
                    self.assertEqual((folder / "globe-motion/cpu-shadow.png").is_file(), has_preview)
            html = (run_folder(history, records[1]) / "report.html").read_text(encoding="utf-8")
            self.assertIn("capture/display-modes/display-modes.json", html)
            self.assertIn("Individual runs", (history / "report.html").read_text(encoding="utf-8"))
            self.assertTrue((busy / "render.png").is_file())
            self.assertTrue((unmanaged / "benchmark.json").is_file())

    def test_sixth_capture_removes_managed_files_named_outputs_and_report_entry(self):
        record_history = self.runner["record_history"]
        with TemporaryDirectory() as directory:
            work = Path(directory)
            history = work / "history"
            runs = [capture(minute, [minute, minute]) for minute in range(1, 7)]
            original = work / "named-output"
            original.mkdir()
            write_json(original / "benchmark.json", runs[0])
            (original / "plan.json").write_text("{}", encoding="utf-8")
            output = original / "display-modes"
            output.mkdir()
            (output / "run.log").write_text("benchmark output", encoding="utf-8")
            record_history(history, runs[:1], named_capture=(runs[0], original))
            stored = run_folder(history, runs[0])
            (stored / "capture").mkdir()
            (stored / "capture/preview.png").write_bytes(b"preview")
            (original / "notes.txt").write_text("user file", encoding="utf-8")
            newer = original / "subsequent-run"
            newer.mkdir()
            write_json(newer / "benchmark.json", runs[1])

            remaining = record_history(history, runs[1:])
            self.assertEqual(remaining, list(reversed(runs[1:])))
            self.assertFalse(stored.exists())
            self.assertFalse((original / "benchmark.json").exists())
            self.assertFalse((original / "plan.json").exists())
            self.assertFalse(output.exists())
            self.assertTrue((original / "notes.txt").is_file())
            self.assertEqual(load_run(newer), runs[1])
            self.assertFalse(any((history / ".expired").iterdir()))
            html = (history / "report.html").read_text(encoding="utf-8")
            self.assertNotIn(runs[0]["started"], html)
            self.assertIn(runs[-1]["started"], html)
            self.assertEqual(record_history(history, runs[:1]), remaining)
            self.assertFalse(stored.exists())

    def test_repeat_runs_and_import_a_history_without_double_counting(self):
        run = self.runner["run"]
        report_command = self.runner["report_command"]
        test_machine = capture(1, [10, 10])["machine"]
        with TemporaryDirectory() as directory:
            history = Path(directory) / "results"
            args = SimpleNamespace(output=None, repeat=3, history=history, profile="portable", only=["elevation"],
                                   plan=None, cache=None, overlays=None, wac_source=None, shadow_candidate=None,
                                   conditions="", wait_for_idle=None, display_cpu_only=True)
            with patch.dict(run.__globals__, {"HISTORY": history, "machine_info": lambda: test_machine,
                                             "source_hash": lambda: "source", "run_command": lambda *args: 0,
                                             "fingerprint": lambda *args: ("inputs", {}),
                                             "run_conditions": lambda *args: ({"idle": "unchecked"}, {}),
                                             "measure": lambda *args: {"status": "passed",
                                                                      "metrics": [{"name": "Load", "unit": "ms",
                                                                                   "median": 10, "samples": [10]}]}}):
                self.assertEqual(run(args), 0)
            self.assertEqual(len(saved_runs(history)), 3)
            self.assertFalse(any((history / "captures").iterdir()))
            combined = Path(directory) / "imported"
            args = SimpleNamespace(history=combined, runs=[history, history])
            self.assertEqual(report_command(args), 0)
            self.assertEqual(len(saved_runs(combined)), 3)
            self.assertEqual(group_runs(saved_runs(combined))[0]["workloads"][0]["metrics"][0]["runs"], 3)


if __name__ == "__main__":
    unittest.main()
