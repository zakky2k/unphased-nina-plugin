# Run in a Windows development checkout with a discovery-capable Core.
# Exercise the real plugin selector without restoring or compiling anything.
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows is required.' }
$project = "$PSScriptRoot/../src/UnphasedNina/UnphasedNina.csproj"
function Assert-TerrainSelection([string]$Expected, [string[]]$Properties) {
    $options = @(foreach ($property in $Properties) { "-p:$property" })
    $result = & dotnet msbuild $project -nologo -nr:false -t:SelectPluginTerrainToolchain -getProperty:UseSharedTerrainToolchain @options 2>&1
    $value = ($result -join " ").Trim()
    if ($Expected -eq 'invalid') {
        if ($LASTEXITCODE -ne 0 -and $value -match 'TerrainToolchainMode must be') { return }
    } elseif ($LASTEXITCODE -eq 0 -and $value -eq $Expected) {
        return
    }
    throw "Expected '$Expected' for $Properties, got '$value'"
}

Assert-TerrainSelection true 'Configuration=Debug'
Assert-TerrainSelection true 'Configuration=Release'
Assert-TerrainSelection true 'BuildingInsideVisualStudio=true'
Assert-TerrainSelection '' 'DesignTimeBuild=true'
Assert-TerrainSelection invalid 'TerrainToolchainMode=Unknown'
Assert-TerrainSelection false 'TerrainToolchainMode=Isolated'
foreach ($guard in @(
    'CI=true', 'GITHUB_ACTIONS=true', 'ContinuousIntegrationBuild=true',
    'NinaValidationDirectory=nightly', 'ATLAS_ORRERY_WHEELS=offline',
    'TerrainToolchainDiscoverySupported=false', "PluginRoot=$PSScriptRoot",
    'UnphasedCoreMode=Release'
)) {
    Assert-TerrainSelection false @($guard, 'TerrainToolchainMode=Auto', 'UseSharedTerrainToolchain=true')
}
Write-Output 'Terrain toolchain selection checks passed.'
