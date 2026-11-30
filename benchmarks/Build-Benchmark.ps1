[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PluginDirectory,
    [Parameter(Mandatory)][string] $RuntimeDirectory,
    [string] $Dotnet = 'dotnet',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\release')
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root\build\Plugin.props" -Raw)).SelectSingleNode('//Version').InnerText
$sdk = ([string](& $Dotnet --version)).Trim()
if ($LASTEXITCODE) { throw 'Could not select the repository .NET SDK.' }
$sdkEntry = & $Dotnet --list-sdks | Where-Object { $_.StartsWith("$sdk [") } | Select-Object -First 1
if ($sdkEntry -notmatch '\[(.+)\]$') { throw "Could not locate SDK $sdk." }
$compiler = Join-Path $Matches[1] "$sdk\Roslyn\bincore\csc.dll"
$runtime = (Resolve-Path -LiteralPath $RuntimeDirectory).Path
$plugin = (Resolve-Path -LiteralPath $PluginDirectory).Path
$framework = '8.0.31'
$core = Join-Path $runtime "shared\Microsoft.NETCore.App\$framework"
$desktop = Join-Path $runtime "shared\Microsoft.WindowsDesktop.App\$framework"
$stage = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage
try {
    $files = Get-ChildItem $desktop,$core -Filter '*.dll' | Group-Object Name | ForEach-Object { $_.Group[0] }
    $references = foreach ($file in $files) {
        try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName) }
        catch [BadImageFormatException] { continue }
        '/reference:"' + $file.FullName + '"'
    }
    foreach ($name in 'UnphasedNina.dll','UnphasedCore.dll','astronomy.dll') {
        $references += '/reference:"' + (Join-Path $plugin $name) + '"'
    }
    $response = Join-Path $stage 'references.rsp'
    $references | Set-Content -LiteralPath $response -Encoding utf8
    $sourceVersion = Join-Path $stage 'Version.cs'
    "[assembly: System.Reflection.AssemblyVersion(`"$version`")]" | Set-Content -LiteralPath $sourceVersion
    $bench = Join-Path $stage 'Bench.dll'
    & $Dotnet $compiler /nologo /nostdlib /optimize /nullable:enable /langversion:latest "/out:$bench" "@$response" "$PSScriptRoot\Program.cs" $sourceVersion
    if ($LASTEXITCODE) { throw 'Benchmark compilation failed.' }
    $payload = Join-Path $stage 'bundle'
    $null = New-Item -ItemType Directory -Path $payload
    Copy-Item -LiteralPath $bench -Destination $payload
    foreach ($name in 'Bench.runtimeconfig.json','Run-UnphasedBenchmark.ps1','README.md') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $payload
    }
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE.txt') -Destination $payload
    Copy-Item -LiteralPath $runtime -Destination (Join-Path $payload 'runtime') -Recurse
    $version | Set-Content -LiteralPath (Join-Path $payload 'VERSION.txt')
    $output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
    $zip = Join-Path $output "UnphasedBenchmark.$version.zip"
    Compress-Archive -Path "$payload\*" -DestinationPath $zip -Force
    Get-Item -LiteralPath $zip
} finally {
    # The temporary directory was created under the resolved system temp directory with a unique name.
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    $temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($resolvedStage.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}
