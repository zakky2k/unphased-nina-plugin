# Contributing

See [Build from source](README.md#build-from-source) for the build requirements
and the standard test commands. Run the commands below from the repository root.

## Read a GitHub Actions run

Open **Actions → Windows checks**, select the run for your commit and click a
job to see its steps and logs. The [workflow](.github/workflows/windows.yml)
defines the triggers under `on` and the commands under `jobs`. Run the local build and tests for ordinary changes.
For a reviewed release candidate, select its branch and enter its full commit
SHA. A four-part version tag triggers the second check. Both runs must pass at
the same commit and channel before publication. See [release checks](docs/RELEASING.md#automated-release-checks)
for the local command, required evidence and publication review.

## Stage or deploy a local build

PowerShell 7 is required for staging and deployment. Copy
[`local.props.example`](local.props.example) to `local.props` and set
`NinaExecutable` to the path to your installed `NINA.exe` so deployment can
check compatibility.

This command stages a Debug build under `artifacts/stage/Debug`.

```powershell
dotnet msbuild src/UnphasedNina/UnphasedNina.csproj -t:StagePlugin
```

Close N.I.N.A. before running the command to build, stage and install the plugin.

```powershell
dotnet msbuild src/UnphasedNina/UnphasedNina.csproj -t:DeployPlugin
```

Reopen N.I.N.A. to load the plugin.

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
