param(
    [string]$SaveRoot = "$env:USERPROFILE\Saved Games\Cosmoteer\76561199240971302",
    [string]$ModSource = (Join-Path (Split-Path -Parent $PSScriptRoot) 'build\mod'),
    [string]$ModFolderName = 'globalwar',
    [switch]$NoSettings
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $SaveRoot)) { throw "Save root not found: $SaveRoot" }
if (-not (Test-Path -LiteralPath (Join-Path $ModSource 'GlobalWar.dll'))) { throw "Built mod not found: $ModSource (run scripts\build.ps1 first)" }

$modsDir = Join-Path $SaveRoot 'Mods'
$target = Join-Path $modsDir $ModFolderName
New-Item -ItemType Directory -Force -Path $target | Out-Null

# Copy game-mod payload only (no logs/config/cache).
foreach ($name in @('mod.rules', 'GlobalWar.dll', 'A_GlobalWarCore.dll', 'ships', 'strings')) {
    $src = Join-Path $ModSource $name
    if (-not (Test-Path -LiteralPath $src)) { throw "Missing build file/folder: $src" }
    Copy-Item -LiteralPath $src -Destination $target -Recurse -Force
}
$staleCore = Join-Path $target 'GlobalWar.Core.dll'
if (Test-Path -LiteralPath $staleCore) { Remove-Item -LiteralPath $staleCore -Force }
Write-Output "Installed mod files: $target"

if ($NoSettings) { return }

$settingsPath = Join-Path $SaveRoot 'settings.rules'
if (-not (Test-Path -LiteralPath $settingsPath)) { throw "settings.rules not found: $settingsPath" }
$text = Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8
$yaml = 'D:/steam/steamapps/workshop/content/799600/3577650065'
$modFwd = ($target -replace '\\', '/')

$ts = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $SaveRoot ("settings.rules.bak-globalwar-" + $ts)
Copy-Item -LiteralPath $settingsPath -Destination $backup -Force
Write-Output "Settings backup: $backup"

$enabledMatch = [regex]::Match($text, '(?s)EnabledMods\s*\[\s*(.*?)\s*\]')
if (-not $enabledMatch.Success) { throw "EnabledMods block not found in $settingsPath" }
$items = [System.Collections.Generic.List[string]]::new()
foreach ($m in [regex]::Matches($enabledMatch.Groups[1].Value, '"([^"]+)"')) { $items.Add($m.Groups[1].Value) }
foreach ($need in @($yaml, $modFwd)) {
    if (-not ($items -contains $need)) { $items.Add($need) }
}
$listText = ($items | ForEach-Object { "`t`t`"$_`"" }) -join "`n"
$enabledReplacement = "EnabledMods`n`t[`n$listText`n`t]"
$text = $text.Substring(0, $enabledMatch.Index) + $enabledReplacement + $text.Substring($enabledMatch.Index + $enabledMatch.Length)

$trustedMatch = [regex]::Match($text, '(?s)TrustedMods\s*\[\s*(.*?)\s*\]')
if ($trustedMatch.Success) {
    $trustedItems = [System.Collections.Generic.List[string]]::new()
    foreach ($m in [regex]::Matches($trustedMatch.Groups[1].Value, '"([^"]+)"')) { $trustedItems.Add($m.Groups[1].Value) }
    if (-not ($trustedItems -contains $modFwd)) { $trustedItems.Add($modFwd) }
    $tList = ($trustedItems | ForEach-Object { "`t`t`"$_`"" }) -join "`n"
    $tReplacement = "TrustedMods`n`t[`n$tList`n`t]"
    $text = $text.Substring(0, $trustedMatch.Index) + $tReplacement + $text.Substring($trustedMatch.Index + $trustedMatch.Length)
} else {
    $enabledMatch2 = [regex]::Match($text, '(?s)EnabledMods\s*\[\s*.*?\s*\]')
    $insertAt = $enabledMatch2.Index + $enabledMatch2.Length
    $text = $text.Substring(0, $insertAt) + "`n`tTrustedMods`n`t[`n`t`t`"$modFwd`"`n`t]" + $text.Substring($insertAt)
}
Set-Content -LiteralPath $settingsPath -Value $text -Encoding UTF8 -NoNewline
Write-Output "EnabledMods now includes: $yaml ; $modFwd"
Write-Output "TrustedMods now includes: $modFwd"
