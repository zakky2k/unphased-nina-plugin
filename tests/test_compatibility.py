# This Source Code Form is subject to the Mozilla Public License, v. 2.0.
import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
import verify_compatibility as check


class HostClaims(unittest.TestCase):
    minimum = "Requires N.I.N.A. 3.2.0.9001 or later on Windows x64."
    targets = "Qualification targets include Stable 3.2 (3.2.0.9001), Beta 3.2 HF1 RC2 (3.2.1.3002)."

    def test_current_claims(self):
        check.verify()

    def test_stale_claims(self):
        text = self.minimum + "\n" + self.targets
        for stale in (text.replace("9001", "9002"), text.replace("3002", "3003"),
                      text.replace("RC2", "RC1"), text + " Tested on 3.3.0.1074.",
                      text + self.minimum, text + " Nightly 99", text + " " + self.targets):
            with self.subTest(stale=stale), self.assertRaises(ValueError):
                check.check_text("sample", stale, self.minimum, self.targets)

    def test_exact_installer_results(self):
        for claim in ("", "3.3.0.1102"):
            with self.subTest(claim=claim), tempfile.TemporaryDirectory() as work:
                root = Path(work)
                release = "1.2.3.4"
                notes = f"docs/releases/{release}.md"
                channels = [("Stable 3.2", "3.2.0.9001"), ("Beta 3.2 HF1 RC2", "3.2.1.3002")]
                targets = self.targets
                if claim:
                    channels.append(("Nightly", claim))
                    targets = self.targets[:-1] + f", Nightly ({claim})."
                public = self.minimum + "\n" + targets
                matrix = "".join(f"| {name} | {build} | Pending host verification |\n"
                                 for name, build in channels)
                lock = {"dependencies": {"net8.0": {"NINA.Plugin": {"resolved": "3.2.0.9001"}}}}
                files = {
                    "README.md": public,
                    "docs/PLUGIN-VERIFICATION.md": public,
                    notes: public + "\n\n" + matrix,
                    "build/Nina.props": (
                        "<Project><NinaPackageVersion>3.2.0.9001</NinaPackageVersion>"
                        "<NinaStableTarget>3.2.0.9001</NinaStableTarget>"
                        "<NinaBetaTarget>3.2.1.3002</NinaBetaTarget>"
                        f"<NinaNightlyTarget>{claim}</NinaNightlyTarget></Project>"),
                    "build/Plugin.props": (
                        f"<Project><Version>{release}</Version><MinimumNinaVersion>3.2.0.9001</MinimumNinaVersion>"
                        f"<PluginLongDescription>{public}</PluginLongDescription></Project>"),
                    "build/qualification/packages.lock.json": json.dumps(lock),
                    "src/UnphasedNina/Features/settings/Resources.xaml": (
                        f'<Group Header="ABOUT"><Label Text="{self.minimum}"/><Label Text="{targets}"/></Group>'),
                }
                for name, content in files.items():
                    path = root / name
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_text(content, encoding="utf-8")
                check.verify(root)
                installer = b"fixture"
                sha = hashlib.sha256(installer).hexdigest()
                results = [dict(channel=label, version=version, status="passed",
                                installerSha256=sha, evidence="fixture report") for label, version in channels]
                base = f"UnphasedNina.{release}"
                meta = dict(Name="Unphased Nights", Installer={"Checksum": sha}, Descriptions={"LongDescription": public},
                            MinimumApplicationVersion=dict(zip(check.FIELDS, (3, 2, 0, 9001))),
                            Version=dict(zip(check.FIELDS, release.split("."))))
                (root / f"{base}.manifest.json").write_text(json.dumps(meta))
                (root / f"{base}.zip").write_bytes(installer)
                source = root / notes
                generated = root / f"{base}-notes.md"
                generated.write_text(check.read(source) + "\nSource link\n", encoding="utf-8")
                check.verify(root, root)  # Pending drafts are buildable.
                with self.assertRaisesRegex(ValueError, "passing result"):
                    check.verify(root, root, results=results)
                passed = check.read(source).replace("Pending host verification", "Passed")
                source.write_text(passed, encoding="utf-8")
                generated.write_text(passed + "\nSource link\n", encoding="utf-8")
                check.verify(root, root, results=results)
                pr = dict(title="Add Unphased Nights 1.2.3.4", body=public + "\n" + sha,
                          files=[{"path": "manifests/u/Unphased Nights/3.2.0.9001/1.2.3.4/manifest.json"}])
                manifest = (root / f"{base}.manifest.json").read_bytes()
                check.verify(root, root, pr, manifest, results)
                with self.assertRaisesRegex(ValueError, "installed-host results"):
                    check.verify(root, root, pr, manifest)
                for bad in (results[:-1], results + [results[0]], *(
                        results[:-1] + [dict(results[-1], **change)] for change in (
                            dict(version="3.3.0.1075"), dict(installerSha256="b" * 64),
                            dict(status="skipped"), dict(status="failed"), dict(evidence="")))):
                    with self.subTest(bad=bad), self.assertRaises(ValueError):
                        check.verify(root, root, results=bad)
                generated.write_text(passed.replace("Passed", "Skipped") + "\n", encoding="utf-8")
                with self.assertRaisesRegex(ValueError, "passing result"):
                    check.verify(root, root, results=results)

    def test_catalogue(self):
        sha = "a" * 64
        meta = dict(Name="Unphased Nights", Channel="Beta", Installer={"Checksum": sha},
                    MinimumApplicationVersion=dict(zip(check.FIELDS, (3, 2, 0, 9001))),
                    Version=dict(zip(check.FIELDS, (1, 2, 3, 0))))
        pr = dict(title="Add Unphased Nights 1.2.3.0 Beta", body=self.minimum + "\n" + self.targets + "\n" + sha,
                  files=[{"path": "manifests/u/Unphased Nights/3.2.0.9001/1.2.3.0/manifest.json"}])

        def validate(data, file=b"manifest"):
            check.verify_catalogue(data, file, b"manifest", meta, self.minimum, self.targets)

        validate(pr)
        with self.assertRaises(ValueError):
            validate(pr, b"edited")
        for change in (dict(title="Add Unphased Nights 1.2.3.0"), dict(files=pr["files"]*2),
                       dict(title="Add Unphased Nights 1.2.2.0 Beta"),
                       dict(files=[{"path": pr["files"][0]["path"].replace("9001", "9000")}]),
                       dict(body=pr["body"].replace(sha, "b"*64)),
                       dict(body=pr["body"] + " Tested on Nightly 1075.")):
            with self.subTest(change=change), self.assertRaises(ValueError):
                validate(dict(pr, **change))


if __name__ == "__main__":
    unittest.main()
