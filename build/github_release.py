"""GitHub adapter for the gated release jobs. All HTTP calls use one transport."""
from dataclasses import asdict
from io import BytesIO
import json
import os
from pathlib import Path
import re
import subprocess
from urllib.parse import urlsplit
from urllib.request import build_opener, HTTPRedirectHandler, Request
from urllib.error import HTTPError
from zipfile import ZipFile

from publication import REPOSITORY, Run, check_run, digest, inspect_bundle, names, publish, require, review


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def request(method, path, body=None, raw=False):
    """Fixed origin. Never forward a credential across redirects or retry writes."""
    host = "uploads" if isinstance(body, bytes) else "api"
    url = f"https://{host}.github.com/repos/{REPOSITORY}/{path}"
    # Actions returns a JSON API redirect to a ZIP. Only release assets
    # require the binary media type on the authenticated GitHub request.
    binary_asset = raw and path.startswith("releases/assets/")
    headers = {"Authorization": "Bearer " + os.environ["GH_TOKEN"],
               "Accept": "application/octet-stream" if binary_asset else "application/vnd.github+json"}
    if isinstance(body, bytes):
        headers["Content-Type"] = "application/octet-stream"
    elif body is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(body).encode()
    opener = build_opener(NoRedirect)
    try:
        response = opener.open(Request(url, body, headers, method=method), timeout=120)
    except HTTPError as error:
        if not (raw and method == "GET" and error.code == 302):
            raise
        target = error.headers["Location"]
        parts = urlsplit(target)
        require(parts.scheme == "https" and parts.hostname and not parts.username, "redirect")
        response = opener.open(Request(target), timeout=120)
    with response:
        return response.read() if raw else json.load(response)


def fingerprint(plan):
    return digest(json.dumps(asdict(plan), sort_keys=True).encode())


