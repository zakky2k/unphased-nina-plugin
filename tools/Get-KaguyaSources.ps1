# Download JAXA TC Ortho Map v2.0 data using the Lunar Atlas archive transfer engine.
[CmdletBinding(DefaultParameterSetName = 'Copernicus')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$West,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$East,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$South,
    [Parameter(Mandatory, ParameterSetName = 'Bounds')][double]$North,
    [Parameter(Mandatory, ParameterSetName = 'NearSide')][switch]$NearSide,
    [Parameter(ParameterSetName = 'NearSide')][ValidateRange(0.001, 2)][double]$BudgetTB = 1,
    [Parameter(ParameterSetName = 'NearSide')][switch]$WaitForSpace,
    [Parameter(ParameterSetName = 'NearSide')][ValidateRange(0, 10000)][int]$ReserveGB = 0,
    [Parameter(ParameterSetName = 'NearSide')][string]$OverflowArchive,
    [string]$Archive = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Lunar Atlas Source Archive/JAXA/Kaguya/TC-Ortho-v2.0'),
    [switch]$ShowProgress,
    [switch]$ListOnly,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$arguments = @((Join-Path $PSScriptRoot 'download-kaguya.py'), '--archive',
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Archive), '--owner-pid', "$PID")
if ($PSCmdlet.ParameterSetName -eq 'Bounds') {
    $arguments += '--bounds'
    $arguments += @($West, $East, $South, $North).ForEach({ $_.ToString('0.################', $culture) })
}
if ($NearSide) { $arguments += @('--near-side', '--budget-tb', $BudgetTB.ToString($culture), '--reserve-gb', "$ReserveGB") }
if ($OverflowArchive) { $arguments += @('--overflow', $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OverflowArchive)) }
if ($WaitForSpace) { $arguments += '--wait-for-space' }
if ($ShowProgress) { $arguments += '--show-progress' }
if ($ListOnly) { $arguments += '--list-only' }
if ($CheckOnly) { $arguments += '--check-only' }

$bundled = Join-Path $PSScriptRoot 'python/python.exe'
if (Test-Path -LiteralPath $bundled -PathType Leaf) { & $bundled -E -s -B @arguments }
elseif (Get-Command py.exe -ErrorAction SilentlyContinue) { & py.exe -3 @arguments }
else { & python @arguments }
exit $LASTEXITCODE
