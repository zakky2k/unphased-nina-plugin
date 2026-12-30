# This Source Code Form is subject to the Mozilla Public License, v. 2.0.
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
import verify_compatibility as check


class HostClaims(unittest.TestCase):
    minimum = "Requires N.I.N.A. 3.2.0.9001 or later on Windows x64."
    targets = "Qualification targets include Stable 3.2 (3.2.0.9001), Beta 3.2 HF1 RC2 (3.2.1.3002), Nightly 76 (3.3.0.1076)."

    def test_current_claims(self):
        check.verify()

    def test_stale_claims(self):
        text = self.minimum + "\n" + self.targets
        for stale in (text.replace("9001", "9002"), text.replace("1076", "1075"),
                      text.replace("RC2", "RC1"), text + " Tested on 3.3.0.1074.",
                      text + self.minimum):
            with self.subTest(stale=stale), self.assertRaises(ValueError):
                check.check_text("sample", stale, self.minimum, self.targets)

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
                       dict(body=pr["body"].replace("1076", "1075"))):
            with self.subTest(change=change), self.assertRaises(ValueError):
                validate(dict(pr, **change))


if __name__ == "__main__":
    unittest.main()
