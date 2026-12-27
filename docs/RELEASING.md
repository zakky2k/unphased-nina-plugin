# Releasing Unphased Nights

This guide covers the N.I.N.A. plugin. The standalone Unphased Atlas product has its own
lifecycle and procedure.

## Automated release checks

Use the fresh checkout instructions below, with the exact Core revision from
the plugin pin. In PowerShell 7, run the same checks as Windows checks from
the plugin root. Supply the full SHA you reviewed independently.

```powershell
./build/Invoke-ReleaseChecks.ps1 -Revision $reviewedPluginCommit -Channel Beta
./tests/Test-ReleaseGuards.ps1
```

For stable use `-Channel Release`. To verify an existing source tag, also pass
`-Tag v1.11.1.0` with the actual version from Plugin.props. Use a fresh pair
for every run. Do not run the individual packaging commands below first.
The automated workflow builds base packages only.

The workflow records the reviewed channel in `RELEASE_CHANNEL` in
[windows.yml](../.github/workflows/windows.yml). Set it to Beta or Release
before reviewing the candidate. A manual run checks main
against the supplied SHA. A push of the corresponding four-part source
tag must resolve to the same commit and version. Do not reuse a version
for a changed channel. Both runs require separate release approval.

The runner checks out Core from its public origin, runs Core tests,
builds and checks the resource manifest, qualifies locked dependencies,
and runs the production build, tests and native packaging. It compares
the production restore with the lock and generated Core package. It
checks package inputs, notices, the source snapshot, symbol identities,
SourceLink mappings and authored document hashes. Review the four assets
and the versioned provenance JSON under `artifacts/release/`. Keep the
matching Core and renderer PDBs in the symbols subdirectory for debugger checks.
The read-only build retains review artifacts. Only the separate protected
tag publisher can publish a release. Failed checks prevent artifact upload.

Verify both builds on the authoritative source repository before using
their records. Check the run IDs, events, channel, source tag, commits and
asset digests. The JSON files support comparison. They carry no signature.
Confirm anonymous source retrieval and live SourceLink resolution separately.

## Build and verify

