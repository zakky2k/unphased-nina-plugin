# Releasing Unphased Nights

For a new N.I.N.A. plugin build, follow this procedure. **Qualify one commit on
main, test its exact installer, then tag that same commit.** GitHub Actions
rebuilds the tag and compares the two runs before a reviewer can approve
publication. The N.I.N.A. catalogue submission is a separate manual step.

## Version policy

Public submission freezes the four-part plugin version, source revision,
Core pin, tag, installer and evidence. Keep them intact while review is
pending. Start subsequent development on a separate branch. Before
qualifying any changed build, including a Core pin change, set a higher
version in [Plugin.props](../build/Plugin.props). Keep the plugin ID.
Assembly and file versions follow this value. A snapshot suffix cannot
distinguish two builds to the host.

Use the fourth component for a correction or dependency update, the third
for a feature batch and the second for a major feature. Reset components
to the right of the one increased. Number development snapshots and
release candidates separately within the upcoming version. Never reuse
a build identity. Retain the original bytes and qualification record.

Only the existing catalogue-only promotion of an accepted, unchanged Beta
may keep its submitted version. Reuse its original tag and installer.
A changed package needs a new version and its own qualification.

## Trace a development snapshot

Use paired Git checkouts with the canonical HTTPS origins. Choose a new
snapshot number for the four-part version and the intended cache profile.
Run one build at a time in a dedicated development checkout. The command
uses development Core references and requests the ordinary packaging path.

```powershell
pwsh -NoProfile -File build/Development-Snapshot.ps1 -Number 001 -CacheProfile Medium
```

Keep the printed SHA-256 separately with the review record. Retain the ZIP,
manifest and `snapshot.json` together under
`artifacts/snapshots/<version>_dev.001`. The JSON records both checkout
revisions, dirty flags, local overrides, Core pin and version, cache profile
and artifact hashes. The digest identifies the reviewed record. It does
not authenticate a publisher. The reusable staging directory is
`artifacts/snapshot-build`. Keep snapshot files out of release uploads.

For comparison, set `$snapshot` to that numbered directory and
`$reviewedHash` to the independently retained record digest. Use a fresh
plugin checkout and sibling Core checkout at the recorded commits.

```powershell
$zip = Get-Item -Path "$snapshot/UnphasedNina.*.zip"
./build/Development-Snapshot.ps1 -Record "$snapshot/snapshot.json" `
    -RecordSha256 $reviewedHash -Installer $zip.FullName -CacheProfile Medium
