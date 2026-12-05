# Releasing Unphased Nights

## Build and verify

Start from a clean, committed checkout. Use the [build requirements](../README.md#build-from-source)
and run [`Build-Release.ps1`](../build/Build-Release.ps1) in PowerShell 7
from the repository root. Update the version in [Plugin.props](../build/Plugin.props),
the README download link, the changelog and the handoff before committing.

```powershell
./build/Build-Release.ps1 -Tag v0.9.0.0 -Repository zakky2k/unphased-nina-plugin -Channel Beta
```

Both `-Repository` and `-Tag` are required. `-Repository` takes the GitHub
`owner/repository` and sets the manifest's `Repository` URL. `-Tag` takes the
four-part release tag with a leading `v`. The script uses both values to construct
the manifest's installer URL. For example, the 0.9.0 release uses assembly version
`0.9.0.0` and tag `v0.9.0.0`. Use `-Channel Beta` for the opt-in beta channel.

The script runs the Release build and tests, then writes the ZIP and manifest to
`artifacts/release/`.

- `UnphasedNina.<version>.zip`
- `UnphasedNina.<version>.manifest.json`

It validates the manifest against the vendored N.I.N.A. schema and verifies the
ZIP's SHA-256 checksum, the installer URL, the DLL version and source revision,
and the bundled MPL-2.0 licence. Tagging and uploading are manual steps.

## Benchmark each major release

Run the [major-release Atlas benchmark](LUNAR-RENDER-BENCHMARK.md#major-release-baseline)
from the release candidate checkout. Keep the report, input digests, raw timings,
and Kaguya coverage snapshot with the release records for the next comparison.
Add the [desktop and MeLE comparison](LUNAR-RENDER-BENCHMARK.md#desktop-and-mele-comparison)
to the same report when the mini PC run is available. Archive each individual
capture and use the [averaged report](../benchmarks/README.md#how-runs-are-matched)
for repeat runs with matching conditions and workload inputs.

## Publish on GitHub

1. Create or confirm the release tag on the exact commit used to build the ZIP.
2. Publish the GitHub release for that tag and attach the verified ZIP and its
   matching manifest. The asset name must match the manifest's `Installer.URL`.
3. Confirm that the public installer URL downloads the ZIP and that its SHA-256
   matches `Installer.Checksum` before submitting the manifest. Keep the verified
   ZIP unchanged.
4. Archive the verified manifest in `catalogue/manifest.<version>.json` in a
   separate commit so the release tag still identifies the packaged source.

## Submit to the N.I.N.A. catalogue

1. Follow the [N.I.N.A. manifest submission guide](https://github.com/isbeorn/nina.plugin.manifests#readme)
   for the folder path and review process. Use the manifest's
   `MinimumApplicationVersion` and plugin version for the path, and name the
   file `manifest.json` in the catalogue. Preserve the published plugin **GUID**
   across releases: the `Identifier` is the plugin's identity to the catalogue and
   to N.I.N.A. The display `Name` may change - it became *Unphased Nights* at
   0.10.2.1, before anything was submitted - but renaming once a manifest is
   published has to *move* `manifests/U/<old name>/…` to the new name rather than
   add a second manifest, because the catalogue build fails when one GUID appears
   under two different names, and the rename should ride a version bump so
   installed users are offered the change. A rename also changes the install folder
   N.I.N.A. extracts into, so a copy under the old name can survive an update.
2. Open a pull request against the catalogue repository with the manifest and
   wait for review and merge. A manifest built with `-Channel Beta` is for users
   who have enabled the beta plugin repository in N.I.N.A.
