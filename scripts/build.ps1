param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$core = Join-Path $root 'src\GlobalWar.Core\GlobalWar.Core.csproj'
$proj = Join-Path $root 'src\CosmoteerGlobalWar\CosmoteerGlobalWar.csproj'
$tests = Join-Path $root 'tests\GlobalWar.Tests\GlobalWar.Tests.csproj'
$harness = Join-Path $root 'tests\GlobalWar.SimHarness\GlobalWar.SimHarness.csproj'
$out = Join-Path $root 'build\mod'
$mod = Join-Path $root 'mod'

if ($SkipTests) {
    Write-Output 'WARNING: -SkipTests: xUnit and SimHarness gates are skipped; do not install this build without gates'
}
if (-not $SkipTests) {
    & dotnet test $tests -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }
}

& dotnet build $core -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Core build failed with exit code $LASTEXITCODE" }

& dotnet build $harness -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "SimHarness build failed with exit code $LASTEXITCODE" }

# 018 (F26): rebuild the output folder from scratch so stale logs/configs/pdb/removed assets never leak in.
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
& dotnet build $proj -c Release -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

# Bugfix (iceman-04): assemble and validate the full payload BEFORE the smoke gates, so a failed
# smoke cannot leave a half-assembled build\mod (DLLs without mod.rules/ships/strings).
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -Path (Join-Path $mod '*') -Destination $out -Recurse -Force
foreach ($required in @('GlobalWar.dll', 'A_GlobalWarCore.dll', 'mod.rules', 'strings', 'ships', 'doodads', 'ships\giant_asteroid', 'ships\super_engine', 'ships\heavy_grid', 'ships\boost_probe', 'ships\station_anchor', 'ships\anchor_station')) {
    $path = Join-Path $out $required
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing build output: $path" }
}
# Dev artifacts (pdb/deps.json) are not part of the mod payload.
Get-ChildItem -LiteralPath $out -File | Where-Object { $_.Extension -eq '.pdb' -or $_.Name -like '*.deps.json' } | Remove-Item -Force
$stale = Join-Path $out 'GlobalWar.Core.dll'
if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }

if (-not $SkipTests) {
    # T77: fast SimHarness smoke gates (Core determinism + stage-7 synthetic contract). The long
    # 50 h and --records 1000 runs stay manual and are recorded in docs/Tech_Sim.md / Tech_Perf.md.
    $quickOut = & dotnet run -c Release --no-build --project $harness -- --quick --determinism 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (($quickOut -join "`n") -match 'DETERMINISM ok')) {
        $quickOut | Write-Output
        throw "SimHarness --quick --determinism failed (exit $LASTEXITCODE)"
    }
    $loopOut = & dotnet run -c Release --no-build --project $harness -- --stage7-loop --hours 0.1 --determinism 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (($loopOut -join "`n") -match 'DETERMINISM ok')) {
        $loopOut | Write-Output
        throw "SimHarness --stage7-loop --hours 0.1 --determinism failed (exit $LASTEXITCODE)"
    }
    $zoneOut = & dotnet run -c Release --no-build --project $harness -- --observer-zones --hours 0.1 --determinism 2>&1
    $zoneText = $zoneOut -join "`n"
    if ($LASTEXITCODE -ne 0 -or $zoneText -notmatch 'DETERMINISM ok' -or $zoneText -notmatch 'invariants=0' `
        -or $zoneText -notmatch 'pendingEnd=0' -or $zoneText -notmatch 'pendingBreaksEnd=0' -or $zoneText -notmatch 'breaks=[1-9]' -or $zoneText -notmatch 'demat=[1-9]' `
        -or $zoneText -notmatch 'mat=[1-9]' -or $zoneText -notmatch 'autobattles=[1-9]') {
        $zoneOut | Write-Output
        throw "SimHarness --observer-zones --hours 0.1 --determinism failed (exit $LASTEXITCODE)"
    }
    Write-Output "SimHarness smoke ok: --quick --determinism, --stage7-loop --hours 0.1 --determinism, --observer-zones --hours 0.1 --determinism"
}

Write-Output "Build ready: $out"
Get-ChildItem $out -Filter '*.dll' | ForEach-Object { Write-Output "  $($_.FullName) ($($_.Length) bytes)" }
