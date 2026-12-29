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


def verify(root=ROOT, directory=None, pr=None, proposed=None):
    sdk = ET.parse(root / "build/Nina.props")
    props = ET.parse(root / "build/Plugin.props")
    stable, beta, nightly = [sdk.findtext(".//" + key) for key in
                             ("NinaPackageVersion", "NinaBetaTarget", "NinaNightlyTarget")]
    require(all(re.fullmatch(r"\d+\.\d+\.\d+\.\d+", v) for v in (stable, beta, nightly)), "Use full host versions")
    release = props.findtext(".//Version")
    require(props.findtext(".//MinimumNinaVersion") == stable, "SDK and assembly minimum differ")
    locked = json.loads(read(root / "build/qualification/packages.lock.json"))["dependencies"]
    for group in locked.values():
        require(group["NINA.Plugin"]["resolved"] == stable, "Locked NINA.Plugin version differs")
    minimum = f"Requires N.I.N.A. {stable} or later on Windows x64."
    channels = [("Stable 3.2", stable), ("Beta 3.2 HF1 RC2", beta), ("Nightly 75", nightly)]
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
    rows = re.findall(r"^\| ([^|]+?) \| ([\d.]+) \| ([^|]+?) \|$", surfaces["release notes"], re.M)
    require([(label, v) for label, v, status in rows] == channels, "Incorrect qualification matrix")
    if directory:
        base = directory / f"UnphasedNina.{release}"
        manifest = Path(str(base) + ".manifest.json").read_bytes()
        meta = json.loads(manifest)
        require(version(meta["MinimumApplicationVersion"]) == stable and version(meta["Version"]) == release,
                "Generated manifest minimum or plugin version differs")
        check_text("generated description", meta["Descriptions"]["LongDescription"], minimum, targets)
        check_text("generated notes", read(Path(str(base) + "-notes.md")), minimum, targets)
        require(hashlib.sha256(Path(str(base) + ".zip").read_bytes()).hexdigest() ==
                meta["Installer"]["Checksum"].lower(), "Installer checksum mismatch")
        if pr:
            verify_catalogue(pr, proposed, manifest, meta, minimum, targets)
    print(minimum, targets)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path)
    parser.add_argument("--pr", type=Path, help="Local gh pr view JSON with title,body,files")
    parser.add_argument("--proposed", type=Path, help="Exact manifest.json from the PR head")
    args = parser.parse_args()
    if bool(args.pr) != bool(args.proposed) or (args.pr and not args.directory):
        parser.error("Catalogue review requires --directory, --pr and --proposed together")
    verify(directory=args.directory, pr=json.loads(read(args.pr)) if args.pr else None,
           proposed=args.proposed.read_bytes() if args.proposed else None)
