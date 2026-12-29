"""Offline publication policy. No credentials, network adapter or shell execution.

The caller supplies independently authenticated run/approval information and a
transport. Only recording transports are provided. Never take approval, controls
or run origin from a release artifact.
"""
from dataclasses import dataclass
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
from zipfile import ZipFile, ZIP_STORED


REPOSITORY = "zakky2k/unphased-nina-plugin"
WORKFLOW = ".github/workflows/windows.yml"


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def digest(data):
    return sha256(data).hexdigest().upper()


def names(tag):
    require(re.fullmatch(r"v(?:0|[1-9][0-9]*)(?:[.](?:0|[1-9][0-9]*)){3}", tag)
            and max(map(int, tag[1:].split("."))) <= 65534, "version")
    base = "UnphasedNina." + tag[1:]
    return tuple(base + suffix for suffix in
                 (".zip", ".manifest.json", "-notes.md"))


def bundle(directory, output):
    """Prepare a separate, flat, allow-listed transport archive without symbols."""
    record, = directory.glob("*.provenance.json")
    proof = json.loads(record.read_text(encoding="utf-8-sig"))
    files = names(proof["Tag"])
    require(set(files) == set(proof["AssetsSHA256"]), "asset inventory")
    require(not any(directory.glob("*-source.zip")), "obsolete source archive")
    with ZipFile(output, "x", ZIP_STORED) as archive:
        for name in files:
            path = directory / name
            require(path.is_file() and not path.is_symlink(), "invalid asset")
            data = path.read_bytes()
            require(digest(data) == proof["AssetsSHA256"][name], "asset digest")
            archive.writestr(name, data)
    inspect_bundle(output.read_bytes(), proof["Tag"], proof["AssetsSHA256"], proof["Channel"],
                   proof["PluginCommit"], proof["CoreCommit"])


@dataclass(frozen=True)
class Run:
    repository: str
    workflow: str
    event: str
    ref: str
    commit: str
    run: int
    attempt: int
    artifact: int
    artifact_digest: str
    passed: bool  # For the active tag run, this means its verification job passed.


def check_run(run, proof, event, ref):
    require(run.repository == REPOSITORY and run.workflow == WORKFLOW
            and run.event == proof["Event"] == event and run.ref == proof["Ref"] == ref
            and run.commit == proof["PluginCommit"] and run.passed is True
            and type(run.attempt) is int and run.attempt > 0 and proof["Attempt"] == str(run.attempt)
            and run.run > 0 and str(run.run) == proof["Run"] and run.artifact > 0
            and re.fullmatch("[0-9a-f]{64}", run.artifact_digest), "run identity")


@dataclass(frozen=True)
class Review:
    candidate: Run
    tagged: Run
    tag_object: str
    tag: str
    channel: str
    core: str
    core_version: str
    package: str
    hashes: tuple
    bundle_digest: str
    latest: bool
    notes: str


def check_sources(installer, text, plugin, core):
    require(all(re.fullmatch("[0-9a-f]{40}", sha) for sha in (plugin, core)), "source commits")
    plugin_url = f"https://github.com/{REPOSITORY}/tree/{plugin}"
    core_url = f"https://github.com/zakky2k/unphased-core/tree/{core}"
    footer = f"Source code (MPL-2.0) · [Plugin]({plugin_url}) · [Core]({core_url})\n"
    require(text.endswith("\n\n" + footer) and "-source.zip" not in text, "source links in notes")
    expected = f"Unphased Nights source code (MPL-2.0)\nPlugin {plugin_url}\nCore {core_url}\n"
    with ZipFile(BytesIO(installer)) as archive:
        entries = [item for item in archive.infolist() if item.filename.casefold() == "source.txt"]
        require(len(entries) == 1 and entries[0].filename == "SOURCE.txt"
                and entries[0].file_size == len(expected.encode())
                and archive.read(entries[0]) == expected.encode(), "installer source links")


