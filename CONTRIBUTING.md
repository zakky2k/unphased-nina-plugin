# Contributing

See [Build from source](README.md#build-from-source) for the build requirements
and the standard test commands. Run the commands below from the repository root.

## Read a GitHub Actions run

Open **Actions → Windows checks**, select the run for your commit and click a
job to see its steps and logs. The [workflow](.github/workflows/windows.yml)
defines the triggers under `on` and the commands under `jobs`. The test-and-package
job validates the bundled lunar map, then checks the Beta build, the test suite and the
package. These checks do not publish a release.

Windows checks run only on tag pushes and manual requests. Run relevant
tests locally for ordinary branch pushes and pull requests. Before tagging, use **Actions → Windows checks → Run workflow**, select the
candidate branch and verify the run used the intended commit. Both the
manual candidate run and the subsequent tag run must pass before publication.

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

The photorealistic glyphs are authored in the [master sprite sheet](assets/photorealistic-glyphs.png).
The build ships the pair [`tools/prepare-glyph-sheet.py`](tools/prepare-glyph-sheet.py)
writes from it: the sheet as a JPEG, plus a zlib alpha plane for the rims. Edit the PNG
and rerun the script (requires Python Pillow) to regenerate the pair.

The bundled lunar map (`assets/lunar-map.tsv.gz`, embedded in the plugin) is validated
by `python tools/prepare-lunar-atlas.py --validate`, which the release workflow runs.
Regenerating the map from the pinned USGS/LROC sources additionally needs those two
source archives, supplied out of band.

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
python tools/prepare-lunar-atlas.py --validate
```
