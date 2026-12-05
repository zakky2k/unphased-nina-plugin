# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

from copy import deepcopy
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from history import anchor_jobs, archive, group_runs, load_run, report_lock, saved_runs, write_json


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


if __name__ == "__main__":
    unittest.main()
