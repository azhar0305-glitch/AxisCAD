# V-02 performance baseline: builds the benchmark in Release and runs it.
# Usage: scripts/bench.ps1 [-Counts 10000,100000]
param([int[]]$Counts = @(10000, 100000))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tools/AxisCAD.Bench/AxisCAD.Bench.csproj'
dotnet build $project -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Benchmark build failed.' }
dotnet run --project $project -c Release --no-build -- @Counts
if ($LASTEXITCODE -ne 0) { throw 'Benchmark run failed.' }
