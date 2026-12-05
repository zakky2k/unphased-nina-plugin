# Lunar Atlas benchmarks

## Run on a Windows machine

Open the source checkout in a signed-in Windows session with Python 3.11 or
later, the SDK pinned by [global.json](../global.json), and the .NET 8 Desktop
Runtime. Double-click **Run benchmark.cmd** and select CPU only or CPU and GPU.
It uses the bundled Moon data, measures the four display modes, and opens the
combined history. Run it again whenever you want another measurement. Each
launch adds its own result to the same history.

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
into `benchmarks/results/runs`. Every run keeps its replay plan, samples,
workload output data, and logs. The runner keeps generated preview images for
the two newest automatic captures and removes those images from older ones
after saving their results.

Use `--output PATH` for a named capture that keeps all of its files, for example
when saving images for a release comparison. If that path already contains
files or you use `--repeat`, the runner makes a fresh subfolder for each run.
Use the printed results path to find the newest capture.

## Import runs

Import a completed `benchmark.json`, its run folder, or another machine's
results directory. The manifest contains the samples and metadata the averages
need.

```powershell
python benchmarks/lunar-atlas-benchmark.py report C:/BenchmarkImports/mini-pc/benchmark.json C:/BenchmarkImports/desktop
python benchmarks/lunar-atlas-benchmark.py report C:/BenchmarkImports/mini-pc/results
```

The import saves one history entry per unique run. Reimport a results folder
to pick up subsequent runs. Run `report` without any paths to refresh the local
report. The report can be generated with Python alone on another platform. Use
`--history` for a separate results directory and `--no-history` for an
isolated capture or comparison. The [full benchmark methodology](../docs/LUNAR-RENDER-BENCHMARK.md)
covers installed data, custom plans, and the other workloads.

## How runs are matched

The tables average per-run medians with one vote per completed run. The report
shows the contributing run count for each measurement. Each machine has its
own groups for hardware, source, OS and .NET versions, and recorded conditions.
Hardware includes the host name, CPU, GPUs, drivers, active display modes, and
total memory. Workloads also have separate groups for different input hashes,
available measurements, and, for display workloads, observed GPU use and
viewport size. The installed Kaguya catalogue uses product sizes and modified
times to identify cache changes without rereading the archive.

Earlier captures remain importable with their original data. Legacy captures
have individual result groups because their background conditions are unrecorded.
Reports keep failed workloads in run history and average successful measurements.

## Compare machines in a release report

Select one completed run per machine to identify the conditions and workload
inputs to compare. The comparison automatically includes matching runs already
in the selected history.

```powershell
$releaseFolder = 'artifacts/lunar-atlas-0.11.26.7-report-20261205'
$miniPc = "$releaseFolder/mele-portable-20261205-141822"
python benchmarks/lunar-atlas-benchmark.py compare "$releaseFolder/desktop-portable" $miniPc --update-report "$releaseFolder/report.html"
```

The release report shows settled averages side by side and links to the
individual runs used for the comparison. Import a new round from both machines
and select one of the new runs from each when the hardware or run conditions change.
