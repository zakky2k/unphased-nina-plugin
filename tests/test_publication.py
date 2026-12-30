"""Offline publication rehearsals. No network operations or credentials."""
from dataclasses import replace
from io import BytesIO
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest
from unittest.mock import patch, Mock
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "build"))
import publication as policy
import github_release as github


class Recorder:
    def __init__(self, plan):
        self.plan = self.approval = plan
        self.safe = True
        self.assets = {}
        self.ids = []
        self.calls = []
        self.current = (plan.tagged.commit, plan.tag_object, plan.tagged.commit)

    def approved_review(self):
        return self.approval

    def controls_verified(self):
        return self.safe

    def runs(self):
        return self.plan.candidate, self.plan.tagged

    def refs(self, tag):
        return self.current

    def latest_tag(self):
        return "v1.0.0.0"

    def releases(self, tag):
        return self.ids

    def create(self, payload):
        self.calls.append("create")
        self.ids.append(42)
        self.draft = payload
        return 42

    def record_draft(self, number):
        self.calls.append(("record", number))

    def upload(self, number, name, data):
        self.calls.append(("upload", number, name))
        self.assets[name] = data

    def read(self, number):
        return dict(self.draft, id=number, assets=list(self.assets))

    def download(self, number, name):
        return self.assets[name]

    def update(self, number, payload):
        self.calls.append(("publish", number, payload))