Use Windows x64, PowerShell 7, Git, the [build requirements](../README.md#build-from-source)
and Python 3 with pip. Core downloads and verifies the pinned Zig and wgpu
wheels. For offline native inputs, set `ATLAS_ORRERY_WHEELS` to a directory
containing the exact wheels listed in Coreâ€™s `build/Build-NativeOrrery.ps1`.

Use fresh sibling clones with canonical GitHub origins. Preserve Git source
bytes so debugger checksums match the files retrieved through SourceLink.
A clean Git status alone allows newline conversion. Start from an empty
directory and set `$reviewedPluginCommit` to the reviewed full commit ID.
The [plugin version](../build/Plugin.props) must already be committed.

```powershell
git clone -c core.autocrlf=false https://github.com/zakky2k/unphased-core.git
git clone -c core.autocrlf=false https://github.com/zakky2k/unphased-nina-plugin.git
Set-Location unphased-nina-plugin
git switch --detach $reviewedPluginCommit
$pin = [xml](Get-Content -Raw UnphasedCore.pin)
git -C ../unphased-core switch --detach $pin.Project.PropertyGroup.UnphasedCoreCommit
```

Stop on any failed command. Use a fresh shell, checkout pair and package
directory for each channel. Both channels write the same filenames.
The dependency check regenerates Core, verifies the third-party lock
and checks the consumed assembly. The release build verifies both the
consumed and packaged Core DLLs and the plugin symbol mapping.

```powershell
$env:NUGET_PACKAGES = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
pwsh -NoProfile -File build/Qualify-ReleaseDependencies.ps1
if ($LASTEXITCODE) { throw 'Dependency qualification failed.' }
$version = ([xml](Get-Content -Raw build/Plugin.props)).SelectSingleNode('//Version').InnerText
pwsh -NoProfile -File build/Build-Release.ps1 -Tag "v$version" -Channel Beta
```

For stable packaging use `-Channel Release`. The stable manifest omits
`Channel`. The base packages require no external cache. Optional cache
bundles require a trusted validation script supplied through
`UNPHASED_CACHE_HELPER` for both packaging and verification. Omit
`-AtlasCacheSetPath` and `-MarsCacheZipPath` for independent base builds.
Follow the [workflow prerequisites](../CONTRIBUTING.md#read-a-github-actions-run)
before any hosted run. Confirm the distribution destination and verify
public access to the matching sources before publication.

`-Tag` takes the four-part release version with a leading `v`. Use `-Channel Beta` for
the opt-in beta channel. The distribution destination defaults to the
[plugin source repository](https://github.com/zakky2k/unphased-nina-plugin).
`-Repository owner/repository` can set a different distribution destination.
The source always comes from the current committed checkout. The manifest `Repository` identifies [the plugin source](https://github.com/zakky2k/unphased-nina-plugin) as defined in `build/Plugin.props`. The `-Repository` option controls the homepage, featured image and release downloads, including the notes and source snapshot.

Pass `-MarsCacheZipPath` with a verified Atlas Mars export to bundle it in the installer.
This can be used together with the existing Moon cache input. N.I.N.A. opens the
bundled Mars map when there is no installed Mars cache. Importing a cache through
**Image Cache â†’ Import** installs it independently and gives it precedence.

The script runs the Release build and tests, then writes the ZIP and manifest to
`artifacts/release/`.

- `UnphasedNina.<version>.zip`
- `UnphasedNina.<version>.manifest.json`
- `UnphasedNina.<version>-source.zip`
- `UnphasedNina.<version>-notes.md`

It validates the manifest against the vendored N.I.N.A. schema and verifies the
installer checksum, its versioned URLs, the existing plugin GUID, the bundled
MPL-2.0 licence, and the DLL source revision. It compares the source ZIP with
fresh exports of the plugin commit and pinned Core commit. The installer includes
`SOURCE.txt`, which identifies the matching public source asset. The snapshot
includes the plugin source, build inputs and applicable licence notices.
Extract both sibling directories under a fresh folder. From the extracted
`unphased-nina-plugin` directory run `dotnet build UnphasedNina.slnx -c Release`
and `dotnet test UnphasedNina.slnx -c Release --no-build`.
The archive supports building without Git. Release packaging requires
Git checkouts for revision and symbol provenance.

Before publishing, complete the GitHub Actions review.
The compressed base plugin retains its 12,612,634 byte limit. The native
Orrery assets and the renderer package have a combined 48 MiB allowance. Review
the file list in the pinned Core checkout (`build/Orrery-Package.ps1`) when changing assets or dependencies.
Prepared caches remain separate from both limits.

### Local 1.11 Beta test

The build command validates a local ZIP and its matching source. It creates no tag
and publishes nothing. Run the licence test from the plugin source checkout. Supply the verified
Medium Moon directory containing `atlas-cache-set.json` and the Viking Mars ZIP.
Use the installer ZIP and manifest from the same build. Check the DLL's product
version for its Git revision, since older WebView2 builds also used 1.11.0.0.

```powershell
$base = Join-Path $PWD 'artifacts/release/UnphasedNina.1.11.0.0'
./build/Install-UnphasedRelease.ps1 -Version 1.11.0.0 -StageOnly `
    -InstallerZip "$base.zip" -ManifestFile "$base.manifest.json"
```

For an approved live test, close N.I.N.A. and run the same command without
`-StageOnly`. Keep the printed backup path. The installer replaces the plugin
directory together with its renderer and both caches. Copying the general
`bin` output can bring in host assemblies and omit the renderer package.
Reload N.I.N.A. and follow the [candidate checks](PLUGIN-VERIFICATION.md#beta-candidate-checks).

### Optional Golden Samples download

Publish the owner-supplied `Caches.zip` separately from the plugin installer.
Keep the eleven original ZIPs at the root with a single `README.txt`. Only
Compact High Detail is included for the Moon. The individual Low and Medium
downloads remain available. Use ordinary ZIP storage or Deflate.

Before publishing, check each inner ZIP against the original release's
`SHA256SUMS.txt` and the pinned entries in `GoldenSampleCollection.cs`.
Exercise the final archive in the Beta importer with empty and existing
caches. Record the outer archive size and checksum, then verify the public
download against those same bytes after publication is authorised. Updating
the selection or repacking individual caches requires a reader review.

## Performance and regression checks each major release

Run the applicable performance and regression checks
from the release candidate checkout. Keep the reports, inputs, digests and raw
timings with the release records for the next comparison.
Add the machine comparison
to the same record when a second machine's run is available. These checks
must not require private benchmark infrastructure.

## Manually install a published release

Close N.I.N.A. and run from the repository root.

```powershell
pwsh -NoProfile -File ./build/Install-UnphasedRelease.ps1 -Version 1.0.0.1
```

The installer verifies the release ZIP against the manifest, checks compatibility with
the installed N.I.N.A. version, saves the previous plugin directory and installs the
packaged cache. Use `-StageOnly` to verify and extract the ZIP for inspection, or
`-InstallerZip` and `-ManifestFile` with local copies. An imported or manually
deployed cache takes precedence over the bundled cache.

## Publish on GitHub

The workflow compares the tag with the successful candidate. Publishing requires
protected environment approval and an exact revision acknowledgement.
Running the local commands never creates a tag or release. Never supply a
token to the offline tests.

### Prepare and review

- Write public notes in `docs/releases/<version>.md` with the exact heading
  `# Unphased Nights <version>`, a blank line and reviewed text. Include the
  supported minimum and the actual regression host after qualification.
  Review for private information. The build normalises line endings and
  appends the matching source link. Do not edit the generated notes.
- Use `Beta` for prereleases and keep `MARK_LATEST` false. Stable uses
  `Release`, omits the manifest channel and needs a new reviewed version.
  Set `MARK_LATEST` true only for an approved advancing stable version.
- Run the automated release checks above. Use `python -B tests/test_publication.py`
  for offline policy and GitHub transport tests. The workflow pins the exact
  publisher scripts. After reviewing any changes, update the two SHA-256 values
  in the workflow using LF bytes as stored in Git.
- After candidate approval, tag the exact main revision using the authorised
  Git writer. The publisher must never create a tag. Both builds retain the
  four files in a flat publication ZIP and the provenance JSON separately from
  symbols. Compare the independent builds, exact refs, run attempts, Core pin,
  asset hashes and notes. Confirm artifact identities from the authoritative runs.
- For an offline preview from the verified tag checkout with a verified Core
  feed, supply the two independently obtained records. Keep candidate evidence
  outside the tag output directory.

  ```powershell
  ./build/New-ReleaseDraft.ps1 -Tag v1.11.1.0 -Channel Beta -CandidateRecord $candidateJson -Directory $tagAssets
  ```

### Activation requirements

Activation requires separate authorisation and verified repository controls.
Keep ref creation, update and deletion restricted to the approved Git writer.
Verify that the publisher cannot create even a missing tag. Configure the
protected release environment for release tags with a required owner reviewer
and no administrative bypass. Check that the actual initiating and approving
identities satisfy the review policy. Confirm public source, available compute
and release permissions before enabling either job. GitHub contents write is
broader than release management. Leave publication disabled if this authority
is unacceptable or controls cannot be demonstrated.

The build job has Actions and contents read access. Only the protected
publisher has Actions read and contents write. The publisher runs only on
the first attempt of a new tag push to the public source repository after
a successful comparison. Keep `RELEASE_CONTROLS_SHA`
unset at repository and organisation level. After independently verifying
the controls above, set it only in the release environment to the reviewed
main SHA before tagging. A missing or stale value stops the job before the
publisher fetches any scripts or uses its token.
Clear it after publication or cancellation. The variable cannot replace
environment approval or protect against changes to the environment.
The review digest binds the owner decision to the exact run evidence. It is not proof of
approval by itself. Review the environment deployment and job summary before
granting approval. Untrusted artifacts supply data only. The publisher fetches
only the hash-pinned scripts from the exact source revision.

### Verification and recovery

After approval, the publisher rechecks source identity, downloads both artifact
sets, verifies the evidence, creates a draft on the existing tag, uploads four
files, downloads and verifies each one and checks refs again before publishing.
Use the release ID for recovery. A timeout or partial upload requires manual
reconciliation. Leave incomplete drafts unpublished. Never automatically retry,
replace bytes, change a tag or delete a release.

After publication, independently verify the release flags and latest designation,
installer checksum, source, notes, manifest, logo and SourceLink without signing
in. Preserve earlier downloads at their original locations. On any discrepancy,
withhold catalogue submission and request a decision on withdrawal or a new
version. Archive the submitted manifest as `catalogue/manifest.<version>.json`.

## Submit to the N.I.N.A. catalogue

Each new version needs its own manifest update and merge to appear in the official
storefront. Keep the existing download and checksum valid while the update is reviewed.


1. Follow the [N.I.N.A. manifest submission guide](https://github.com/isbeorn/nina.plugin.manifests#readme)
   for the folder path and review process. Use the manifest's
   `MinimumApplicationVersion` and plugin version for the path, and name the
   file `manifest.json` in the catalogue. Preserve the published plugin **GUID**
   across releases: the `Identifier` is the plugin's identity to the catalogue and
   to N.I.N.A. The display `Name` may change - it became *Unphased Nights* at
   0.10.2.1, before anything was submitted - but renaming once a manifest is
   published has to *move* `manifests/U/<old name>/â€¦` to the new name rather than
   add a second manifest, because the catalogue build fails when one GUID appears
   under two different names, and the rename should ride a version bump so
   installed users are offered the change. A rename also changes the install folder
   N.I.N.A. extracts into, so a copy under the old name can survive an update.
2. Open a pull request against the catalogue repository with the manifest and
   wait for review and merge. A manifest built with `-Channel Beta` is for users
   who have enabled the beta plugin repository in N.I.N.A.
