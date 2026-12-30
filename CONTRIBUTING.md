# Contributing

See [Build from source](README.md#build-from-source) for the build requirements
and the standard test commands. Run the commands below from the repository root.

## Feature scope

Describe the starting state, user action, expected result and an edge case. Prototype dock layout and input handling in WPF. If the result depends on a shared calculation, renderer or data format, identify the Core contract and its independent regression case. Keep host integration in the plugin and propose reusable changes in Core.

Record the Core revision, local changes and package version where applicable. Check compatibility before updating the dependency. For changes to stored data, verify existing imports and safe rejection of unsupported versions before enabling new writes. Run the relevant [verification scenarios](docs/PLUGIN-VERIFICATION.md) and report results, skips and remaining host checks in the change request.

Keep only the fixtures and replay steps needed to reproduce the case in the repository. Scope diagnostic captures to the affected path and keep private host data out of submissions.

## Read a GitHub Actions run

Open **Actions → Windows checks**, select the run for your commit and click a
job to see its steps and logs. The [workflow](.github/workflows/windows.yml)
defines the triggers under `on` and the commands under `jobs`. Run the local build and tests for ordinary changes.
For a reviewed release candidate, select `main` and enter its full commit
SHA. A four-part version tag triggers the second check. Both builds must pass at
the same commit and channel before publication. See [release checks](docs/RELEASING.md#automated-release-checks)
for the local command, required evidence and publication review.

## Stage a local build

After the [source setup](README.md#build-from-source), use PowerShell 7
to stage a Debug build under `artifacts/stage/Debug`.

```powershell
dotnet msbuild src/UnphasedNina/UnphasedNina.csproj -t:StagePlugin
```

Staging leaves the installed plugin unchanged. For an approved installation
of a published ZIP, follow [the release guide](docs/RELEASING.md#manually-install-a-published-release)
to verify the release and run `build/Install-UnphasedRelease.ps1`.

Regenerate glyphs from the master sheet in the Core checkout with
Pillow. From the plugin root, direct the generated pair to the plugin assets.

```powershell
python ../unphased-core/tools/prepare-glyph-sheet.py --jpeg assets/photorealistic-glyphs.jpg --alpha assets/photorealistic-glyphs-alpha.zlib
```

Include the input provenance
and resulting changes in review. Preserve MPL headers, [licence](LICENSE.txt),
[third-party notices](THIRD-PARTY-NOTICES.txt) and vendor licence texts.

## Opt-in tests

The chart, planner and Options smoke tests write previews to `%TEMP%`.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj --filter "FullyQualifiedName~PlannerChartRenderSmoke|FullyQualifiedName~RenderThePanelAtTwoWidths|FullyQualifiedName~OptionsPageRenderSmoke"
```

To compare overlay positions against an independent ephemeris, build the Release
test project.

```powershell
dotnet build tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release
```

Copy the `External` folder from your N.I.N.A. installation into
`tests/UnphasedNina.Tests/bin/Release/net8.0-windows/` beside the test assembly.
Then run the comparison.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~OverlayAltitudesAgreeWithIndependentEphemerisAndFollowTheLatestFrame"
```

The target lookup test uses the installed N.I.N.A. catalogue at
`%LOCALAPPDATA%\NINA\NINA.sqlite`.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj --filter "FullyQualifiedName~CatalogTypeRequiresAnExactAliasAndMatchingPosition"
```

The lunar alert benchmark compares complete 90-day searches with seven planets
and either ten stars or ten extended targets.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~MeasureNinetyDaySearchWithSeventeenEligibleObjects"
```

## Atlas asset and performance checks

The standard suite runs with an isolated, initially empty Atlas cache. For
benchmarks or a cache-specific smoke test, set `UNPHASED_ATLAS_CACHE_FIXTURES`
to a directory of prepared caches. The harness copies the supplied files before
use. Supply `UNPHASED_ROBBINS_ARCHIVE` separately for the full-catalog probe.

```powershell
dotnet test tests/UnphasedNina.Tests/UnphasedNina.Tests.csproj -c Release --filter "FullyQualifiedName~ProfileRenderStages|FullyQualifiedName~RenderRobbinsCraterOverlay"
```

## Line endings

Use LF for ordinary text and CRLF for Windows batch files. Git stores both as LF.
Keep binary resources and files marked `-text` byte-for-byte intact. Check
`.gitattributes` before editing a fixture or a file with a recorded checksum.
Use a fresh checkout after adopting these rules. Existing files can retain
their old endings even when Git reports a clean tree. Preserve local work
and avoid changing global Git settings or rewriting the entire checkout.
