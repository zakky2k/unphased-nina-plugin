# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Offline proof of a catalogue-only Beta promotion. Never edits release assets.

Supply independently reviewed hashes, the accepted upstream file at baseRefOid
and the proposed file at headRefOid. This tool cannot authenticate GitHub or
decide whether the upstream maintainer accepted the original submission.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re

from publication import REPOSITORY, names
from verify_compatibility import check_text, require, verify_catalogue, version


def unique_keys(pairs):
    row = dict(pairs)
    require(len(row) == len(pairs), "Duplicate JSON property")
    return row


def stable_manifest(beta):
    """Remove only the final top-level selector emitted by CreateManifest."""
    meta = json.loads(beta, object_pairs_hook=unique_keys)
    require(meta.get("Channel") == "Beta", "Expected a published Beta")
    expected = dict(meta)
    del expected["Channel"]
    stable, count = re.subn(rb',\r?\n  "Channel": "Beta"(?=\r?\n\}(?:\r?\n)?\Z)', b"", beta)
    require(count == 1 and json.loads(stable, object_pairs_hook=unique_keys) == expected,
            "Expected the canonical final Beta selector")
    return stable


def verify(directory, release, manifest_sha256, zip_sha256, notes_sha256, accepted, pr, proposed):
    installer, manifest, notes = names("v" + release)
    beta = (directory / manifest).read_bytes()
    require(hashlib.sha256(beta).hexdigest() == manifest_sha256.lower(), "Reviewed manifest SHA-256 mismatch")
    require(accepted == beta, "Upstream manifest differs from the published Beta")
    stable = stable_manifest(beta)
    meta = json.loads(stable)
    require(meta["Name"] == "Unphased Nights" and meta["Identifier"] == "09572065-E196-4DBA-B954-48F84B351DD1"
            and version(meta["Version"]) == release, "Wrong plugin or version")
    repo = "https://github.com/" + REPOSITORY
    base = f"{repo}/releases/download/v{release}/"
    package = meta["Installer"]
    require(meta["Repository"] == meta["Homepage"] == repo and meta["ChangelogURL"] == base + notes
            and package["URL"] == base + installer and package["Type"] == "ARCHIVE", "Release URLs or installer type")
    with (directory / installer).open("rb") as stream:
        actual = hashlib.file_digest(stream, "sha256").hexdigest()
    require(package["ChecksumType"] == "SHA256" and actual == zip_sha256.lower() == package["Checksum"].lower(),
            "Reviewed ZIP SHA-256 mismatch")

    # Read historical claims from the authenticated manifest, never from a later main.
    minimum = f'Requires N.I.N.A. {version(meta["MinimumApplicationVersion"])} or later on Windows x64.'
    description = meta["Descriptions"]["LongDescription"]
    targets = [line for line in description.splitlines() if line.startswith("Qualification targets include ")]
    require(len(targets) == 1, "Missing or ambiguous qualification targets")
    check_text("published description", description, minimum, targets[0])
    original_notes = (directory / notes).read_bytes()
    require(hashlib.sha256(original_notes).hexdigest() == notes_sha256.lower(), "Reviewed notes SHA-256 mismatch")
    check_text("published notes", original_notes.decode("utf-8-sig"), minimum, targets[0])

    require(all(re.fullmatch("[0-9a-f]{40}", pr[key]) for key in ("baseRefOid", "headRefOid"))
            and pr["baseRefOid"] != pr["headRefOid"], "Expected distinct catalogue base and head revisions")
    require(len(pr["files"]) == 1 and pr["files"][0]["changeType"] == "MODIFIED",
            "Promotion must modify one existing file")
    require(pr["title"] == f"Promote Unphased Nights {release} to Stable", "Expected Stable promotion title")
    verify_catalogue(pr, proposed, stable, meta, minimum, targets[0])
    return hashlib.sha256(stable).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("directory", "accepted", "pr", "proposed"):
        parser.add_argument("--" + name, type=Path, required=True)
    for name in ("version", "manifest-sha256", "zip-sha256", "notes-sha256"):
        parser.add_argument("--" + name, required=True)
    args = parser.parse_args()
    try:
        result = verify(args.directory, args.version, args.manifest_sha256, args.zip_sha256, args.notes_sha256,
                        args.accepted.read_bytes(), json.loads(args.pr.read_bytes(), object_pairs_hook=unique_keys),
                        args.proposed.read_bytes())
    except (OSError, KeyError, TypeError, AttributeError, ValueError) as error:
        parser.error(str(error))
    print(f"Catalogue-only promotion comparison passed for {args.version}. Stable manifest SHA-256 {result}")


if __name__ == "__main__":
    main()
