# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
from pathlib import Path
import contextlib
import io
import hashlib
import json
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
from test_summary import report


class SummaryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def suite(self, suite, passed=1, failed=0, conditional=0, explicit=0):
        folder = self.root / suite
        folder.mkdir()
        run = ET.Element("test-run", passed=str(passed), failed=str(failed),
                         skipped=str(conditional + explicit), result="Failed" if failed else "Passed")
        for count, result, label in [(passed, "Passed", ""), (failed, "Failed", ""),
                                     (conditional, "Skipped", "Ignored"), (explicit, "Skipped", "Explicit")]:
            for i in range(count):
                case = ET.SubElement(run, "test-case", result=result, fullname=f"{suite}.Case({i})", label=label)
                if label:
                    ET.SubElement(ET.SubElement(case, "reason"), "message").text = "Requires <fixture>"
        if conditional and not failed:
            run.set("result", "Skipped")
            run.set("label", "Ignored")
        run.set("total", str(len(run)))
        ET.ElementTree(run).write(folder / "results.xml")

    def test_failure_diagnostics(self):
        self.suite("Plugin", failed=22)
        path = self.root / "Plugin/results.xml"
        path.write_text(path.read_text().replace("(0)", "(private)"))
        text, ok = report(self.root, "failure")
        self.assertFalse(ok)
        self.assertEqual(text.count("Plugin.Case"), 20)
        self.assertNotIn("private", text)

    def test_timings_exclude_skips_and_arguments(self):
        self.suite("Plugin", passed=12, explicit=1)
        path = self.root / "Plugin/results.xml"
        xml = ET.parse(path)
        for i, case in enumerate(xml.iter("test-case")):
            case.set("duration", str(i))
            case.set("fullname", f"Example.Test{i}(hidden)")
        xml.write(path)
        with contextlib.redirect_stderr(io.StringIO()):
            text, ok = report(self.root, "failure")
        self.assertFalse(ok)
        timings = text.split("Slowest executed cases")[1].split("</details>")[0]
        self.assertEqual(timings.count("Example.Test"), 10)
        self.assertLess(timings.index("Test11"), timings.index("Test2"))
        self.assertNotIn("hidden", timings)
        self.assertNotIn("Test12", timings)

    def test_reference_counts(self):
        self.suite("Core", 59, explicit=1)
        self.suite("Plugin", 494, conditional=2, explicit=114)
        (self.root / "package-profile.txt").write_text("Medium")
        for folder, index in (("Bridge", 0), ("Medium", 1)):
            self.suite(folder)
            path = self.root / folder / "results.xml"
            path.write_text(path.read_text().replace(f"{folder}.Case(0)", "Core.Case(0)" if index == 0 else "Plugin.Case(1)"))
        text, ok = report(self.root, "success")
        self.assertTrue(ok)
        self.assertIn("| **Total** | 553 | 0 | 2 | 115 |", text)
        self.assertIn("Requires &lt;fixture&gt;", text)
        self.assertIn("Explicit opt-in remaining (113)", text)
        self.assertIn("16K JPEG", text)
        name = "UnphasedNina.1.2.3.4.zip"
        (self.root / name).write_bytes(b"fixture")
        record = dict(Tag="v1.2.3.4", CacheProfile="Medium", PluginCommit="a"*40, CoreCommit="b"*40,
                      AssetsSHA256={name: hashlib.sha256(b"fixture").hexdigest()})
        (self.root / "test.provenance.json").write_text(json.dumps(record))
        text, ok = report(self.root, "success", self.root, "a"*40)
        self.assertTrue(ok)
        self.assertIn("unphased-core/commit/" + "b"*40, text)
        self.assertIn(record["AssetsSHA256"][name], text)
        with contextlib.redirect_stderr(io.StringIO()):
            self.assertFalse(report(self.root, "success", self.root, "c"*40)[1])
            (self.root / name).write_bytes(b"changed")
            self.assertFalse(report(self.root, "success", self.root)[1])
        (self.root / "package-profile.txt").write_text("Base")
        text, ok = report(self.root, "success")
        self.assertTrue(ok)
        self.assertNotIn("16K JPEG", text)
        self.assertIn("Explicit opt-in remaining (114)", text)

    def test_missing_package_evidence(self):
        self.suite("Core")
        self.suite("Plugin")
        self.assertFalse(report(self.root, "success")[1])
        (self.root / "package-profile.txt").write_text("Medium")
        with self.assertRaisesRegex(ValueError, "Missing package result"):
            report(self.root, "success")

    def test_fully_ignored_suite_is_not_success(self):
        self.suite("Core", 0, conditional=2)
        self.suite("Plugin")
        self.assertFalse(report(self.root, "success")[1])

    def test_failed_case(self):
        self.suite("Core", failed=1)
        self.suite("Plugin")
        text, ok = report(self.root, "success")
        self.assertFalse(ok)
        self.assertIn("| **Total** | 2 | 1 | 0 | 0 |", text)

    def test_interruption_and_missing_results(self):
        self.suite("Core")
        for data in (None, "<test-run", '<test-run total="1"/>'):
            if data:
                folder = self.root / "Plugin"
                folder.mkdir(exist_ok=True)
                (folder / "results.xml").write_text(data)
            with contextlib.redirect_stderr(io.StringIO()):
                text, ok = report(self.root, "success")
            self.assertFalse(ok)
            self.assertIn("Incomplete", text)
            self.assertNotIn("**Total**", text)

    def test_non_test_failure_with_passing_xml(self):
        self.suite("Core", 3)
        self.suite("Plugin", 5)
        for status in ("failure", "cancelled"):
            text, ok = report(self.root, status)
            self.assertFalse(ok)
            self.assertIn("failed or stopped", text)
            self.assertIn("| **Total** | 8 | 0 | 0 | 0 |", text)


if __name__ == "__main__":
    unittest.main()
