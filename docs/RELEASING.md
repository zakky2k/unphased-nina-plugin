# Releasing Unphased Nights

## Build and verify

Start from a clean, committed development checkout. Use the [build requirements](../README.md#build-from-source)
and run [`Build-Release.ps1`](../build/Build-Release.ps1) in PowerShell 7 from the repository root.
Update the plugin version in [Plugin.props](../build/Plugin.props) before committing.

```powershell
./build/Build-Release.ps1 -Tag v1.0.0.0 -Channel Beta
```

`-Tag` takes the four-part release version with a leading `v`. Use `-Channel Beta` for
the opt-in beta channel. The distribution destination defaults to the
[public release repository](https://github.com/zakky2k/unphased-nights-plugin-release).
`-Repository owner/repository` can set a different distribution destination.
The source always comes from the current committed checkout.

The script runs the Release build and tests, then writes the ZIP and manifest to
`artifacts/release/`.

- `UnphasedNina.<version>.zip`
- `UnphasedNina.<version>.manifest.json`
- `UnphasedNina.<version>-source.zip`

It validates the manifest against the vendored N.I.N.A. schema and verifies the
installer checksum, its versioned URLs, the existing plugin GUID, the bundled
MPL-2.0 licence, and the DLL source revision. It compares the source ZIP with a
fresh export of the commit used for the installer. The installer includes
`SOURCE.txt`, which identifies the matching public source asset. The snapshot
includes the plugin source, build inputs and applicable licence notices. Build it on Windows
with `dotnet build src/UnphasedNina/UnphasedNina.csproj -c Release`.

## Benchmark each major release

Run the [major-release Atlas benchmark](LUNAR-RENDER-BENCHMARK.md#major-release-baseline)
from the release candidate checkout. Keep the report, input digests, raw timings,
and Kaguya coverage snapshot with the release records for the next comparison.
Add the [machine comparison](LUNAR-RENDER-BENCHMARK.md#machine-comparison)
to the same report when a second machine's run is available.

## Publish on GitHub

1. Tag the exact build commit in the development repo for internal tracking.
2. Write short release notes describing the visible changes and install or update
   steps. From the same checkout, create a draft in the public release repo.

   ```powershell
   ./build/New-ReleaseDraft.ps1 -Tag v1.0.0.0 -Channel Beta -NotesFile ./release-notes.md
   ```

3. Review the draft, then publish it. The draft includes the installer, its
   manifest, the source ZIP, and the versioned Markdown notes that N.I.N.A. fetches.
   The release page links to the matching source ZIP by name, alongside GitHub's
   generated archives of the release repository itself.
4. Before submitting the manifest, check the installer, source, notes and logo
   URLs without signing into GitHub. Verify that the installer SHA-256 matches
   `Installer.Checksum`. Keep the published assets unchanged.
5. Archive the submitted manifest in the development repo's
   `catalogue/manifest.<version>.json`.

### Development repository visibility

The existing GitHub beta downloads still use the development repo URL. Before
making it private, decide whether to retire those historical links or maintain
public access to them. Moving files to a new repository gives them new URLs.
Verify that all live N.I.N.A. entries and release-source links intended to remain
available work anonymously before changing visibility.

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
