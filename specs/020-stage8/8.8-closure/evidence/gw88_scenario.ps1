param(
    [int]$WaitSec = 420
)
$ErrorActionPreference = 'Stop'
$env:ALLOW_PIXEL = '1'
$root = 'D:\work\cosmoteer-global-war'
. 'D:\work\tools\ui.ps1'
$logDir = Join-Path $root '.test-run\save\Mods\globalwar'
$logPath = Join-Path $logDir 'global-war.log'
pwsh -File (Join-Path $root 'scripts\prepare-test-profile.ps1') | Write-Output
$canonBackup = 'D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame'
$savesRoot = Join-Path $root '.test-run\save\Saved Games'
$canonPath = Join-Path $savesRoot 'Quick Saves\Quick-Save 2026-12-31_03-08-02.savedgame'
if (Test-Path -LiteralPath $savesRoot) { Remove-Item -LiteralPath $savesRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $savesRoot 'Quick Saves') | Out-Null
Copy-Item -LiteralPath $canonBackup -Destination $canonPath -Force
$settingsPath = Join-Path $root '.test-run\save\settings.rules'
$st = Get-Content -LiteralPath $settingsPath -Raw
$st = $st -replace '(?m)^(\s*)AutoSave = true', '${1}AutoSave = false'
Set-Content -LiteralPath $settingsPath -Value $st -Encoding UTF8 -NoNewline
foreach ($h in 'gw-tunnel.json','gw-market.json','gw-company.json','gw-scene.json','gw87.json','gw88.json','global-war.log') {
    $p = Join-Path $logDir $h
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
}
$sceneJson = '{"mode":"scenario","money":100000}'
[System.IO.File]::WriteAllText((Join-Path $logDir 'gw88.json'), $sceneJson, (New-Object System.Text.UTF8Encoding($false)))
Write-Output ('hook=' + $sceneJson)
$steamArgs = '-applaunch 799600 --rootsavepath ' + (Join-Path $root '.test-run\save') + ' --rootcachepath ' + (Join-Path $root '.test-run\cache') + ' --no-audio'
Start-Process -FilePath 'D:\steam\steam.exe' -ArgumentList $steamArgs | Out-Null
Start-Sleep -Seconds 45
$p = $null
for ($i = 0; $i -lt 40; $i++) {
    $p = Get-Process -Name Cosmoteer -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($p -and $p.MainWindowHandle -ne 0) { break }
    Start-Sleep -Seconds 2
}
if (-not $p) { throw 'Cosmoteer window not found' }
$guiDeadline = (Get-Date).AddSeconds(120)
while ((Get-Date) -lt $guiDeadline) {
    if ((Test-Path -LiteralPath $logPath) -and ((Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue) -match 'GUI hotkey updated')) { break }
    Start-Sleep -Seconds 1
}
Start-Sleep -Seconds 2
function LogText {
    if (Test-Path -LiteralPath $logPath) { return (Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue) }
    return ''
}
$loaded = $false
for ($try = 0; $try -lt 5 -and -not $loaded; $try++) {
    Bring-ToFront $p.MainWindowHandle
    Start-Sleep -Seconds 2
    Invoke-Click 120 31
    $loadDeadline = (Get-Date).AddSeconds(40)
    while ((Get-Date) -lt $loadDeadline) {
        Start-Sleep -Seconds 2
        $lt = LogText
        if ($lt -and $lt.Contains('MODE START loaded')) { $loaded = $true; break }
    }
}
Write-Output ('loaded=' + $loaded)
function Shot([string]$name) {
    try {
        $mon = Get-MonRectByDevice 'DISPLAY1'
        Save-ScreenRect ('D:\Temp\' + $name + '.png') $mon | Out-Null
    } catch { Write-Output ('shot error: ' + $_.Exception.Message) }
}
# The canonical Observer save loads paused; resume (Space) so strategy ticks advance.
Bring-ToFront $p.MainWindowHandle
Start-Sleep -Seconds 2
Send-Key 0x20 1
Write-Output 'sent Space (unpause)'
$deadline = (Get-Date).AddSeconds($WaitSec)
$shotStation = $false
$shotTunnel = $false
$done = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    $lt = LogText
    if (-not $lt) { continue }
    if (-not $shotStation -and $lt.Contains('GW88 station rebuilt')) { $shotStation = $true; Shot 'gw88_scenario_station' }
    if (-not $shotTunnel -and $lt.Contains('GW88 tunnel probe spawned')) { $shotTunnel = $true; Start-Sleep -Seconds 3; Shot 'gw88_scenario_tunnel' }
    if ($lt.Contains('GW88 scenario done') -or $lt.Contains('GW88 error')) { $done = $true; break }
}
Start-Sleep -Seconds 3
Shot 'gw88_scenario_final'
$p2 = Get-Process -Name Cosmoteer -ErrorAction SilentlyContinue | Select-Object -First 1
if ($p2) { $p2.CloseMainWindow() | Out-Null; if (-not $p2.WaitForExit(15000)) { $p2.Kill() } }
$out = 'D:\Temp\gw88_scenario.log'
if (Test-Path -LiteralPath $logPath) { Copy-Item -LiteralPath $logPath -Destination $out -Force }
$text = LogText
$lines = ($text -split "`r?`n")
Write-Output ('RESULT done=' + $done + ' lines=' + $lines.Count)
$lines | Where-Object { $_ -match 'GW88 |COMPANY op=|COMPANY market|PATCHES applied|BOOT ok|STATE migrated|MODE loaded|MODE START|STRAT adopt|TUNNEL config|Exception| error' } | Select-Object -First 160 | ForEach-Object { if ($_.Length -gt 280) { $_.Substring(0, 280) } else { $_ } }
