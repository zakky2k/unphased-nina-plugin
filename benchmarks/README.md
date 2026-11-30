# Unphased performance benchmark 0.10.1.1 Beta

Run this package on a Windows x64 PC with Windows PowerShell 5.1 or PowerShell 7 and Unphased Night Planner installed in N.I.N.A. The ZIP includes the x64 .NET Desktop Runtime 8.0.31. For a comparison with the original MeLE run, use the published **Unphased 0.10.1.0** binaries on the desktop. Version **0.10.1.1** identifies this bundle and the Options importer.

1. Extract the entire ZIP to a writable directory.
2. Close NINA and pause other CPU-intensive work. Leave the machine on AC power.
3. Open PowerShell in the extracted directory and run one of these commands.

   ```powershell
   .\Run-UnphasedBenchmark.ps1 -Computer Desktop
   .\Run-UnphasedBenchmark.ps1 -Computer MeLE
   ```

   The script looks for N.I.N.A. at `%ProgramFiles%\N.I.N.A. - Nighttime Imaging 'N' Astronomy` and Unphased at `%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Night Planner`. Pass `-NinaDirectory` or `-PluginDirectory` for a custom installation.

   The JSON is written to `results\Unphased-Desktop-<yyyyMMdd-HHmmss-ffff>.json` beside the script by default. The timestamp is UTC. The MeLE filename uses `MeLE` in place of `Desktop`. A CSV with the same basename contains the individual samples. Pass `-ResultsDirectory` to write both files somewhere else.

4. Keep the CSV with the raw samples and copy both machines’ JSON results to the PC where you want to view the comparison. In a build with the Options change, open **Plugins → Installed → Unphased Night Planner → Performance comparison** and import each JSON. Importing a new result for a computer replaces that computer's displayed run.

The runner reads the installed Unphased DLLs, renders software bitmaps in a separate WPF process, and uses a fixed Prague site, dates, viewport sizes, and bundled lunar maps. It records the installed binaries’ hashes, NINA version, CPU and power plan in the JSON. The runner can be run again on compatible builds to refresh either result. The Options page flags different Unphased binaries.

Each workload records the first invocation, two warm-ups and 12–30 measured invocations. The first invocation may share assets or JIT work from earlier workloads. The median and nearest-rank p95 describe steady-state samples. Mean process CPU time sums user and kernel time across threads, so it can exceed wall time. Very short workloads can fall below CPU timer granularity. Memory columns show the highest observed post-invocation working set and private committed bytes across measured samples. They include the harness and previously loaded assets and can miss transient peaks.

The suite exercises planner calculations, one- and seven-night chart rendering, scrubbing, lunar geometry, vector map painting and panning, bundled photo decode, slope-lit photo rendering and two shadow refinement modes. It measures workload completion inside the harness. NINA startup, compositor presentation, external equipment, optional downloaded maps and occultation or proximity searches are outside these timings.

## Building the ZIP

Use the repository's pinned .NET SDK, the published 0.10.1.0 plugin directory and an x64 runtime directory containing both `Microsoft.NETCore.App` and `Microsoft.WindowsDesktop.App` at 8.0.31.

```powershell
.\benchmarks\Build-Benchmark.ps1 -PluginDirectory C:\path\to\0.10.1.0 -RuntimeDirectory C:\path\to\runtime
```
