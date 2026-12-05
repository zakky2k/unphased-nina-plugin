# Lunar Atlas benchmarks

## Run on a Windows machine

Open the source checkout in a signed-in Windows session with Python 3.11 or
later, the SDK pinned by [global.json](../global.json), and the .NET 8 Desktop
Runtime. Double-click **Run benchmark.cmd** and select CPU only or CPU and GPU.
It uses the bundled Moon data, measures the four display modes, and opens the
combined history. Run it on any Windows machine that can build the plugin.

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

## Capture and import runs

`benchmarks/results/report.html` contains the averaged tables and a link to each
individual run. Local captures under `benchmarks/results/captures` retain the
raw samples, logs, and replay plan. A completed `benchmark.json` is enough to
transfer a run to another machine. Import it from a file or from its run folder.

```powershell
python benchmarks/lunar-atlas-benchmark.py report C:/BenchmarkImports/mini-pc/benchmark.json C:/BenchmarkImports/desktop
```

The import keeps a separate copy of each unique run, and repeated imports count
that run once. The report can be generated with Python alone on another platform.
Use `--history` for a separate results directory and `--no-history`
for an isolated capture or comparison. The [full benchmark methodology](../docs/LUNAR-RENDER-BENCHMARK.md)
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