class PublicationTests(unittest.TestCase):
    def setUp(self):
        self.fixture("Beta")

    def fixture(self, channel):
        tag = "v1.2.3.4"
        installer, manifest, notes = policy.names(tag)
        home = "https://github.com/" + policy.REPOSITORY
        url = f"{home}/releases/download/{tag}/"
        plugin_url = home + "/tree/" + "a"*40
        core_url = "https://github.com/zakky2k/unphased-core/tree/" + "b"*40
        self.notice = f"Unphased Nights source code (MPL-2.0)\nPlugin {plugin_url}\nCore {core_url}\n"
        stream = BytesIO()
        with ZipFile(stream, "w") as archive:
            archive.writestr("SOURCE.txt", self.notice)
        self.files = {installer: stream.getvalue(),
                      notes: ("# Unphased Nights 1.2.3.4\n\nExample\n\n"
                              f"Source code (MPL-2.0) · [Plugin]({plugin_url}) · [Core]({core_url})\n").encode()}
        m = dict(Repository=home, Homepage=home, ChangelogURL=url + notes,
                 Version=dict(Major="1", Minor="2", Patch="3", Build="4"),
                 Installer=dict(URL=url + installer, ChecksumType="SHA256",
                                Checksum=policy.digest(self.files[installer])))
        if channel == "Beta":
            m["Channel"] = channel
        self.files[manifest] = json.dumps(m).encode()
        self.pin = ("b" * 40, "1.0.0")
        self.candidate = policy.Run(policy.REPOSITORY, policy.WORKFLOW, "workflow_dispatch",
                                    "refs/heads/main", "a" * 40, 1, 1, 11, "d" * 64, True)
        self.tagged = replace(self.candidate, event="push", ref="refs/tags/" + tag,
                              run=2, artifact=22, artifact_digest="e" * 64)
        self.source = dict(Tag=tag, Channel=channel, CoreCommit=self.pin[0], CoreVersion=self.pin[1],
                           CacheProfile="Medium", CacheSourceSHA256="a"*64, BuildInputsSHA256={},
                           CorePackageSHA512="example", PluginCommit=self.candidate.commit,
                           AssetsSHA256={k: policy.digest(v) for k, v in self.files.items()},
                           Event=self.candidate.event, Ref=self.candidate.ref, Run="1", Attempt="1")
        self.target = dict(self.source, Event="push", Run="2", Ref=self.tagged.ref)
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "test.provenance.json").write_text(json.dumps(self.source))
            for name, data in self.files.items():
                (root / name).write_bytes(data)
            policy.bundle(root, root / "payload.zip")
            self.data = (root / "payload.zip").read_bytes()
        self.plan = self.review(latest=channel == "Release")
        self.api = Recorder(self.plan)

    def review(self, **overrides):
        args = dict(candidates=[self.candidate], tagged=self.tagged, source=self.source,
                    target=self.target, tag_object="c" * 40, data=self.data, pin=self.pin)
        return policy.review(**dict(args, **overrides))

    def test_channels(self):
        for channel in ("Beta", "Release"):
            self.fixture(channel)
            self.assertEqual(policy.publish(self.plan, self.data, self.api), 42)
            self.assertIs(self.api.draft["prerelease"], channel == "Beta")
            self.assertEqual(set(self.api.draft), {"draft", "name", "prerelease", "body", "tag_name"})
            self.assertEqual(self.api.calls, ["create", ("record", 42),
                             *(("upload", 42, name) for name in policy.names(self.plan.tag)),
                             ("publish", 42, {"draft": False, "make_latest": str(channel == "Release").lower()})])

    def test_github_adapter(self):
        for channel in ("Beta", "Release"):
            self.fixture(channel)
            self.candidate = replace(self.candidate, attempt=2)
            self.tagged = replace(self.tagged, attempt=3)
            self.source["Attempt"] = "2"
            self.target["Attempt"] = "3"
            artifacts = {}
            for run, proof in ((self.candidate, self.source), (self.tagged, self.target)):
                stream = BytesIO()
                with ZipFile(stream, "w") as archive:
                    archive.writestr("publication.zip", self.data)
                    archive.writestr("UnphasedNina.1.2.3.4.provenance.json", json.dumps(proof))
                artifacts[run.artifact] = stream.getvalue()
            writes, uploads, draft = [], {}, {}

            def http(method, path, body=None, raw=False):
                if method != "GET":
                    writes.append((method, path))
                if path == "git/ref/heads/main" or path == "git/ref/tags/v1.2.3.4":
                    return {"object": dict(type="commit", sha=self.tagged.commit)}
                if path.startswith("actions/workflows/windows.yml/runs?"):
                    self.fail("Do not search for a unique successful run")
                if path.startswith("actions/artifacts/"):
                    return artifacts[int(path.split("/")[2])]
                if path == "actions/runs/2/attempts/3/jobs?per_page=100":
                    return dict(total_count=1, jobs=[dict(name="test-and-package", conclusion="success",
                                                         head_sha=self.tagged.commit)])
                if path.startswith("actions/runs/"):
                    n = int(path.split("/")[2])
                    run = self.candidate if n == 1 else self.tagged
                    if "/artifacts?" in path:
                        entry = dict(id=run.artifact, name=f"publication-{n}-{run.attempt}", expired=False,
                                     workflow_run=dict(id=n),
                                     digest="sha256:" + policy.digest(artifacts[run.artifact]).lower())
                        stale = dict(entry, name=f"publication-{n}-1", expired=True)
                        return dict(total_count=2, artifacts=[stale, entry])
                    return dict(id=n, repository=dict(id=12, full_name=run.repository, private=False),
                                head_repository=dict(id=12), head_sha=run.commit, event=run.event,
                                head_branch=run.ref.split("/")[-1], path=run.workflow, run_attempt=run.attempt,
                                conclusion="success" if n == 1 else None, status="completed" if n == 1 else "in_progress")
                if path == "releases/latest":
                    return dict(tag_name="v1.0.0.0")
                if path.startswith("releases?"):
                    return [draft] if draft else []
                if path == "releases" and method == "POST":
                    draft.update(body, id=43)
                    return draft
                if path.startswith("releases/43/assets?name="):
                    name = path.split("=")[1]
                    uploads[name] = body
                    return dict(state="uploaded", name=name)
                if path.startswith("releases/43/assets?per_page="):
                    return [dict(name=name, id=i) for i, name in enumerate(uploads)]
                if path.startswith("releases/assets/"):
                    return list(uploads.values())[int(path.split("/")[-1])]
                if path == "releases/43":
                    return dict(draft, **(body or {}))
                raise AssertionError(path)

            selection = self.candidate.commit + ":1:2:11:" + policy.digest(artifacts[11]).lower()
            env = dict(RELEASE_CANDIDATE=selection, GITHUB_RUN_ATTEMPT="3",
                       GITHUB_REPOSITORY=policy.REPOSITORY, GITHUB_REPOSITORY_ID="12",
                       GITHUB_EVENT_NAME="push", GITHUB_REF=self.tagged.ref, GITHUB_RUN_ID="2",
                       GITHUB_SHA=self.tagged.commit, RELEASE_CHANNEL=channel,
                       MARK_LATEST=str(channel == "Release").lower())
            with patch.dict(github.os.environ, env, clear=True):
                api = github.GitHub(http)
                for bad in ("", selection + "," + selection, "0"*40 + selection[40:],
                            selection.replace(":2:", ":1:"), selection.replace(":11:", ":12:"),
                            selection[:-64] + "0"*64):
                    with patch.dict(github.os.environ, RELEASE_CANDIDATE=bad), self.assertRaises(ValueError):
                        api.prepare(self.pin)
                with patch.dict(github.os.environ, GITHUB_RUN_ATTEMPT="4"), self.assertRaises(ValueError):
                    api.prepare(self.pin)
                self.assertEqual(writes, [])
                plan, data = api.prepare(self.pin)
                github.os.environ["APPROVED_REVIEW"] = github.fingerprint(plan)
                with self.assertRaisesRegex(ValueError, "controls"):
                    policy.publish(plan, data, api)
                self.assertEqual(writes, [])
                github.os.environ["RELEASE_CONTROLS_VERIFIED"] = "true"
                self.assertEqual(policy.publish(plan, data, api), 43)
                self.assertEqual(uploads, self.files)
                self.assertEqual(writes, [("POST", "releases"),
                                 *(("POST", "releases/43/assets?name=" + name)
                                   for name in policy.names(plan.tag)),
                                 ("PATCH", "releases/43")])

    def test_candidate_proof(self):
        for channel in ("Beta", "Release"):
            self.fixture(channel)
            run = self.candidate
            record = "UnphasedNina.1.2.3.4.provenance.json"
            raw_record = json.dumps(self.source).encode()
            stream = BytesIO()
            with ZipFile(stream, "w") as archive:
                archive.writestr("publication.zip", self.data)
                archive.writestr(record, raw_record)
            payload = stream.getvalue()
            digest = policy.digest(payload).lower()
            env = dict(GITHUB_REPOSITORY=policy.REPOSITORY, GITHUB_REPOSITORY_ID="12",
                       GITHUB_EVENT_NAME=run.event, GITHUB_REF=run.ref, GITHUB_SHA=run.commit,
                       GITHUB_RUN_ID="1", GITHUB_RUN_ATTEMPT="1", RELEASE_CHANNEL=channel,
                       ARTIFACT_ID="11", ARTIFACT_DIGEST=digest)
            row = dict(id=1, repository=dict(id=12, full_name=run.repository, private=False),
                       head_repository=dict(id=12), head_sha=run.commit, event=run.event,
                       head_branch="main", path=run.workflow, run_attempt=1, status="in_progress")
            artifact = dict(id=11, name="publication-1-1", expired=False,
                            workflow_run=dict(id=1), digest="sha256:" + digest)
            download = Mock(return_value=payload)

            def http(method, path, body=None, raw=False):
                self.assertEqual(method, "GET")
                self.assertIsNone(body)
                if path == "actions/runs/1":
                    return row
                if path == "actions/runs/1/artifacts?per_page=100":
                    return dict(total_count=1, artifacts=[artifact])
                self.assertEqual(path, "actions/artifacts/11/zip")
                self.assertTrue(raw)
                return download()

            api = github.GitHub(http)
            with tempfile.TemporaryDirectory() as tmp, patch.dict(github.os.environ, env, clear=True):
                directory = Path(tmp)
                (directory / record).write_bytes(raw_record)
                (directory / "publication.zip").write_bytes(self.data)
                api.candidate_proof(self.pin, directory)
                download.assert_called_once_with()
                self.assertIsNone(api.plan)
                # Reading back an upload cannot satisfy the tag's completed-run gate.
                self.assertFalse(api.run(1, True).passed)
                with patch.dict(github.os.environ, ARTIFACT_DIGEST=artifact["digest"]):
                    api.candidate_proof(self.pin, directory)
                for target, change in (
                    (github.os.environ, dict(GITHUB_EVENT_NAME="push")),
                    (github.os.environ, dict(GITHUB_RUN_ATTEMPT="2")),
                    (github.os.environ, dict(ARTIFACT_ID="12")),
                    (github.os.environ, dict(ARTIFACT_DIGEST="0"*64)),
                    (artifact, dict(expired=True)), (artifact, dict(workflow_run=dict(id=2))),
                    (row, dict(head_sha="c"*40)), (row, dict(path="other.yml")),
                    (row, dict(status="completed")), (row, dict(head_branch="other")),
                ):
                    with self.subTest(change=change), patch.dict(target, change), self.assertRaises(ValueError):
                        api.candidate_proof(self.pin, directory)
                with self.assertRaisesRegex(ValueError, "candidate metadata"):
                    api.candidate_proof((self.pin[0], "other"), directory)
                download.side_effect = github.HTTPError("https://api.github.com/", 415, "media type", {}, None)
                with self.assertRaises(github.HTTPError):
                    api.candidate_proof(self.pin, directory)
                download.side_effect = None
                download.return_value = payload + b"changed"
                with self.assertRaisesRegex(ValueError, "transport digest"):
                    api.candidate_proof(self.pin, directory)
                download.return_value = payload
                (directory / record).write_bytes(raw_record + b" ")
                with self.assertRaisesRegex(ValueError, "downloaded provenance"):
                    api.candidate_proof(self.pin, directory)
                (directory / record).write_bytes(raw_record)
                (directory / "publication.zip").write_bytes(self.data + b"changed")
                with self.assertRaisesRegex(ValueError, "downloaded bundle"):
                    api.candidate_proof(self.pin, directory)

    def test_credential_boundary(self):
        opener = Mock()
        redirect = github.HTTPError("https://api.github.com/", 302, "redirect",
                                    {"Location": "https://assets.example/object"}, None)
        response = BytesIO(b"download")
        opener.open.side_effect = [redirect, response]
        with patch.object(github, "build_opener", return_value=opener), \
                patch.dict(github.os.environ, {"GH_TOKEN": "fixture"}):
            self.assertEqual(github.request("GET", "actions/artifacts/1/zip", raw=True), b"download")
            first, second = [call.args[0] for call in opener.open.call_args_list]
            self.assertEqual(first.get_header("Authorization"), "Bearer fixture")
            self.assertFalse(second.has_header("Authorization"))
            self.assertEqual(first.get_header("Accept"), "application/vnd.github+json")
            opener.open.reset_mock()
            opener.open.side_effect = [redirect, BytesIO(b"asset")]
            self.assertEqual(github.request("GET", "releases/assets/43", raw=True), b"asset")
            first, second = [call.args[0] for call in opener.open.call_args_list]
            self.assertEqual(first.get_header("Accept"), "application/octet-stream")
            self.assertFalse(second.has_header("Authorization"))
            opener.open.reset_mock()
            opener.open.side_effect = redirect
            with self.assertRaises(github.HTTPError):
                github.request("POST", "releases/43/assets?name=example.zip", b"upload")
            opener.open.assert_called_once()
            self.assertEqual(opener.open.call_args.args[0].host, "uploads.github.com")

    def test_workflow_pins(self):
        root = Path(__file__).resolve().parents[1]
        workflow = (root / policy.WORKFLOW).read_text()
        for script in ("publication.py", "github_release.py"):
            data = (root / "build" / script).read_bytes().replace(b"\r\n", b"\n")
            self.assertIn(policy.digest(data).lower() + "  " + script, workflow)

    def test_release_job_boundary(self):
        workflow = (Path(__file__).resolve().parents[1] / policy.WORKFLOW).read_text(encoding="utf-8")
        build, publisher = workflow.split("\n  publish:\n")
        self.assertNotIn("contents: write", build)
        proof = build.index("python -B build/github_release.py candidate-proof")
        self.assertLess(build.index("id: evidence"), proof)
        self.assertLess(proof, build.index("Show the candidate identifier for review"))
        step = build[:proof].rsplit("      - name:", 1)[1]
        for field in ("if: github.event_name == 'workflow_dispatch'", "GH_TOKEN: ${{ github.token }}",
                      "steps.evidence.outputs.artifact-id", "steps.evidence.outputs.artifact-digest"):
            self.assertIn(field, step)
        self.assertNotIn("continue-on-error", step)
        self.assertEqual(workflow.count("contents: write"), 1)
        self.assertIn("environment: release", publisher)
        self.assertNotIn("uses:", publisher)
        for condition in ("github.repository == '" + policy.REPOSITORY + "'",
                          "github.event.repository.private == false", "github.event_name == 'push'",
                          "github.ref_type == 'tag'", "github.event.created", "!github.event.deleted",
                          "needs.test-and-package.result == 'success'",
                          "needs.test-and-package.outputs.review != ''"):
            self.assertIn(condition, publisher.split("runs-on:")[0])
        self.assertEqual(workflow.count("vars.RELEASE_CANDIDATE"), 2)
        self.assertNotIn("github.run_attempt == '1'", workflow)
        self.assertIn("vars.RELEASE_CONTROLS_SHA == github.sha", publisher)
        self.assertLess(publisher.index("RELEASE_CONTROLS_SHA:"), publisher.index("GH_TOKEN:"))

    def test_release_revision_guard(self):
        # Exercise the actual first shell step without giving it a token.
        workflow = (Path(__file__).resolve().parents[1] / policy.WORKFLOW).read_text(encoding="utf-8")
        step = workflow.split("\n  publish:\n")[1].split("        run: |\n", 1)[1].split("\n      - name:", 1)[0]
        if os.name == "nt":
            git = Path(shutil.which("git.exe")).resolve()
            bash = git.parents[1] / "bin/bash.exe"
            if not bash.is_file():
                self.skipTest("Git Bash unavailable")
        else:
            bash = "bash"
        sha = "a" * 40
        for actual, approved, valid in ((sha, "", False), (sha, "b" * 40, False),
                                        ("", "", False), ("abc", "abc", False), (sha, sha, True)):
            with self.subTest(actual=actual, approved=approved):
                env = {k: os.environ[k] for k in ("PATH", "SystemRoot", "TEMP") if k in os.environ}
                env.update(GITHUB_SHA=actual, RELEASE_CONTROLS_SHA=approved)
                result = subprocess.run([bash, "--noprofile", "--norc", "-c", textwrap.dedent(step)],
                                        env=env, capture_output=True, timeout=10)
                self.assertEqual(result.returncode, 0 if valid else 1, result.stderr)

    def test_retries_require_matching_provenance(self):
        for attempt in (0, -1, True, 2):
            with self.subTest(attempt=attempt), self.assertRaises(ValueError):
                self.review(tagged=replace(self.tagged, attempt=attempt))
        retry = self.review(tagged=replace(self.tagged, attempt=2),
                            target=dict(self.target, Attempt="2"))
        self.assertNotEqual(github.fingerprint(retry), github.fingerprint(self.plan))

    def test_bad_runs(self):
        for field, value in dict(repository="fork/plugin", workflow="another.yml", event="pull_request",
                                 ref="refs/heads/test", attempt=2, commit="0"*40, artifact=0,
                                 passed=False, artifact_digest="").items():
            with self.subTest(field=field), self.assertRaises(ValueError):
                self.review(candidates=[replace(self.candidate, **{field: value})])
        for change in (dict(candidates=[]), dict(candidates=[self.candidate]*2),
                       dict(tagged=replace(self.tagged, passed=False)), dict(latest=True),
                       dict(pin=("0"*40, "1.0.0")), dict(source=dict(self.source, CacheProfile="Base")),
                       dict(source=dict(self.source, CacheSourceSHA256="b"*64)),
                       dict(source=dict(self.source, BuildInputsSHA256={"extra":"bad"})),
                       dict(source=dict(self.source, CorePackageSHA512="bad"))):
            with self.assertRaises(ValueError):
                self.review(**change)

    def test_unsafe_bundle(self):
        for extra in ("../escape", "symbols/a.pdb", "/absolute"):
            stream = BytesIO(self.data)
            with ZipFile(stream, "a") as archive:
                archive.writestr(extra, b"extra")
            with self.assertRaisesRegex(ValueError, "inventory"):
                self.review(data=stream.getvalue())
        for name in self.files:
            stream = BytesIO()
            with ZipFile(stream, "w") as archive:
                for key, data in self.files.items():
                    archive.writestr(key, data + b"x" if key == name else data)
            with self.assertRaisesRegex(ValueError, "digest"):
                self.review(data=stream.getvalue())

    def test_no_write(self):
        for change in (dict(approval=None), dict(safe=False), dict(safe=None), dict(ids=[1]),
                       dict(current=None), dict(approval=replace(self.plan, tag_object="a"*40)),
                       dict(runs=lambda: (self.candidate, replace(self.tagged, attempt=2)))):
            api = Recorder(self.plan)
            vars(api).update(change)
            with self.assertRaises(ValueError):
                policy.publish(self.plan, self.data, api)
            self.assertEqual(api.calls, [])
        with self.assertRaises(ValueError):
            policy.publish(self.plan, self.data + b"bad", self.api)
        self.assertEqual(self.api.calls, [])

    def test_source_links(self):
        installer, _, notes = policy.names(self.plan.tag)
        text = self.files[notes].decode()
        for original, wrong in (("a"*40, "main"), ("b"*40, "c"*40),
                                ("zakky2k/", "fork/"), ("unphased-core", "other")):
            with self.subTest(value=wrong):
                with self.assertRaisesRegex(ValueError, "source links in notes"):
                    policy.check_sources(self.files[installer], text.replace(original, wrong),
                                         self.candidate.commit, self.pin[0])
                stream = BytesIO()
                with ZipFile(stream, "w") as archive:
                    archive.writestr("SOURCE.txt", self.notice.replace(original, wrong))
                with self.assertRaisesRegex(ValueError, "installer source links"):
                    policy.check_sources(stream.getvalue(), text, self.candidate.commit, self.pin[0])
        stream = BytesIO()
        with ZipFile(stream, "w") as archive:
            archive.writestr("other", "missing")
        with self.assertRaisesRegex(ValueError, "installer source links"):
            policy.check_sources(stream.getvalue(), text, self.candidate.commit, self.pin[0])
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "test.provenance.json").write_text(json.dumps(self.source))
            (root / "UnphasedNina.1.2.3.4-source.zip").write_bytes(b"old")
            with self.assertRaisesRegex(ValueError, "obsolete source archive"):
                policy.bundle(root, root / "payload.zip")

    def test_manifest_review(self):
        for channel in ("Beta", "Release"):
            self.fixture(channel)
            name = policy.names(self.plan.tag)[1]
            for change in (dict(Homepage="https://invalid.example"), dict(Channel="Release"),
                           dict(ChangelogURL="stale")):
                data = BytesIO()
                manifest = dict(json.loads(self.files[name]), **change)
                files = dict(self.files, **{name: json.dumps(manifest).encode()})
                with ZipFile(data, "w") as archive:
                    for key, value in files.items():
                        archive.writestr(key, value)
                hashes = {key: policy.digest(value) for key, value in files.items()}
                with self.assertRaises(ValueError):
                    self.review(data=data.getvalue(), source=dict(self.source, AssetsSHA256=hashes),
                                target=dict(self.target, AssetsSHA256=hashes))

    def test_latest_must_advance(self):
        self.fixture("Release")
        self.api.latest_tag = lambda: "v2.0.0.0"
        with self.assertRaisesRegex(ValueError, "version must advance"):
            policy.publish(self.plan, self.data, self.api)
        self.assertEqual(self.api.calls, [])

    def test_partial_draft(self):
        def error(*args):
            raise TimeoutError()
        for change in (dict(upload=error), dict(download=lambda *args: b"bad"),
                       dict(read=lambda number: dict(api.draft, id=number, assets=[])),
                       dict(refs=lambda tag: None if api.assets else api.current),
                       dict(releases=lambda tag: [42, 43] if api.assets else [])):
            api = Recorder(self.plan)
            vars(api).update(change)
            with self.assertRaises((ValueError, TimeoutError)):
                policy.publish(self.plan, self.data, api)
            self.assertEqual(api.calls[:2], ["create", ("record", 42)])
            self.assertFalse(any(call[0] == "publish" for call in api.calls))

    def test_timeout_never_retries(self):
        def timeout(*args):
            self.api.calls.append("timeout")
            raise TimeoutError()
        self.api.update = timeout
        with self.assertRaises(TimeoutError):
            policy.publish(self.plan, self.data, self.api)
        self.assertEqual(self.api.calls.count("timeout"), 1)


if __name__ == "__main__":
    unittest.main()