class GitHub:
    def __init__(self, http=request):
        self.http = http
        self.assets = {}
        self.plan = None

    def get(self, path):
        return self.http("GET", path)

    def pages(self, path):
        sep = "&" if "?" in path else "?"
        for index in range(1, 101):
            rows = self.get(f"{path}{sep}per_page=100&page={index}")
            require(isinstance(rows, list), "unexpected response")
            yield from rows
            if len(rows) < 100:
                return
        raise ValueError("incomplete pagination")

    def refs(self, tag):
        names(tag)
        main = self.get("git/ref/heads/main")["object"]
        obj = self.get("git/ref/tags/" + tag)["object"]
        original = obj["sha"]
        if obj["type"] == "tag":
            require(re.fullmatch("[0-9a-f]{40}", original), "tag object")
            obj = self.get("git/tags/" + original)["object"]
        require(main["type"] == obj["type"] == "commit", "ref type")
        return main["sha"], original, obj["sha"]

    def run(self, run_id, candidate):
        ref = "refs/heads/main" if candidate else os.environ["GITHUB_REF"]
        return self._read_run(run_id, ref, completed=candidate)

    def _read_run(self, run_id, ref, *, completed):
        require(type(run_id) is int and run_id > 0, "run ID")
        path = f"actions/runs/{run_id}"
        row = self.get(path)
        repo = row["repository"]
        require(row["id"] == run_id and repo["id"] == int(os.environ["GITHUB_REPOSITORY_ID"])
                and row["head_repository"]["id"] == repo["id"] and not repo["private"]
                and row["head_sha"] == os.environ["GITHUB_SHA"], "source repository")
        require(row["head_branch"] == ref.split("/", 2)[2], "run ref")
        passed = (row["status"] == "completed" and row["conclusion"] == "success"
                  if completed else row["status"] == "in_progress")
        listing = self.get(path + "/artifacts?per_page=100")
        artifacts = listing["artifacts"]
        require(len(artifacts) == listing["total_count"], "incomplete artifacts")
        artifact, = [a for a in artifacts if a["name"] == f"publication-{run_id}-{row['run_attempt']}"]
        require(not artifact["expired"] and artifact["workflow_run"]["id"] == run_id
                and artifact["digest"].startswith("sha256:"), "artifact origin")
        return Run(repo["full_name"], row["path"], row["event"], ref, row["head_sha"],
                   run_id, row["run_attempt"], artifact["id"], artifact["digest"][7:], passed)

    def runs(self):
        # Resolve only the reviewed run. Never infer approval from list order.
        selection = os.environ.get("RELEASE_CANDIDATE", "")
        match = re.fullmatch(r"([0-9a-f]{40}):([1-9][0-9]*):([1-9][0-9]*):"
                             r"([1-9][0-9]*):([0-9a-f]{64})", selection)
        require(match and match[1] == os.environ["GITHUB_SHA"], "candidate selection")
        candidate = self.run(int(match[2]), True)
        require((candidate.attempt, candidate.artifact, candidate.artifact_digest)
                == (int(match[3]), int(match[4]), match[5]), "candidate identity")
        tagged = self.run(int(os.environ["GITHUB_RUN_ID"]), False)
        require(str(tagged.attempt) == os.environ["GITHUB_RUN_ATTEMPT"], "tag attempt")
        return candidate, tagged

    def proof(self, run, tag, *, expected_record=None):
        data = self.http("GET", f"actions/artifacts/{run.artifact}/zip", raw=True)
        require(digest(data).lower() == run.artifact_digest, "transport digest")
        record = f"UnphasedNina.{tag[1:]}.provenance.json"
        with ZipFile(BytesIO(data)) as archive:
            require(sorted(archive.namelist()) == sorted(["publication.zip", record]), "inventory")
            raw = archive.read(record)
            if expected_record is not None:
                require(raw == expected_record, "downloaded provenance")
            return json.loads(raw), archive.read("publication.zip")

    def candidate_proof(self, pin, directory):
        """Read back this upload before showing its identifier. Never authorise publication."""
        ref = "refs/heads/main"
        require(os.environ["GITHUB_EVENT_NAME"] == "workflow_dispatch"
                and os.environ["GITHUB_REPOSITORY"] == REPOSITORY
                and os.environ["GITHUB_REF"] == ref, "candidate event")
        # This job is still running. The tag job independently requires completed success.
        run = self._read_run(int(os.environ["GITHUB_RUN_ID"]), ref, completed=False)
        require(str(run.attempt) == os.environ["GITHUB_RUN_ATTEMPT"]
                and str(run.artifact) == os.environ["ARTIFACT_ID"]
                and run.artifact_digest == os.environ["ARTIFACT_DIGEST"].removeprefix("sha256:"),
                "upload identity")
        record, = directory.glob("*.provenance.json")
        raw = record.read_bytes()
        source = json.loads(raw)
        check_run(run, source, "workflow_dispatch", ref)
        tag = source["Tag"]
        names(tag)
        require(record.name == f"UnphasedNina.{tag[1:]}.provenance.json"
                and source["Channel"] == os.environ["RELEASE_CHANNEL"]
                and (source["CoreCommit"], source["CoreVersion"]) == pin, "candidate metadata")
        _, data = self.proof(run, tag, expected_record=raw)
        require(data == (directory / "publication.zip").read_bytes(), "downloaded bundle")
        inspect_bundle(data, tag, source["AssetsSHA256"], source["Channel"], run.commit, pin[0])

    def prepare(self, pin, verify_dir=None):
        require(os.environ["GITHUB_EVENT_NAME"] == "push" and
                os.environ["MARK_LATEST"] in ("true", "false") and
                os.environ["GITHUB_REPOSITORY"] == REPOSITORY and
                os.environ["GITHUB_REF"].startswith("refs/tags/"), "tag event")
        tag = os.environ["GITHUB_REF"][10:]
        main, obj, commit = self.refs(tag)
        require(main == commit == os.environ["GITHUB_SHA"], "source tag")
        candidate, tagged = self.runs()
        source, original = self.proof(candidate, tag)
        target, data = self.proof(tagged, tag)
        require(target["Channel"] == os.environ["RELEASE_CHANNEL"], "reviewed channel")
        latest = os.environ["MARK_LATEST"] == "true"
        self.plan = review([candidate], tagged, source, target, obj, data, pin, latest)
        # Compare actual bytes for both builds, independently of their JSON claims.
        review([candidate], tagged, source, target, obj, original, pin, latest)
        if verify_dir:
            record = Path(verify_dir).parent / "candidate.json"
            record.write_text(json.dumps(source), encoding="utf-8")
            subprocess.run(["pwsh", "-NoProfile", "-File", "build/Test-ReleaseEvidence.ps1",
                            "-CandidateRecord", str(record), "-Directory", str(verify_dir),
                            "-Tag", tag, "-Channel", self.plan.channel, "-Revision", commit], check=True)
        return self.plan, data

    def controls_verified(self):
        # The protected environment is the approval boundary. An independent
        # policy review is mandatory before enabling this job.
        if os.environ.get("RELEASE_CONTROLS_VERIFIED") != "true":
            return False
        run = self.plan.tagged.run
        jobs = self.get(f"actions/runs/{run}/attempts/{self.plan.tagged.attempt}/jobs?per_page=100")
        require(jobs["total_count"] == len(jobs["jobs"]), "incomplete job list")
        checks = [j for j in jobs["jobs"] if j["name"] == "test-and-package"]
        return (len(checks) == 1 and checks[0]["conclusion"] == "success"
                and checks[0]["head_sha"] == self.plan.tagged.commit)

    def approved_review(self):
        return self.plan if fingerprint(self.plan) == os.environ.get("APPROVED_REVIEW") else None

    def releases(self, tag):
        return [r["id"] for r in self.pages("releases") if r["tag_name"] == tag]

    def latest_tag(self):
        stable = [r for r in self.pages("releases") if not r["draft"] and not r["prerelease"]]
        return self.get("releases/latest")["tag_name"] if stable else None

    def create(self, payload):
        return self.http("POST", "releases", payload)["id"]

    def record_draft(self, number):
        print(f"Retain draft ID {number} for recovery", flush=True)

    def upload(self, number, name, data):
        require(name in names(self.plan.tag), "asset name")
        row = self.http("POST", f"releases/{number}/assets?name={name}", data)
        require(row["state"] == "uploaded" and row["name"] == name, "upload")

    def read(self, number):
        result = self.get(f"releases/{number}")
        assets = list(self.pages(f"releases/{number}/assets"))
        self.assets = {a["name"]: a["id"] for a in assets}
        result["assets"] = [a["name"] for a in assets]
        return result

    def download(self, number, name):
        return self.http("GET", f"releases/assets/{int(self.assets[name])}", raw=True)

    def update(self, number, payload):
        result = self.http("PATCH", f"releases/{number}", payload)
        require(result["id"] == number and result["draft"] is False
                and result["tag_name"] == self.plan.tag
                and result["prerelease"] == (self.plan.channel == "Beta"), "publication uncertain")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("candidate-proof", "verify", "publish"))
    args = parser.parse_args()
    api = GitHub()
    verify = args.mode == "verify"
    pin = (os.environ["CORE_COMMIT"], os.environ["CORE_VERSION"])
    if args.mode == "candidate-proof":
        api.candidate_proof(pin, Path("artifacts/publication"))
        print("Verified the uploaded candidate, provenance and all three release assets.")
        raise SystemExit(0)
    plan, payload = api.prepare(pin, Path("artifacts/release") if verify else None)
    if verify:
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
            print("## Review before publication\n", file=summary)
            print("    " + json.dumps(asdict(plan), indent=2).replace("\n", "\n    "), file=summary)
            print("\nReview SHA256", fingerprint(plan), file=summary)
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print("review=" + fingerprint(plan), file=output)
    else:
        print("Published release", publish(plan, payload, api))
