# Lunar Atlas benchmarks

## Run on a Windows machine

Open this folder from the source checkout or the extracted **Lunar Atlas Benchmark**
ZIP. Use a signed-in Windows session with Python 3.11 or later, the SDK pinned
by [global.json](../global.json), and the .NET 8 Desktop Runtime. The first run
may need network access to restore NuGet packages. Double-click
**Run benchmark.cmd** and select CPU only or CPU and GPU.
It uses the bundled Moon data, measures the four display modes, and opens the
combined history. Run it again whenever you want another measurement. Each
launch adds its own result to the same history.

The launcher also recognizes portable prerequisites in
`%LOCALAPPDATA%\Unphased\benchmark-runtime`, with sibling `python` and `dotnet`
folders. Set `UNPHASED_BENCHMARK_RUNTIME` to use another portable runtime folder.

For a repeatable CPU comparison, close N.I.N.A. and other foreground applications
on both machines. Repeat the same command from the same source and data snapshot.

```powershell
python benchmarks/lunar-atlas-benchmark.py run --only display-modes --display-cpu-only --repeat 3 --wait-for-idle 120 --conditions 'Quiet desktop'
```

The optional idle check waits after build, restore, and input fingerprinting.
It samples total CPU use every two seconds and looks for three readings at 10%
or below. A timeout is recorded as a separate condition. The runner reads
Defender real-time status and the scanner working set when available. It leaves
Windows security settings in place. Use the same `--conditions` label when
repeating a background setup, and a different label when changing it.

## Results and disk usage

`benchmarks/results/report.html` contains the averaged tables and a link to each
individual run. Completed automatic captures move from `benchmarks/results/captures`
into `benchmarks/results/runs`. Each category keeps its five newest runs. A
sixth completed run in a category removes its oldest run, including the
history entry, replay plan, samples, logs and images. The runner keeps preview
images for the two newest automatic captures.

Use `--output PATH` for a named capture. A named capture saved to history
follows the same five-run limit. If its path already contains
files or you use `--repeat`, the runner makes a fresh subfolder for each run.
Use the printed results path to find the newest capture.

## Import runs

Import a completed `benchmark.json`, its run folder, or another machine's
results directory. The manifest contains the samples and metadata the averages
need.

```powershell
python benchmarks/lunar-atlas-benchmark.py report C:/BenchmarkImports/candidate/benchmark.json C:/BenchmarkImports/baseline
python benchmarks/lunar-atlas-benchmark.py report C:/BenchmarkImports/candidate/results
```

The import saves one history entry per unique run. Reimport a results folder
to pick up subsequent runs. Run `report` without any paths to refresh the local
report. The report can be generated with Python alone on another platform. Use
`--history` for a separate results directory and `--no-history` for an
isolated capture or comparison. The [full benchmark methodology](../docs/LUNAR-RENDER-BENCHMARK.md)
covers installed data, custom plans, and the other workloads.

## How runs are matched

The tables average up to five recent matching per-run medians. The report
shows the contributing run count for each measurement. Each machine has its
own groups for hardware, source, OS and .NET versions, and recorded conditions.
Hardware includes the host name, CPU, GPUs, drivers, active display modes, and
total memory. Workloads also have separate groups for different input hashes,
available measurements, and, for display workloads, observed GPU use and
viewport size. The installed Kaguya catalogue uses product sizes and modified
times to identify cache changes without rereading the archive.

The retention limit applies independently to each machine configuration,
run condition and set of workloads. CPU-only runs and GPU-enabled runs have
separate categories. Saving or importing a run refreshes the window in that
history. A capture made with `--no-history` is independent of it.

Earlier captures remain importable with their original data. Legacy captures
have individual result groups because their background conditions are unrecorded.
Reports keep failed workloads in run history and average successful measurements.

## Read the reports

The run, history and comparison pages use the same offline HTML layout. The display table shows CPU and GPU settled times, the stages that ran on the GPU, and the overview timings and shadow raster sizes where recorded. Other sections retain the render stages, workload status, replay setup, raw samples and links to the data. A portable CPU-only capture has a CPU display table.

Installed runs record a Kaguya coverage snapshot before measurement. The report shows the original products, installed footprints, archive products awaiting conversion and the NASA basemap. It checks the standard source archive locations on the Documents and D drives. Pass `--source-archive PATH` to use a different archive and repeat it for extra archive drives. To add a separately dated current snapshot to a comparison, use `compare --coverage-cache PATH` with the installed cache folder.

## Compare machines in a release report

Select one completed run per machine to identify the conditions and workload
inputs to compare. The comparison automatically includes matching runs already
in the selected history.

```powershell
$releaseFolder = 'artifacts/atlas-release-report'
python benchmarks/lunar-atlas-benchmark.py compare "$releaseFolder/baseline" "$releaseFolder/candidate" --update-report "$releaseFolder/report.html"
```

The release report shows settled averages side by side and links to the
individual runs used for the comparison. Import a new round from both machines
and select one of the new runs from each when the hardware or run conditions change.

## Package for another Windows PC

From the repository root, use a committed revision to make a source bundle
with the same runner, benchmark fixtures and bundled Moon data.

```powershell
$revision = git rev-parse HEAD
New-Item -ItemType Directory -Force artifacts | Out-Null
git archive --format=zip --prefix=Lunar-Atlas-Benchmark/ `
  --add-virtual-file="Lunar-Atlas-Benchmark/benchmarks/revision.txt:$revision" `
  --output=artifacts/Lunar-Atlas-Benchmark.zip $revision benchmarks build src tests assets docs tools/kaguya_archive.py tools/lunar-archive-basemap.js global.json LICENSE.txt THIRD-PARTY-NOTICES.txt
```

Extract the ZIP on the other PC and run `benchmarks\Run benchmark.cmd` there.
