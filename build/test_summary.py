# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Render native NUnit results without inferring test selection from console output."""
from collections import Counter
import html
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

SUITES = ("Core", "Plugin")
COLUMNS = ("Passed", "Failed", "Conditional skips", "Explicit opt-in")


def read_suite(path):
    run = ET.parse(path).getroot()
    counts = Counter()
    details = []
    for case in run.iter("test-case"):
        result = case.attrib["result"]
        if result == "Skipped":
            explicit = case.get("label") == "Explicit" or case.get("runstate") == "Explicit"
            result = "Explicit opt-in" if explicit else "Conditional skips"
            reason = case.findtext("reason/message") or next(
                (p.get("value") for p in case.findall("properties/property")
                 if p.get("name") == "_SKIPREASON"), None)
            details.append((result, case.attrib["fullname"], reason or "No reason recorded"))
        if result not in COLUMNS:
            raise ValueError(f"Unexpected NUnit outcome {result}")
        counts[result] += 1
    totals = (counts["Passed"], counts["Failed"],
              counts["Conditional skips"] + counts["Explicit opt-in"], counts.total())
    if (run.tag != "test-run" or not counts or
            totals != tuple(int(run.attrib[k]) for k in ("passed", "failed", "skipped", "total"))):
        raise ValueError("Incomplete or inconsistent NUnit results")
    # NUnit may label a whole run Skipped/Ignored when only some cases
    # called Assert.Ignore. Require completed cases and successful runner status.
    ignored = (run.get("result") == "Skipped" and run.get("label") == "Ignored"
               and counts["Conditional skips"] > 0)
    passed = (run.get("result") == "Passed" or ignored) and counts["Passed"] > 0
    return counts, details, passed and not counts["Failed"]


def row(name, counts):
    return "| " + " | ".join([name, *(str(counts[k]) for k in COLUMNS)]) + " |"


def report(directory, status):
    lines = ["## Default NUnit suites", "", "| Suite | " + " | ".join(COLUMNS) + " |",
             "| --- | ---: | ---: | ---: | ---: |"]
    overall = Counter()
    details = []
    complete = True
    success = status == "success"
    for suite in SUITES:
        try:
            files = list((directory / suite).glob("*.xml"))
            if len(files) != 1:
                raise ValueError("Expected one NUnit file")
            counts, skipped, passed = read_suite(files[0])
        except (ValueError, KeyError, ET.ParseError, OSError) as exc:
            print(f"{suite} results unavailable: {exc}", file=sys.stderr)
            lines.append(f"| {suite} (unavailable) | — | — | — | — |")
            complete = False
            continue
        lines.append(row(suite, counts))
        overall.update(counts)
        details.extend(skipped)
        success &= passed
    if complete:
        lines.append(row("**Total**", overall))
    else:
        lines.extend(["", "**Incomplete results.** Check the stage logs before comparing totals."])
    if not success:
        lines.extend(["", "**Validation failed or stopped.** Counts cover recorded tests only."])
    lines.extend(["", "Explicit tests require a separate opt-in and are excluded from runner totals.",
                  "See the Core and plugin test steps for full logs."])
    profile = directory / "package-profile.txt"
    if profile.is_file() and complete:
        value = profile.read_text(encoding="utf-8-sig").strip()
        names = {"Bridge": "Native terrain interface"}
        if value == "Medium":
            names["Medium"] = "16K JPEG, offline recipe, elevation and shadow rendering"
        if value not in ("Base", "Medium"):
            raise ValueError("Invalid package profile")
        lines.extend(["", "## Extracted installer checks", ""])
        for folder, label in names.items():
            files = list((directory / folder).glob("*.xml"))
            if len(files) != 1:
                raise ValueError(f"Missing package result for {folder}")
            case, _, passed = read_suite(files[0])
            name = ET.parse(files[0]).find(".//test-case").attrib["fullname"]
            matches = [d for d in details if d[:2] == ("Explicit opt-in", name)]
            if not passed or case.total() != 1 or len(matches) != 1:
                raise ValueError(f"Unverified package case for {folder}")
            details.remove(matches[0])
            lines.append(f"- Passed — {label}")
        lines.extend(["", "These cases ran after packaging and are included in the default opt-in column above."])
    else:
        lines.extend(["", "Installer checks are unconfirmed."])
        success = False
    for kind in COLUMNS[2:]:
        items = [(name, reason) for category, name, reason in details if category == kind]
        if items:
            lines.extend(["", f"<details><summary>{kind} remaining ({len(items)})</summary>", "<pre>"])
            for name, reason in items:
                lines.append(html.escape(" ".join(f"{name} — {reason}".split())[:500]))
            lines.extend(["</pre>", "</details>"])
    return "\n".join(lines) + "\n", complete and success


if __name__ == "__main__":
    markdown, ok = report(Path(sys.argv[1]), os.environ.get("CHECKS_STATUS", "success"))
    if target := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(target, "a", encoding="utf-8") as output:
            output.write(markdown)
    else:
        sys.stdout.buffer.write(markdown.encode("utf-8"))
    sys.exit(0 if ok else 1)
