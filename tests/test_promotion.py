# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
import verify_promotion as promotion


class CataloguePromotion(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.folder = Path(work.name)
        self.release = "1.2.3.4"
        installer, manifest, notes = promotion.names("v" + self.release)
        self.zip = self.folder / installer
        self.zip.write_bytes(b"fixture")
        self.checksum = hashlib.sha256(self.zip.read_bytes()).hexdigest()
        self.manifest = self.folder / manifest
        self.notes = self.folder / notes
        claims = ("Requires N.I.N.A. 3.2.0.9001 or later on Windows x64.\n"
                  "Qualification targets include Stable 3.2 (3.2.0.9001), Nightly 75 (3.3.0.1075).")
        self.notes.write_text(claims, encoding="utf-8")
        repo = "https://github.com/" + promotion.REPOSITORY
        base = f"{repo}/releases/download/v{self.release}/"
        meta = dict(Name="Unphased Nights", Identifier="09572065-E196-4DBA-B954-48F84B351DD1",
                    Repository=repo, Homepage=repo, ChangelogURL=base + notes,
                    Version=dict(Major="1", Minor="2", Patch="3", Build="4"),
                    MinimumApplicationVersion=dict(Major="3", Minor="2", Patch="0", Build="9001"),
                    Installer=dict(Checksum=self.checksum, ChecksumType="SHA256", Type="ARCHIVE", URL=base + installer),
                    Descriptions={"LongDescription": claims}, Channel="Beta")
        self.beta = (json.dumps(meta, indent=2) + "\n").replace("\n", "\r\n").encode()
        self.manifest.write_bytes(self.beta)
        del meta["Channel"]
        self.stable = (json.dumps(meta, indent=2) + "\n").replace("\n", "\r\n").encode()
        self.file = dict(path="manifests/u/Unphased Nights/3.2.0.9001/1.2.3.4/manifest.json", changeType="MODIFIED")
        self.pr = dict(title="Promote Unphased Nights 1.2.3.4 to Stable", body=claims + "\n" + self.checksum,
                       files=[self.file], baseRefOid="a" * 40, headRefOid="b" * 40)
        self.args = dict(directory=self.folder, release=self.release, manifest_sha256=hashlib.sha256(self.beta).hexdigest(),
                         notes_sha256=hashlib.sha256(self.notes.read_bytes()).hexdigest(),
                         zip_sha256=self.checksum, accepted=self.beta, pr=self.pr, proposed=self.stable)

    def test_removes_only_selector_and_preserves_original(self):
        self.assertEqual(promotion.verify(**self.args), hashlib.sha256(self.stable).hexdigest())
        self.assertEqual(self.manifest.read_bytes(), self.beta)
        self.assertEqual(promotion.stable_manifest(self.beta.replace(b"\r\n", b"\n")), self.stable.replace(b"\r\n", b"\n"))

    def test_unchanged_promotion_without_nightly(self):
        # An accepted Beta keeps exactly its original host targets.
        suffix = b", Nightly 75 (3.3.0.1075)"
        beta = self.beta.replace(suffix, b"")
        self.manifest.write_bytes(beta)
        self.notes.write_bytes(self.notes.read_bytes().replace(suffix, b""))
        body = self.pr["body"].replace(suffix.decode(), "")
        args = dict(self.args, accepted=beta, proposed=self.stable.replace(suffix, b""),
                    manifest_sha256=hashlib.sha256(beta).hexdigest(),
                    notes_sha256=hashlib.sha256(self.notes.read_bytes()).hexdigest(),
                    pr=dict(self.pr, body=body))
        promotion.verify(**args)
        with self.assertRaises(ValueError):
            promotion.verify(**dict(args, pr=self.pr))

    def test_requires_trusted_inputs(self):
        for change in (dict(accepted=self.stable), dict(manifest_sha256="0" * 64),
                       dict(zip_sha256="0" * 64), dict(release="../bad")):
            with self.subTest(change=list(change)), self.assertRaises(ValueError):
                promotion.verify(**dict(self.args, **change))
        self.zip.write_bytes(b"modified")
        with self.assertRaises(ValueError):
            promotion.verify(**self.args)

    def test_rejects_noncanonical_channel(self):
        for source in (self.stable, self.beta.replace(b'"Beta"', b'"Release"'),
                       self.beta.replace(b'"Channel":', b'"Channel": "Beta", "Channel":')):
            with self.assertRaises(ValueError):
                promotion.stable_manifest(source)

    def test_rejects_every_other_change(self):
        for value in (b"Identifier", b"Major", b"9001", b"Checksum", b"URL", b"Repository", b"ChangelogURL", b"\r\n"):
            with self.subTest(field=value), self.assertRaises(ValueError):
                promotion.verify(**dict(self.args, proposed=self.stable.replace(value, b"x")))
        with self.assertRaises(ValueError):
            promotion.verify(**dict(self.args, proposed=self.beta))

    def test_rejects_wrong_pr(self):
        for change in (dict(title="Promote Unphased Nights 1.2.3.4 to Beta"),
                       dict(files=[dict(self.file, changeType="ADDED")]),
                       dict(files=[dict(self.file, path="manifest.json")]), dict(files=[self.file] * 2),
                       dict(baseRefOid=self.pr["headRefOid"]), dict(body=self.pr["body"].replace("1075", "1076")),
                       dict(body=self.pr["body"].replace(self.checksum, "1" * 64))):
            with self.subTest(change=change), self.assertRaises(ValueError):
                promotion.verify(**dict(self.args, pr=dict(self.pr, **change)))

    def test_rejects_reworded_notes_even_with_original_host_claims(self):
        self.notes.write_bytes(self.notes.read_bytes() + b"\nNew claim")
        with self.assertRaisesRegex(ValueError, "notes SHA-256"):
            promotion.verify(**self.args)

    def test_rejects_changed_host_claims(self):
        self.notes.write_text("changed", encoding="utf-8")
        self.args["notes_sha256"] = hashlib.sha256(self.notes.read_bytes()).hexdigest()
        with self.assertRaises(ValueError):
            promotion.verify(**self.args)


if __name__ == "__main__":
    unittest.main()
