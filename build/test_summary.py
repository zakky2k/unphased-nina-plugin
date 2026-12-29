# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Render native NUnit results without inferring test selection from console output."""
from collections import Counter
import hashlib
import html
import json
import re
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

SUITES = ("Core", "Plugin")
COLUMNS = ("Passed", "Failed", "Conditional skips", "Explicit opt-in")


def read_suite(run):
    counts = Counter()
    details = []
    for case in run.iter("test-case"):
        result = case.attrib["result"]
        if result == "Failed":
            details.append((result, case.attrib["fullname"].split("(")[0], ""))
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


def package_summary(folder, sha, profile):
    files = list(folder.glob("*.provenance.json"))
    if len(files) != 1:
        raise ValueError("Expected one provenance record")
    record = json.loads(files[0].read_text(encoding="utf-8-sig"))
    tag = record["Tag"]
    if not re.fullmatch(r"v\d+(?:\.\d+){3}", tag) or record["CacheProfile"] != profile:
        raise ValueError("Unexpected package version or profile")
    if sha and record["PluginCommit"] != sha:
        raise ValueError("Unexpected plugin commit")
    lines = [f"## {tag} · {profile}", ""]
    for key, repo in (("Plugin", "unphased-nina-plugin"), ("Core", "unphased-core")):
        commit = record[key + "Commit"]
        if not re.fullmatch("[0-9a-f]{40}", commit):
            raise ValueError("Invalid source revision")
        lines.append(f"- [{key} {commit}](https://github.com/zakky2k/{repo}/commit/{commit})")
    name = f"UnphasedNina.{tag[1:]}.zip"
    with (folder / name).open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if digest != record["AssetsSHA256"][name].lower():
        raise ValueError("Installer digest mismatch")
    return lines + [f"- `{name}` · SHA-256 `{digest}`", ""]


def report(directory, status, release=None, sha=None):
    lines = ["## Default NUnit suites", "", "| Suite | " + " | ".join(COLUMNS) + " |",
             "| --- | ---: | ---: | ---: | ---: |"]
    timings = []
    durations = []
    overall = Counter()
    details = []
    complete = True
    success = status == "success"
    for suite in SUITES:
        try:
            files = list((directory / suite).glob("*.xml"))
            if len(files) != 1:
                raise ValueError("Expected one NUnit file")
            run = ET.parse(files[0]).getroot()
            counts, outcomes, passed = read_suite(run)
        except (ValueError, KeyError, ET.ParseError, OSError) as exc:
            print(f"{suite} results unavailable: {exc}", file=sys.stderr)
            lines.append(f"| {suite} (unavailable) | — | — | — | — |")
            complete = False
            continue
        lines.append(row(suite, counts))
        overall.update(counts)
        details.extend(outcomes)
        for case in run.iter("test-case"):
            seconds = case.get("duration", "")
            if case.get("result") != "Skipped" and re.fullmatch(r"[0-9]+(?:\.[0-9]+)?", seconds):
                method = case.attrib["fullname"].split("(")[0]
                durations.append((float(seconds), suite, method))
        duration = run.get("duration", "")
        if re.fullmatch(r"[0-9]+(?:\.[0-9]+)?", duration):
            timings.append(f"{suite} {float(duration):.2f} s")
        success &= passed
    if complete:
        lines.append(row("**Total**", overall))
    else:
        lines.extend(["", "**Incomplete results.** Check the stage logs before comparing totals."])
    if timings:
        lines.extend(["", "NUnit duration · " + " · ".join(timings)])
    if durations:
        lines.extend(["", "<details><summary>Slowest executed cases (up to 10)</summary>", "<pre>"])
        for seconds, suite, name in sorted(durations, reverse=True)[:10]:
            lines.append(f"{seconds:8.2f} s  {suite}  " + html.escape(" ".join(name.split())[:300]))
        lines.extend(["</pre>", "</details>"])
    failures = [name for kind, name, _ in details if kind == "Failed"]
    if failures:
        lines.extend(["", "### Failed tests (first 20)", "", "<pre>"])
        lines.extend(html.escape(" ".join(name.split())[:300]) for name in failures[:20])
        lines.append("</pre>")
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
            run = ET.parse(files[0]).getroot()
            case, _, passed = read_suite(run)
            name = run.find(".//test-case").attrib["fullname"]
            matches = [d for d in details if d[:2] == ("Explicit opt-in", name)]
            if not passed or case.total() != 1 or len(matches) != 1:
                raise ValueError(f"Unverified package case for {folder}")
            details.remove(matches[0])
            lines.append(f"- Passed — {label}")
        lines.extend(["", "These cases ran after packaging and are included in the default opt-in column above."])
    else:
        lines.extend(["", "Installer checks are unconfirmed."])
        success = False
    if success and complete and release is not None:
        try:
            lines[:0] = package_summary(release, sha, value)
        except (ValueError, KeyError, TypeError, AttributeError, OSError) as exc:
            print(f"Package verification failed: {exc}", file=sys.stderr)
            lines.insert(0, "**Package verification failed.** Check the provenance and installer.\n")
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
    directory = Path(sys.argv[1])
    markdown, ok = report(directory, os.environ.get("CHECKS_STATUS", "success"),
                          directory.parent.parent / "release", os.environ.get("GITHUB_SHA"))
    if len(sys.argv) == 3:
        Path(sys.argv[2]).write_text(markdown, encoding="utf-8")
    if target := os.environ.get("GITHUB_STEP_SUMMARY"):
        with open(target, "a", encoding="utf-8") as output:
            output.write(markdown)
    else:
        sys.stdout.buffer.write(markdown.encode("utf-8"))
    sys.exit(0 if ok else 1)
