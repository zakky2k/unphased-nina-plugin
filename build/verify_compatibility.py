# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Compare current release surfaces. Historical releases retain their original host versions."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FIELDS = ("Major", "Minor", "Patch", "Build")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path):
    return path.read_text(encoding="utf-8-sig")


def version(value):
    return ".".join(str(value[k]) for k in FIELDS)


def check_text(label, text, minimum, targets):
    for line in (minimum, targets):
        require(text.count(line) == 1, f"{label} must contain exactly one copy of {line}")
    require(text.count("Qualification targets include ") == 1, f"Conflicting targets in {label}")
    # Restrict current claims to the declared builds. Archived promotions can have
    # their original Nightly labels, drawn from the authenticated manifest.
    for claim in re.findall(r"\bnightly\s*(?:build\s*)?#?\d+", text, re.I):
        require(claim in targets, f"Undeclared Nightly build in {label}")
    # Disallow additional conflicting requirements and stale channel-specific builds.
    require(text.count("Requires N.I.N.A.") == 1, f"Conflicting minimum in {label}")
    for host in re.findall(r"\b3\.\d+\.\d+\.\d+\b", text):
        require(host in re.findall(r"\b3\.\d+\.\d+\.\d+\b", targets), f"Unexpected host {host} in {label}")


def verify_catalogue(pr, proposed, manifest, meta, minimum, targets):
    name = meta["Name"]
    host = version(meta["MinimumApplicationVersion"])
    release = version(meta["Version"])
    path = f"manifests/{name[0].lower()}/{name}/{host}/{release}/manifest.json"
    require([f["path"] for f in pr["files"]] == [path], f"Expected only {path}")
    require(proposed == manifest, "Catalogue file differs from the qualified manifest")
    require(name in pr["title"] and re.findall(r"\b\d+\.\d+\.\d+\.\d+\b", pr["title"]) == [release]
            and ("Beta" in pr["title"]) == (meta.get("Channel") == "Beta"), "PR title/version/channel mismatch")
    check_text("PR body", pr["body"], minimum, targets)
    require(meta["Installer"]["Checksum"].lower() in pr["body"].lower(), "Missing installer SHA-256 in PR")


def check_matrix(label, text, channels, final=False):
    rows = re.findall(r"^\| ([^|\n]+?) \| ([\d.]+) \| ([^|\n]+?) \|$", text, re.M)
    require([(name, build) for name, build, _ in rows] == channels, f"Incorrect qualification matrix in {label}")
    for name, build, status in rows:
        require(status == "Passed" or (not final and status == "Pending host verification"),
                f"{label} needs a passing result for {name} {build}")


def check_results(results, channels, checksum):
    """Match the operator's installed-host record to this ZIP, independently of draft notes."""
    require(isinstance(results, list), "Expected installed-host results")
    expected = dict(channels)
    seen = set()
    for row in results:
        require(isinstance(row, dict), "Invalid host result")
        channel = row.get("channel")
        require(isinstance(channel, str) and channel in expected and channel not in seen,
                f"Unexpected or duplicate host result for {channel}")
        require(row.get("version") == expected[channel] and row.get("status") == "passed"
                and row.get("installerSha256") == checksum
                and isinstance(row.get("evidence"), str) and row["evidence"].strip(),
                f"Missing pass, host evidence or matching installer for {channel}")
        seen.add(channel)
    require(seen == set(expected), "Missing required installed-host results")


