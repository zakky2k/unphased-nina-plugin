param(
    [Parameter(Mandatory)]
    [ValidateSet('MeLE', 'Desktop')]
    [string] $Computer,
    [string] $ResultsDirectory = (Join-Path $PSScriptRoot 'results'),
    [string] $NinaDirectory = (Join-Path $env:ProgramFiles "N.I.N.A. - Nighttime Imaging 'N' Astronomy"),
    [string] $PluginDirectory = (Join-Path $env:LOCALAPPDATA 'NINA\Plugins\3.0.0\Unphased Night Planner')
)
$ErrorActionPreference = 'Stop'
if (Get-Process NINA -ErrorAction SilentlyContinue) {
    throw 'Close NINA before running the benchmark.'
}
$plugin = Get-Item -LiteralPath (Join-Path $PluginDirectory 'UnphasedNina.dll')
$nina = Get-Item -LiteralPath (Join-Path $NinaDirectory 'NINA.exe')
$runtime = Join-Path $PSScriptRoot 'runtime\dotnet.exe'
if (!(Test-Path -LiteralPath $runtime)) {
    $runtime = (Get-Command dotnet.exe).Source
}
$hash = (Get-FileHash -LiteralPath $plugin.FullName).Hash
$coreHash = (Get-FileHash -LiteralPath (Join-Path $PluginDirectory 'UnphasedCore.dll')).Hash
$astronomyHash = (Get-FileHash -LiteralPath (Join-Path $PluginDirectory 'astronomy.dll')).Hash
$null = New-Item -ItemType Directory -Path $ResultsDirectory -Force
$timestamp = [DateTime]::UtcNow
$base = Join-Path $ResultsDirectory ('Unphased-' + $Computer + '-' + $timestamp.ToString('yyyyMMdd-HHmmss-ffff'))
$pending = $base + '.running.csv'
& $runtime (Join-Path $PSScriptRoot 'Bench.dll') $PluginDirectory $NinaDirectory $pending
if ($LASTEXITCODE -ne 0) { throw "Benchmark failed with exit code $LASTEXITCODE. Partial samples are in $pending." }
if ((Get-FileHash -LiteralPath $plugin.FullName).Hash -ne $hash) { throw 'The plugin changed during the run.' }

$raw = Import-Csv -LiteralPath $pending
$rows = @($raw | Group-Object scenario | ForEach-Object {
    $group = $_.Group
    $measured = @($group | Where-Object phase -eq 'measured')
    $times = @($measured | ForEach-Object { [double]$_.elapsed_ms } | Sort-Object)
    $mid = [int][Math]::Floor($times.Length / 2)
    $median = if ($times.Length % 2) { $times[$mid] } else { ($times[$mid - 1] + $times[$mid]) / 2 }
    [ordered]@{
        Scenario = $_.Name
        Samples = $times.Length
        FirstMs = [double]($group | Where-Object phase -eq 'first').elapsed_ms
        MedianMs = [Math]::Round($median, 4)
        P95Ms = $times[[int][Math]::Ceiling($times.Length * .95) - 1]
        MeanCpuMs = [Math]::Round(($measured.cpu_ms | Measure-Object -Average).Average, 4)
        SampledWorkingSetMiB = ($measured.working_set_mib | ForEach-Object {[double]$_} | Measure-Object -Maximum).Maximum
        SampledPrivateMiB = ($measured.private_mib | ForEach-Object {[double]$_} | Measure-Object -Maximum).Maximum
    }
})
if ($rows.Count -ne 13) { throw "Expected 13 scenarios, received $($rows.Count)." }
$cpu = (Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction SilentlyContinue).ProcessorNameString
$plan = (powercfg /GETACTIVESCHEME | Out-String).Trim()
$result = [ordered]@{
    Suite = 'unphased-performance-v1'
    Computer = $Computer
    TimestampUtc = $timestamp.ToString('o')
    Build = $plugin.VersionInfo.ProductVersion
    PluginSha256 = $hash
    CoreSha256 = $coreHash
    AstronomySha256 = $astronomyHash
    Nina = $nina.VersionInfo.ProductVersion
    Runtime = '8.0.31'
    Cpu = "$cpu".Trim()
    LogicalProcessors = [Environment]::ProcessorCount
    PowerPlan = $plan
    Rows = $rows
}
Move-Item -LiteralPath $pending -Destination ($base + '.csv')
$result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath ($base + '.json') -Encoding utf8
Write-Host "Comparison result: $base.json"
Write-Host "Raw samples: $base.csv"