```

The comparison only establishes matching source inputs. A dirty snapshot,
local overrides, a different revision, version, pin or profile require a new
build and qualification. A record cannot reconstruct uncommitted changes.
For a match, follow the new-build checklist below, including public source
access, SourceLink, package and host checks. Never relabel a development ZIP.
The existing catalogue-only promotion procedure applies to an accepted Beta.

Git-free exports omit revision claims and cannot produce release evidence.
After a Base package build from an export, run
`tests/Test-ExportProvenance.ps1 -Checkout <plugin-root>`. Repeat inside an
unrelated Git tree and compare the reported hashes. For a clean Base
snapshot run `tests/Test-SnapshotTrace.ps1` with `-Checkout` pointing to its
build checkout, `-SnapshotDirectory` pointing to the numbered directory and
`-WorkDirectory` pointing to a new temporary directory.

## Release checklist

Keep one record per decision. For each row record the result, evidence link,
reviewer and date. Mark reused evidence with its original version and reason.
A failed, missing or pending prerequisite blocks the next dependent step.
Track catalogue acceptance separately from GitHub publication.
Keep one durable copy of each required evidence item before hosted reports expire.
Link it from the checklist. Preserve independent download checks, original digests
and the reports connecting the candidate, tag and published files.

| Step | New build | [Catalogue-only promotion](#promote-an-accepted-beta) |
| --- | --- | --- |
| 1. Scope | [Choose Stable or document a Beta exception](#choose-the-release). Check version, notes, host claims, source and Core pin. | Confirm merged Beta, original tag, reviewed hashes and unchanged claims. |
| 2. Build | Check all [six stages](#automated-release-checks), dependencies, licences and notices. | Link original passing run. |
| 3. Package | [Review](#review-the-package) public sources, symbols, manifest, ZIP and download proof. | Recheck published bytes and accepted manifest. |
| 4. Regression | Apply the highest [qualification level](#qualification-levels) and resolve open findings. | Validate the single channel deletion. |
| 5. Hosts | [Test this ZIP](#verify-the-candidate-in-nina) on every claimed host. | Retain only the exact ZIP's tested claims. |
| 6. Risk | Record visual, performance, memory and security evidence or justified reuse. | Review intervening issues and security advisories. |
| 7. Decision | Obtain owner approval for the exact candidate and exceptions. | Obtain separate approval for Stable distribution. |
| 8. Publication | [Tag, compare and approve](#tag-and-approve), then [verify](#verification-and-recovery). | Keep existing tag, assets and GitHub prerelease status. |
| 9. Catalogue | Check anonymous downloads and [submit](#submit-to-the-nina-catalogue). | Check anonymous downloads and submit a separate promotion PR. |
| 10. Acceptance | Record merge, listing, download and upgrade results. | Verify Stable visibility, clean install and upgrade from an older version. |

Use the sections below as instructions for these rows. Link existing results
directly. Reopen only checks affected by changes or unresolved findings.

## Choose the release

Review the [feature scope](../CONTRIBUTING.md#feature-scope) against the exact candidate and its [verification evidence](PLUGIN-VERIFICATION.md). Limit claims to qualified versions and paths. Resolve incompatible dependencies before release. For compatible work scheduled separately, record the limitation, owner and review trigger. Keep every required release check.

**Stable is the default for new builds**, including new features. Choose the
channel in step 1 and confirm it with the owner in step 7. A Stable build goes
directly to the normal catalogue review without a preliminary Beta.

- Levels 1 and 2 normally go directly to Stable.
- At level 3, review hardware, compatibility and migration risks before
  choosing Stable. Use Beta when opt-in feedback would resolve a specific risk.
- At level 4, recommend Beta for broad changes such as a new renderer. The
  owner can approve direct Stable distribution after full qualification.

For a Beta exception, record owner approval, what users should exercise and
the conditions for promotion. Set `RELEASE_CHANNEL` to `Beta` in the reviewed
candidate commit. Revert that setting to `Release` when preparing the next
new build unless a fresh exception is approved. Never edit a published tag.
Neither channel waives qualification or publication controls. Marking a release
as GitHub's latest remains a separate decision.

| Decision | Beta | Stable |
| --- | --- | --- |
| `RELEASE_CHANNEL` in [windows.yml](../.github/workflows/windows.yml) | `Beta` | `Release` |
| Manifest | `Channel` is `Beta` | Omit `Channel` |
| GitHub release | Prerelease | Regular release |
| `MARK_LATEST` | `'false'` | `'false'` unless an advancing stable release is approved as latest |

Both channels use the Release build configuration. The plugin channel is
independent of the installed N.I.N.A. channel. A new Stable build needs its own higher
version, candidate, host tests and tag. To distribute an accepted Beta unchanged,
use the [catalogue-only path](#promote-an-accepted-beta).

- Set a new four-part `Version` in [Plugin.props](../build/Plugin.props).
  Each component is an integer from 0 to 65534 without leading zeroes.
  Preserve `PluginId`. Review `MinimumNinaVersion`, the plugin name, repository,
  descriptions and artwork. Check the corresponding [Core pin](../UnphasedCore.pin).
- Write `docs/releases/<version>.md` with the exact heading
  `# Unphased Nights <version>`, a blank line and reviewed public text.
  Start the body with `Requires N.I.N.A. <minimum> or later on Windows x64.`
  Use the four-part `MinimumNinaVersion` from the project. Verify that the
  manifest, assembly, Plugin Info panel, catalogue description and README
  all give that same minimum. Identify earlier test results by plugin build
  and keep them separate from the current installer's results.
  Describe changes, including size or dependency changes, and regression hosts.
  Check the [N.I.N.A. downloads](https://nighttime-imaging.eu/download/)
  and list the exact Stable version and applicable Beta, including the RC
  designation when offered. In `build/Nina.props`, keep the SDK minimum and
  current Stable target separate. Include a Minimum row when they differ.
  Leave `NinaNightlyTarget` empty unless claiming support for an exact build.
  For a claim set its full version, add `Nightly (<version>)` to the targets
  sentence on every current surface and add a matching Nightly row to the
  matrix. Preserve the wording of prior releases.
  Use `Pending host verification` for untested rows in drafts. Before
  publication require `Passed` on all listed rows, backed by observations
  of the same final installer. Rebuild and recheck after any notes change.
  The build appends the source link. Never edit generated
  notes or manifests.
- Commit the version, notes, pin and workflow settings together with the
  intended source. Review the full plugin SHA and Core SHA independently.
  Keep both histories browsable, including the native renderer, build inputs
  and licence files. Check the public trees and history for credentials,
  personal data and operational material before exposing them.
- Keep a release record with the version, channel, commits, dependency
  versions, test results and exclusions, asset digests, host evidence,
  Actions run links, approvals and catalogue outcome. If source, settings,
  notes or shipped bytes change, apply the [qualification levels](#qualification-levels) to the replacement.
  Never move an existing release tag or replace published assets.

## Automated release checks

This is the execution order in [Windows checks](../.github/workflows/windows.yml).
The Windows build job has read access. Only the protected publication job on
Ubuntu requests contents write access.

```text
WHEN manually dispatched
    Require main at the full SHA supplied by the reviewer.
    This prevents a moving branch from changing the candidate.
WHEN a four-part version tag is pushed
    Require a newly created tag. Rebuild to prove which source produced the release.
OTHERWISE
    Do not start a build for an ordinary branch push.

FOR EITHER RUN
    Check out full plugin history without retaining Git credentials.
    Preserve Git file bytes so source checksums match debugger symbols.
    Read the Core pin and clone that public revision to avoid a moving branch.
    Set up .NET and Python. Run the six timed stages in order.
    1. Build and test Core, then build and verify the resource manifest.
    2. Restore locked dependencies and verify the release-mode build.
    3. Compare cached and consumed Core assemblies with the pinned package.
    4. Restore and build the plugin solution with release metadata.
    5. Run the plugin regression tests against that build.
    6. Package and verify assets, licences, manifest, sources, symbols and provenance.
       Extract the verified ZIP in the fresh qualification directory. Require the
       pinned Core ABI test to load its native bridge. For Medium, also decode
       the bundled 16K photo, check the selected recipe and elevation, and
       render terrain shadows at 100% and 650% without a GPU or a user profile.
       Exercise rejection cases, summary tests and offline publication tests.
    Report both NUnit suites even if a stage failed.
    Retain the three-file bundle and provenance once, plus symbols and a test report.
    For a manual candidate, run the read-only candidate-proof command.
    Download the just-uploaded artifact through the publisher's API path.
    Stop on any mismatch or download error. No release is created.

FOR A TAG
    Resolve the selected successful manual run for the same main SHA.
    Verify attempts, artifact IDs and digests, refs, Core pin, channel and asset hashes.
    Verify both downloads and compare the tag output with candidate evidence.
    Emit a digest of the review so the publisher can check the same evidence.

ONLY FOR A SUCCESSFUL NEW TAG ON THE PUBLIC SOURCE REPOSITORY
    Wait for protected release approval. Serialize publication jobs.
    Require the exact acknowledged SHA before using the publication token.
    Fetch the two publisher scripts at that SHA and verify their pinned hashes.
    Recheck the approved digest, refs, runs and assets to detect any change.
    Create a draft on the existing tag. Upload the three verified files.
    Download them again and check hashes, draft metadata and inventory.
    Recheck refs and evidence, then publish with the reviewed channel and latest flag.
    On failure, stop and inspect the run and any existing draft before recovery.
```

The workflow does not create tags, operate N.I.N.A., verify anonymous public
access or submit a catalogue PR. The operator owns those checks. A failed
build or comparison blocks publication even if review artifacts are available.

## Build and verify

The default Medium profile includes 16K lunar photography and 16 ppd elevation.
The packager downloads the public archive pinned in [Lunar-Medium.json](../build/Lunar-Medium.json)
to the ignored artifacts directory. For an offline cache input, set
`UNPHASED_MEDIUM_ARCHIVE` to an absolute path to the exact ZIP. Both routes
verify the archive digest. Only the nine named members enter the installer,
with fixed timestamps. The verifier checks each length and SHA-256, rejects
unexpected paths, and records the cache identity in the provenance file.
See [third-party notices](../THIRD-PARTY-NOTICES.txt) for credit and usage.

The workflow installs the exact release SDK in an isolated directory and
checks the selected version, .NET 8 SDK and Windows Desktop runtime.
A Windows cache keyed by Core revision and the validation script stores only
the two compiler input wheels, Vulkan headers and customised runtime. Missing,
unexpected or corrupt inputs take the clean build path. On a hit, both the
workflow and Core verify file digests. Only qualified manual builds can save
the cache. A new Core revision requires fresh inputs. The locked NuGet and
generated Core package checks stay independent of this cache.

The Assets stage builds a separate terrain reference once from clean pinned
Core and holds its digests in process memory. Each verifier rechecks the
reference and compares the ZIP contents. Changed reference bytes fail.
Standalone verification in a fresh process always rebuilds it.

The report lists the ten slowest executed cases without parameters.
Download the Markdown test report from the run for 14 days. It stays outside
the publication files. Successful checks link both source revisions and show
the installer SHA-256 checked against provenance. NUnit timings exclude build
time. Failed suites list up to 20 failing test names without arguments.

The job summary separates conditional skips from explicit opt-in cases.
Expand each group to read the reasons recorded by NUnit. Runner totals exclude
unselected explicit tests. The installer checks select individual explicit
cases again after packaging. They must run and pass exactly once. Their
results are listed separately to avoid counting the same cases twice.
Base packages have no bundled imagery and only require the bridge check. Missing or inconsistent reports prevent a successful
qualification. To reproduce the summary after local release checks, run
`python -B build/test_summary.py artifacts/qualification/results` in the plugin
checkout. The default local command still runs all six stages in order.

Use `-CacheProfile Base` on Invoke-ReleaseChecks.ps1 for a separate no-map
control in fresh checkouts. Hosted builds use Medium. Custom caches and
higher-resolution packs are outside these profiles. Review inventory changes
and source licensing together before changing the pins. Keep the matching
Core symbol package in the generated feed through qualification.

The Windows project compiles the terrain bridge from the pinned Core
checkout. The three top-level terrain files are `UnphasedTerrain.dll`,
`Unphased.Wgpu.2553D71226C96F97.dll` and `Terrain-NOTICES.txt`. The Orrery has its own
runtime under `renderer/`. Preserve both copies. The verifier rebuilds
the terrain payload from a clean Core checkout and compares every byte.
Test startup in both panel orders and CPU recovery with the bridge absent
from a disposable copy. Restore the entire previous package on rollback.

Use Windows x64, PowerShell 7.3 or newer, Git, the [required .NET SDK and
runtime](../README.md#build-from-source) and Python 3 with pip. Core obtains
and checks the pinned native inputs. For an offline build, point
`ATLAS_ORRERY_WHEELS` to a directory containing the Zig and wgpu wheels,
`Vulkan-Headers-1.3.296.zip` and the Vulkan-only `wgpu_native-release.dll`.
All four SHA-256 digests must match the pinned Core checkout. See
`build/Restore-VulkanInputs.ps1` and `build/Restore-VulkanRuntime.ps1` in Core.

Start in an empty directory with a fresh shell and fresh sibling clones.
Use the reviewed main commit. The commands read the version from the
project and the channel from the checked-out workflow.
A local run with a different channel only tests packaging. It leaves the
workflow channel, version and release notes unchanged. For a new Stable build,
commit the stable channel, a higher version and matching notes together.
Do not reuse a build directory between runs or channels. Stop on any failure.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$reviewedPluginCommit = Read-Host 'Reviewed full plugin commit SHA'
if ($reviewedPluginCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Expected a full SHA' }
git clone -c core.autocrlf=false https://github.com/zakky2k/unphased-core.git
git clone -c core.autocrlf=false https://github.com/zakky2k/unphased-nina-plugin.git
Set-Location unphased-nina-plugin
git switch --detach $reviewedPluginCommit
$pin = [xml](Get-Content -Raw UnphasedCore.pin)
git -C ../unphased-core switch --detach $pin.Project.PropertyGroup.UnphasedCoreCommit
$props = [xml](Get-Content -Raw build/Plugin.props)
$version = $props.SelectSingleNode('//Version').InnerText
$tag = "v$version"
$setting = Select-String -Path .github/workflows/windows.yml -Pattern '^  RELEASE_CHANNEL: (Beta|Release)$' -CaseSensitive
if (@($setting).Count -ne 1) { throw 'Check the workflow channel' }
$channel = $setting.Matches[0].Groups[1].Value
$check = @{ Revision = $reviewedPluginCommit; Channel = $channel }
# Only when verifying an existing release tag, also set $check.Tag = $tag
./build/Invoke-ReleaseChecks.ps1 @check
./tests/Test-ReleaseGuards.ps1
python -B tests/test_publication.py
python -B build/publication.py artifacts/release artifacts/publication.zip
```

Use the full check above on a clean committed checkout. It runs the
dependency and packaging scripts in order. Never supply a GitHub token to
offline tests. A local run creates neither a hosted candidate nor a release.

Inspect the three files under `artifacts/release/` and compare each SHA-256
with `UnphasedNina.<version>.provenance.json`. Keep the provenance and
matching symbols with the review record. The JSON is unsigned, so confirm
its origin from the actual workflow run.

| Published file | Verify |
| --- | --- |
| `UnphasedNina.<version>.zip` | Installed plugin, runtime files, notices and `SOURCE.txt` linking to both public source commits |
| `UnphasedNina.<version>.manifest.json` | Schema, GUID, version, minimum host, channel, repository, versioned URLs and installer SHA-256 |
| `UnphasedNina.<version>-notes.md` | Reviewed text, tested host claims and matching source link |

Open the plugin and Core links in `SOURCE.txt` and the generated notes without
signing in. Both must identify full, immutable commit IDs. Clone the two public
repositories as siblings, check out those revisions and verify the plugin
commit's `UnphasedCore.pin` names that exact Core commit. The hosted check
requires anonymous access to both source trees and reads the public pin.
Local packaging verifies the committed identities offline. From the plugin
folder run `dotnet build UnphasedNina.slnx -c Release` and
`dotnet test UnphasedNina.slnx -c Release --no-build`. Run the Core tests
separately in its sibling checkout. A contributor must be able to build
and test with public inputs alone. Packaging requires Git history.

## Deterministic inputs

Development uses the highest installed stable 10.0.4xx SDK from 10.0.404. Verify `dotnet --version` from the checkout and project directory. Previews and other feature bands do not qualify. Keep the .NET 8 runtime prerequisites.

CI and release builds require exactly **10.0.404** from `releaseSdkVersion` in the root `global.json`. Extract the verified Microsoft SDK archive into a separate empty directory. Include any required .NET 8 runtimes in that installation. In a fresh shell set `DOTNET_ROOT` to that directory, prepend it to `PATH` and check `dotnet --version` and `dotnet --info` before restore. Use the same shell through packaging and close it afterwards. A shared installation with a later patch can select the wrong SDK. For direct release commands pass `-p:UnphasedRelease=true` through restore, build, test, pack and publish. Keep the SDK verification log with the output hashes.

The shared Atlas SourceLink path
is `/_core/` at the pinned revision. Use LF checkouts for reproducible source checksums. One local pass is sufficient for routine changes. Repeat clean builds when
investigating reproducibility or changing toolchains, archive formats or
native build inputs. The hosted tag rebuild still has to match all three
candidate assets, including the exact installer.

## Qualification levels

Apply the highest relevant level to the complete change since the last
qualified build. Include inherited checks and any open findings. Escalate
uncertain scope to full qualification. A small final diff cannot downgrade
an unqualified architectural change.

| Level | Changes | Additional work |
| --- | --- | --- |
| 1 | Documentation or reporting only | Review the diff, test affected controls and establish runtime equivalence. |
| 2 | Routine plugin behaviour | Exercise affected UI, settings, upgrades and regressions. |
| 3 | Rendering, packaging, dependencies or runtime inputs | Cover affected hardware, fallback and recovery, scientific accuracy, performance, memory, isolation and cache compatibility. |
| 4 | Architecture, broad changes or uncertain impact | Full installed-host, multi-machine, visual, scientific, recovery, upgrade, rollback and security review. |

Levels 1–4 apply to new builds only. Each retains the six build stages, package checks, provenance,
licensing, publication controls and exact candidate-to-tag comparison.
Verify install, startup, loaded files and basic function on the exact minimum
and each claimed host version using the selected installer. Run a fresh install
on a representative host. Never inherit a tested-version claim from another ZIP.

For extended tests only, record the previous and current revisions, Core pins,
ZIP hashes, changed inputs, host and hardware versions, original result links,
affected tests repeated, exclusions with reasons and reviewer approval.
Compare runtime sources, build commands, SDK, dependencies, native inputs,
resources, configuration and extracted payload hashes. Investigate every
difference. For metadata-only changes, document how equivalent executable
code and resources were established. A matching filename or a documentation
commit message is insufficient. Repeat affected tests if equivalence is
unproven. Missing evidence, unresolved failures and pending approvals stay open.

## Review the package

Apply these checks to the actual hosted candidate before creating a tag.
Record evidence for each decision. A passing build cannot establish host
compatibility or distribution rights.

- **Source and provenance.** Open the manifest's `Repository` without signing
  in. It must lead to the [plugin source](https://github.com/zakky2k/unphased-nina-plugin)
  with real history and the workflow. Follow the pin to the exact
  [Core source](https://github.com/zakky2k/unphased-core) including the native
  renderer. Verify clean anonymous builds. Check the shipped DLL revisions,
  matching PDB identities and SourceLink mappings. Retrieve the authored
  documents anonymously at both commits and compare their checksums with
  the PDBs. Keep both exact public revisions accessible for the lifetime of the release.
- **Dependencies.** Compare the installer with the previous release, the
  production lock, Core's `build/Orrery-Package.ps1` and the assemblies in
  each supported host. Remove unnecessary duplicates. For any retained
  duplicate, document why it is needed and verify the actual loaded paths,
  versions and isolation. Open the Orrery on a clean installation and
  after an upgrade. Check that the plugin folder contains no stale scene
  scripts, ClearScript binaries or private Newtonsoft.Json assembly.
  Verify that the renderer loads its own SkiaSharp files and that the
  plugin leaves the host's dependencies intact.
- **Licences and attribution.** Inspect the ZIP itself. Check the MPL-2.0 licence,
  `SOURCE.txt`, asset credits, third-party notices and every referenced
  licence text. Confirm `orrery/ASSETS.md` resolves to
  `orrery/THREE-LICENSE.txt`. Check both `THIRD-PARTY-NOTICES.txt` and
  `renderer/NOTICES.txt` for `atlas_gpu.dll`, SkiaSharp and wgpu-native.
  Reconcile native binaries, shaders, fonts and
  imagery with their sources and redistribution permissions.
- **Size and runtime changes.** Compare compressed sizes with the previous
  release and the limits in [Package-Plugin.ps1](../build/Package-Plugin.ps1).
  Explain significant changes, including bundled planet images where relevant.
  For changes to native rendering, explain the reason and verify first-frame
  behavior on Vulkan and software fallback. Reject obsolete WebView2 files
  in the plugin directory.

## Publish on GitHub

### Activation requirements

Before enabling hosted publication, verify both public repositories and
their branch and tag protections. Restrict ref creation, changes and deletion
to the authorised Git writer. Verify the publisher cannot create even a
missing tag. GitHub contents write permits more than release management.
Keep publication disabled if this authority cannot be controlled.

Configure the `release` environment for release tags only, with required
owner review and no administrative bypass. Check reviewer eligibility and
the initiating identity. Keep `RELEASE_CONTROLS_SHA` unset at repository
and organisation level. A matching variable alone cannot enforce approval.
Check available Actions capacity for both runs and obtain approval before
each hosted operation. If publisher scripts change, review them and update
both SHA-256 pins in the workflow using the LF bytes stored in Git.

### Prepare and review

1. Open **Actions → Windows checks → Run workflow** on `main` and supply
   the reviewed full SHA as `revision`. Keep main at that SHA through
   publication. Confirm the repository, workflow path, event, ref, run ID,
   attempt, commit and successful result in [the run](../CONTRIBUTING.md#read-a-github-actions-run).
   Confirm `python -B build/github_release.py candidate-proof` passed after
   upload. This tests retrieval during the run. The later tag comparison
   independently requires a completed successful candidate.
2. Download `symbols-<run ID>-<attempt>` and `publication-<run ID>-<attempt>`.
   Verify the artifact IDs and transport digests against the run. The latter
   contains `publication.zip` and the provenance JSON. Compare the three file
   hashes with provenance and verify both external PDB hashes against its
   symbols list. The plugin PDB is inside the installer. Transport ZIP timestamps can differ.
3. Complete the [package review](#review-the-package) and
   [installed-host checks](PLUGIN-VERIFICATION.md#installed-host-qualification) on the hosted
   installer. Stop if evidence is missing or any required check fails.
4. Multiple successful runs are allowed. Select one completed successful run
   on main. Copy its candidate identifier from the summary into the repository
   Actions variable `RELEASE_CANDIDATE` before tagging. Check each field against
   the run and its publication artifact. The format is
   `commit:runID:attempt:artifactID:sha256` with full lowercase hex digests
   and no `sha256:` prefix. The digest covers the transport artifact.
   Retain the value through approval. A missing, changed or stale selection
   blocks publication. Do not define an environment override.
5. For a transient failure use **Re-run all jobs** after inspecting the failure.
   Only the current attempt with its own artifacts qualifies. Review the new
   evidence and refresh the selection for a retried candidate. Repeat the tag
   checks and environment approval if the attempt changes. A publisher-only
   retry cannot reuse an earlier build. If any draft or release may exist,
   stop and reconcile it before considering any retry. Never retry writes blindly.

### Verify the candidate in N.I.N.A.

In the reviewed checkout, use the matching hosted ZIP and manifest from
the same extracted artifact. Retain the version and tag variables from
[Build and verify](#build-and-verify). Always pass the version explicitly.

```powershell
$assets = Read-Host 'Directory containing the extracted candidate files'
$base = Join-Path $assets "UnphasedNina.$version"
$install = @{ Version = $version; InstallerZip = "$base.zip"; ManifestFile = "$base.manifest.json" }
./build/Install-UnphasedRelease.ps1 @install -StageOnly
```

Follow the [installed host qualification checklist](PLUGIN-VERIFICATION.md#installed-host-qualification)
for staging checks, test profiles, required versions, in-app checks, restart
and rollback. After staging and backing up the approved test installation,
close N.I.N.A. Set `$exe` to the absolute path of the selected `NINA.exe` and
run `./build/Install-UnphasedRelease.ps1 @install -NinaExecutable $exe`.
Retain the backup path. Never deploy from the general build output.

Recheck required downloads before approval. If a required channel has moved,
update the candidate and repeat affected qualification. Failed or pending
required hosts block publication. If the minimum fails, fix the problem
or raise the minimum to a verified build and recheck all claimed hosts.
Nightly alone is optional unless named in the release. Test a named claim on
that exact build or withdraw it and requalify the revised candidate. Record
optional skips, failures and unavailable hosts separately with the release
record. Investigate shared regressions on required hosts before proceeding.

Before tagging, check the installed-host record against the final ZIP. Keep
the JSON array and the underlying logs outside the source and release assets.
Supply one result per matrix row. The label and version must match exactly.
Use the lower-case SHA-256 of the same installer for every result. Example
entry in the array, with placeholders to replace:

```json
{"channel":"Stable 3.2","version":"3.2.0.9001","installerSha256":"<64 hex digits>","status":"passed","evidence":"<reviewed host report reference>"}
```

```powershell
python -B build/verify_compatibility.py --directory $assets --results $hostResults
```

Review each evidence reference against the actual installed files, renderer,
restart and rollback results. The script checks consistency and cannot
authenticate an operator observation. Running without results checks only
the draft source and any supplied package.

### Tag and approve

After approval, set `RELEASE_CONTROLS_SHA` **only in the protected release
environment** to the full reviewed main SHA. Have the authorised writer
create the new `v<version>` tag on that exact commit and push that tag only.
The publisher never creates the tag. Verify the public tag resolves to the
candidate commit, including the target of an annotated tag.

Inspect the tag run before approving the environment. Confirm both runs are
the reviewed attempts on the correct repository and workflow. Compare the source
commits, channel, Core package hash, three asset hashes and release notes.
Review the job summary, evidence digest and pending deployment. If the
installer differs from the tested bytes, withhold approval and investigate.

For an optional offline preview, use the verified tag checkout with the
matching Core feed. Set `$candidateJson` to the manual run's provenance
file and `$tagAssets` to the extracted tag output in a separate directory.

```powershell
./build/New-ReleaseDraft.ps1 -Tag $tag -Channel $channel -CandidateRecord $candidateJson -Directory $tagAssets
```

Approve the protected deployment only after these checks pass. Clear the
environment acknowledgement after publication or cancellation.

### Verification and recovery

Without signing in, download all three published assets. Compare their hashes
with the tag record. Verify the release flags, latest designation, manifest
links, artwork, source, tag and SourceLink again. Keep previous downloads
available at their original URLs. Keep the manifest used for submission.

If a run times out or leaves a partial draft, retain the release ID and
inspect its current state. Leave incomplete drafts unpublished. Never
automatically retry, replace files, move tags or delete releases. Withhold
catalogue submission on any discrepancy and decide whether to withdraw or
issue a new version.

## Manually install a published release

Use the reviewed checkout for the published tag. Set `$version` from
`Plugin.props` as above, verify the release URLs and close N.I.N.A.
For an approved installation, run
`./build/Install-UnphasedRelease.ps1 -Version $version -NinaExecutable $exe`
with the actual host executable path. Omitting the local file arguments
downloads the published manifest and ZIP. Keep the printed backup path.
Use `-StageOnly` for inspection without replacing the installed plugin.

## Submit to the N.I.N.A. catalogue

These instructions cover a newly published version. For an accepted Beta
with unchanged assets, use [promotion](#promote-an-accepted-beta).

The build checks current host claims against `build/Nina.props`, including
the locked SDK, listing, About, current notes, README and generated manifest.
Historical reports stay attached to their original versions. Keep the declared
targets separate from the results for a particular ZIP.

After publication, use the same open review for a revised submission when
the maintainer requests corrections. Replace the proposed manifest at its new
version path, preserving previously merged versions. Include the plugin name,
version and channel in the title. Copy the minimum and qualification targets
sentences from the notes into the body and include the actual results and
installer SHA-256. Verify a fresh snapshot of the PR and its manifest at the
same head revision. Run from the plugin root with the approved assets present.

```powershell
gh pr view $number --repo isbeorn/nina.plugin.manifests --json title,body,files,headRefOid > artifacts/pr.json
python -B build/verify_compatibility.py --directory artifacts/release --results $hostResults --pr artifacts/pr.json --proposed $manifestAtPrHead
```

This separate read-only comparison does not require network access during the
build. Repeat it after edits to the catalogue PR. The check compares the
submitted manifest byte for byte and does not attest that host tests ran.

1. Follow the [catalogue submission guide](https://github.com/isbeorn/nina.plugin.manifests#readme).
   Use the published manifest unchanged as `manifest.json` under
   `manifests/<first letter>/<plugin name>/<minimum host version>/<plugin version>/`.
   Run the catalogue validator (`node gather.js` after installing the catalogue's
   dependencies) and confirm this manifest passes. Preserve the GUID. For a
   rename, move the existing name directory, increase the version and check
   for leftover installations.
2. The human maintainer must review, understand and test the code, verify
   security, privacy, licensing, provenance and distribution rights, and
   accept responsibility for maintenance and support. Confirm that N.I.N.A.
   may publish the manifest and direct users to the download. Disclose material
   [AI assistance](https://github.com/isbeorn/nina.plugin.manifests#ai-assisted-development).
3. Open the catalogue PR with links to the public tag, Core pin, both
   Actions runs and release. Copy the full “Requires N.I.N.A.” sentence
   from the release notes into the PR description. Check the version
   against the manifest and catalogue path. Report the exact hosts tested, installer
   checksum, dependency and size changes, and attribution checks. Address
   each outstanding review comment with evidence. Publication alone does
   not establish catalogue acceptance.
4. Archive the submitted file as `catalogue/manifest.<version>.json`.
   After merge, check that the correct channel and minimum host see the
   update, the download and checksum work, and existing installations
   upgrade successfully. Record the PR outcome and storefront result.

## Promote an accepted Beta

Use this route only after the Beta catalogue PR has merged. Check current
[catalogue guidance](https://github.com/isbeorn/nina.plugin.manifests#readme)
and outstanding review comments. Confirm the published tag still resolves to
the approved source and verify the original release assets anonymously against
the review record, including the notes. Stop on changed inputs, unresolved
risks or missing evidence. A changed package follows the new-build checklist.

After owner approval, propose one edit to the accepted version's existing
`manifest.json`. Remove only the final `Channel` property and its preceding
comma. Preserve every other byte, including line endings. Use the title
`Promote Unphased Nights <version> to Stable`. Include the original minimum
and qualification sentences, actual results, installer SHA-256 and links
to the accepted PR, original release and supporting evidence.

Export the promotion PR with `gh pr view --json title,body,files,baseRefOid,headRefOid`
in the catalogue repository. Verify the base is the upstream catalogue and
read the manifest blobs directly from the indicated base and head commits.
Avoid checkout line-ending conversion. Supply the reviewed hashes independently
of these snapshots. From the plugin root run

```powershell
python -B build/verify_promotion.py --directory $releaseAssets --version $version `
  --manifest-sha256 $reviewedManifestHash --zip-sha256 $reviewedZipHash `
  --notes-sha256 $reviewedNotesHash `
  --accepted $manifestAtUpstreamBase --pr $prJson --proposed $manifestAtPrHead
```

The offline check cannot establish a merge, authenticate snapshots or grant
approval. Run the catalogue validator on the proposed tree and repeat both
checks if either revision changes. Keep the published Beta manifest and
its archive intact. No new build, tag, GitHub release or native qualification
run is needed for this edit. Existing Beta users already have this version.
Check the Stable listing and distribution after merge as in step 10.
