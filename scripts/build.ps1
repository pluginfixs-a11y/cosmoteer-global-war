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

if (-not $SkipTests) {
    & dotnet test $tests -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }
}

& dotnet build $core -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Core build failed with exit code $LASTEXITCODE" }

& dotnet build $harness -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "SimHarness build failed with exit code $LASTEXITCODE" }

& dotnet build $proj -c Release -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -Path (Join-Path $mod '*') -Destination $out -Recurse -Force
foreach ($required in @('GlobalWar.dll', 'A_GlobalWarCore.dll')) {
    $path = Join-Path $out $required
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing build output: $path" }
}
$stale = Join-Path $out 'GlobalWar.Core.dll'
if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Force }
Write-Output "Build ready: $out"
Get-ChildItem $out -Filter '*.dll' | ForEach-Object { Write-Output "  $($_.FullName) ($($_.Length) bytes)" }
