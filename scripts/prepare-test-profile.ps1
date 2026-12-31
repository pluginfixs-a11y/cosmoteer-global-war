param(
    [string]$Profile = '',
    [string]$ModPath = '',
    [string]$OwnerSettings = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Profile)) { $Profile = Join-Path $repoRoot '.test-run' }
if ([string]::IsNullOrWhiteSpace($ModPath)) { $ModPath = Join-Path $repoRoot 'build\mod' }
if ([string]::IsNullOrWhiteSpace($OwnerSettings)) {
    $profilesRoot = Join-Path $env:USERPROFILE 'Saved Games\Cosmoteer'
    $profiles = @(Get-ChildItem -LiteralPath $profilesRoot -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'settings.rules') })
    if ($profiles.Count -ne 1) {
        throw "Cannot auto-detect Cosmoteer profile under $profilesRoot (found $($profiles.Count) dirs with settings.rules); pass -OwnerSettings explicitly."
    }
    $OwnerSettings = Join-Path $profiles[0].FullName 'settings.rules'
    Write-Output "Detected owner settings: $OwnerSettings"
}

# Validate source payload and settings BEFORE cleaning the target test profile.
$required = @('mod.rules', 'GlobalWar.dll', 'A_GlobalWarCore.dll', 'ships', 'strings', 'doodads')
foreach ($name in $required) {
    $src = Join-Path $ModPath $name
    if (-not (Test-Path -LiteralPath $src)) { throw "Missing build file/folder: $src" }
}
if (-not (Test-Path -LiteralPath $OwnerSettings)) { throw "Owner settings not found: $OwnerSettings" }

$save = Join-Path $Profile 'save'
$cache = Join-Path $Profile 'cache'
New-Item -ItemType Directory -Force -Path $save, $cache | Out-Null

# Cosmoteer loads mod folders only from RootSavePath\Mods (or Steam workshop), so the test
# profile needs its own copy of the mod to get mod.rules actions and localized strings.
$modsDst = Join-Path $save 'Mods\globalwar'
$srcFull = [IO.Path]::GetFullPath($ModPath).TrimEnd('\', '/')
$dstFull = [IO.Path]::GetFullPath($modsDst).TrimEnd('\', '/')
if ([string]::Equals($srcFull, $dstFull, [StringComparison]::OrdinalIgnoreCase)) {
    throw "ModPath and test profile mod target are the same folder: $dstFull"
}
if (Test-Path -LiteralPath $modsDst) { Remove-Item -LiteralPath $modsDst -Recurse -Force }
New-Item -ItemType Directory -Force -Path $modsDst | Out-Null
# 018 (F25): copy only the game-mod payload; never carry global-war.log/globalwar.json/pdb/deps
# from the build folder into a clean smoke profile. Future top-level mod assets are copied too.
foreach ($name in $required) {
    $src = Join-Path $ModPath $name
    Copy-Item -LiteralPath $src -Destination $modsDst -Recurse -Force
}
foreach ($item in Get-ChildItem -LiteralPath $ModPath -Force) {
    if ($required -contains $item.Name -or $item.Name -eq 'GlobalWar.Core.dll') { continue }
    if (-not $item.PSIsContainer) {
        if ($item.Name -match '\.(pdb|log|tmp|bak)$' -or $item.Name -like '*.deps.json' -or $item.Name -eq 'globalwar.json') { continue }
    }
    Copy-Item -LiteralPath $item.FullName -Destination $modsDst -Recurse -Force
}

$dst = Join-Path $save 'settings.rules'
Copy-Item -LiteralPath $OwnerSettings -Destination $dst -Force

$text = Get-Content -LiteralPath $dst -Raw -Encoding UTF8
$yaml = 'D:/steam/steamapps/workshop/content/799600/3577650065'
$modFwd = ($modsDst -replace '\\', '/')

$enabledMatch = [regex]::Match($text, '(?s)EnabledMods\s*\[\s*.*?\s*\]')
if (-not $enabledMatch.Success) { throw "EnabledMods block not found in $dst" }
$enabledReplacement = "EnabledMods`n`t[`n`t`t`"$yaml`"`n`t`t`"$modFwd`"`n`t]"
$text = $text.Substring(0, $enabledMatch.Index) + $enabledReplacement + $text.Substring($enabledMatch.Index + $enabledMatch.Length)

$trustedReplacement = "TrustedMods`n`t[`n`t`t`"$yaml`"`n`t`t`"$modFwd`"`n`t]"
$trustedMatch = [regex]::Match($text, '(?s)TrustedMods\s*\[\s*.*?\s*\]')
if ($trustedMatch.Success) {
    $text = $text.Substring(0, $trustedMatch.Index) + $trustedReplacement + $text.Substring($trustedMatch.Index + $trustedMatch.Length)
} else {
    $enabledMatch2 = [regex]::Match($text, '(?s)EnabledMods\s*\[\s*.*?\s*\]')
    $insertAt = $enabledMatch2.Index + $enabledMatch2.Length
    $text = $text.Substring(0, $insertAt) + "`n`t" + $trustedReplacement + $text.Substring($insertAt)
}
Set-Content -LiteralPath $dst -Value $text -Encoding UTF8 -NoNewline
Write-Output "Profile ready: $dst"
Write-Output "EnabledMods: $yaml ; $modFwd"