def inspect_bundle(data, tag, hashes, channel, plugin, core):
    files = names(tag)
    require(set(files) == set(hashes), "asset inventory")
    with ZipFile(BytesIO(data)) as archive:
        require(sorted(archive.namelist()) == sorted(files), "bundle inventory")
        # No extraction or execution. Only flat, stored entries are supported.
        require(all(item.compress_type == ZIP_STORED for item in archive.infolist()),
                "unexpected compression")
        assets = {name: archive.read(name) for name in files}
    require({k: digest(v) for k, v in assets.items()} == hashes, "digest")
    installer, manifest, notes = files
    url = "https://github.com/" + REPOSITORY
    base = f"{url}/releases/download/{tag}/"
    m = json.loads(assets[manifest])
    require(m["Repository"] == m["Homepage"] == url
            and m["ChangelogURL"] == base + notes
            and m["Installer"]["URL"] == base + installer
            and m["Installer"]["ChecksumType"] == "SHA256"
            and m["Installer"]["Checksum"].upper() == hashes[installer]
            and ".".join(str(m["Version"][k]) for k in ("Major", "Minor", "Patch", "Build")) == tag[1:],
            "distribution")
    require((channel == "Beta" and m.get("Channel") == "Beta")
            or (channel == "Release" and "Channel" not in m), "channel")
    text = assets[notes].decode("utf-8")
    require(text.startswith(f"# Unphased Nights {tag[1:]}\n\n"), "notes")
    check_sources(assets[installer], text, plugin, core)
    return assets


def review(candidates, tagged, source, target, tag_object, data, pin, latest=False):
    """Called after artifact transport authentication and the PowerShell checks."""
    require(len(candidates) == 1, "expected exactly one candidate")
    candidate = candidates[0]
    tag, channel = target["Tag"], target["Channel"]
    check_run(candidate, source, "workflow_dispatch", "refs/heads/main")
    check_run(tagged, target, "push", "refs/tags/" + tag)
    require(candidate.run != tagged.run and candidate.artifact != tagged.artifact,
            "separate runs")
    require(all(re.fullmatch("[0-9a-f]{40}", value)
                for value in (tag_object, tagged.commit, target["CoreCommit"])), "source identity")
    require(all(source[key] == target[key] for key in
                ("Tag", "Channel", "PluginCommit", "CoreCommit", "CoreVersion",
                 "CorePackageSHA512", "CacheProfile", "CacheSourceSHA256", "BuildInputsSHA256", "AssetsSHA256")), "evidence mismatch")
    require((target["CoreCommit"], target["CoreVersion"]) == pin
            and target["CorePackageSHA512"], "Core pin")
    require(type(latest) is bool and (not latest or channel == "Release"), "latest")
    assets = inspect_bundle(data, tag, target["AssetsSHA256"], channel, tagged.commit, pin[0])
    return Review(candidate, tagged, tag_object, tag, channel, *pin, target["CorePackageSHA512"],
                  tuple(sorted(target["AssetsSHA256"].items())), digest(data), latest,
                  assets[names(tag)[-1]].decode("utf-8"))


def publish(plan, data, transport):
    """Under exclusive publication lock. No retries, replacement or tag operations."""
    require(digest(data) == plan.bundle_digest, "bundle digest")
    assets = inspect_bundle(data, plan.tag, dict(plan.hashes), plan.channel, plan.tagged.commit, plan.core)
    require(assets[names(plan.tag)[-1]].decode("utf-8") == plan.notes, "notes mismatch")
    require(plan.channel == "Release" or not plan.latest, "latest")
    expected = dict(tag_name=plan.tag, name="Unphased Nights " + plan.tag,
                    body=plan.notes, prerelease=plan.channel == "Beta")

    def preflight():
        require(transport.approved_review() == plan, "approval")
        require(transport.controls_verified() is True, "controls")
        require(transport.runs() == (plan.candidate, plan.tagged), "run changed")
        require(transport.refs(plan.tag) ==
                (plan.tagged.commit, plan.tag_object, plan.tagged.commit), "ref changed")

    preflight()
    if plan.latest:
        previous = transport.latest_tag()
        if previous is not None:
            names(previous)
            require(tuple(map(int, previous[1:].split("."))) <
                    tuple(map(int, plan.tag[1:].split("."))), "version must advance")
    require(transport.releases(plan.tag) == [], "conflicting release")
    draft = transport.create(dict(expected, draft=True))
    require(type(draft) is int and draft > 0, "missing draft ID")
    transport.record_draft(draft)
    for name, content in assets.items():
        transport.upload(draft, name, content)
    result = transport.read(draft)
    require(result["id"] == draft and result["draft"] is True
            and all(result[k] == v for k, v in expected.items()), "draft metadata")
    require(sorted(result["assets"]) == sorted(assets), "draft inventory")
    for name, value in plan.hashes:
        require(digest(transport.download(draft, name)) == value, "draft content")
    preflight()
    require(transport.releases(plan.tag) == [draft], "concurrent release")
    transport.update(draft, {"draft": False, "make_latest": str(plan.latest).lower()})
    return draft


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Prepare an offline publication bundle")
    parser.add_argument("directory", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    bundle(args.directory, args.output)
    print("Bundle SHA256", digest(args.output.read_bytes()))