def verify(root=ROOT, directory=None, pr=None, proposed=None, results=None):
    require(results is None or directory, "Installed-host results require the release directory")
    require(pr is None or (directory and proposed and results is not None),
            "Catalogue review requires the proposed manifest and installed-host results")
    sdk = ET.parse(root / "build/Nina.props")
    props = ET.parse(root / "build/Plugin.props")
    minimum_host, stable, beta, nightly = [sdk.findtext(".//" + key) for key in
                                         ("NinaPackageVersion", "NinaStableTarget",
                                          "NinaBetaTarget", "NinaNightlyTarget")]
    versions = [minimum_host, stable, beta]
    if nightly:
        versions.append(nightly)
    require(nightly is not None and all(re.fullmatch(r"[0-9]+(?:\.[0-9]+){3}", v or "") for v in versions),
            "Use full host versions or an empty Nightly target")
    release = props.findtext(".//Version")
    require(props.findtext(".//MinimumNinaVersion") == minimum_host, "SDK and assembly minimum differ")
    locked = json.loads(read(root / "build/qualification/packages.lock.json"))["dependencies"]
    for group in locked.values():
        require(group["NINA.Plugin"]["resolved"] == minimum_host, "Locked NINA.Plugin version differs")
    minimum = f"Requires N.I.N.A. {minimum_host} or later on Windows x64."
    stable_line = ".".join(stable.split(".")[:2])
    channels = [(f"Stable {stable_line}", stable), ("Beta 3.2 HF1 RC2", beta)]
    if minimum_host != stable:
        channels.insert(0, ("Minimum", minimum_host))
    if nightly:
        channels.append(("Nightly", nightly))
    targets = "Qualification targets include " + ", ".join(f"{label} ({v})" for label, v in channels) + "."
    about = ET.parse(root / "src/UnphasedNina/Features/settings/Resources.xaml")
    sections = [node for node in about.iter() if node.get("Header") == "ABOUT"]
    require(len(sections) == 1, "Missing About section")
    surfaces = {
        "About": "\n".join(node.get("Text", "") for node in sections[0].iter()),
        "plugin listing": props.findtext(".//PluginLongDescription"),
        "README": read(root / "README.md"),
        "host verification": read(root / "docs/PLUGIN-VERIFICATION.md").split("## Historical results")[0],
        "release notes": read(root / f"docs/releases/{release}.md"),
    }
    for label, text in surfaces.items():
        check_text(label, text, minimum, targets)
    check_matrix("release notes", surfaces["release notes"], channels, final=results is not None)
    if directory:
        base = directory / f"UnphasedNina.{release}"
        manifest = Path(str(base) + ".manifest.json").read_bytes()
        meta = json.loads(manifest)
        require(version(meta["MinimumApplicationVersion"]) == minimum_host and version(meta["Version"]) == release,
                "Generated manifest minimum or plugin version differs")
        check_text("generated description", meta["Descriptions"]["LongDescription"], minimum, targets)
        notes = read(Path(str(base) + "-notes.md"))
        check_text("generated notes", notes, minimum, targets)
        check_matrix("generated notes", notes, channels, final=results is not None)
        require(notes.startswith(surfaces["release notes"].strip() + "\n"), "Generated notes differ from source")
        checksum = hashlib.sha256(Path(str(base) + ".zip").read_bytes()).hexdigest()
        require(checksum == meta["Installer"]["Checksum"].lower(), "Installer checksum mismatch")
        if results is not None:
            check_results(results, channels, checksum)
        if pr is not None:
            verify_catalogue(pr, proposed, manifest, meta, minimum, targets)
    print(minimum, targets)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path)
    parser.add_argument("--results", type=Path, help="Local installed-host results for final qualification")
    parser.add_argument("--pr", type=Path, help="Local gh pr view JSON with title,body,files")
    parser.add_argument("--proposed", type=Path, help="Exact manifest.json from the PR head")
    args = parser.parse_args()
    if bool(args.pr) != bool(args.proposed) or (args.pr and not args.results) or (args.results and not args.directory):
        parser.error("Final checks need --directory and --results. Catalogue review also needs --pr and --proposed.")
    results = json.loads(read(args.results)) if args.results else None
    if args.results and not isinstance(results, list):
        parser.error("Expected an array of installed-host results")
    verify(directory=args.directory, pr=json.loads(read(args.pr)) if args.pr else None,
           proposed=args.proposed.read_bytes() if args.proposed else None,
           results=results)
