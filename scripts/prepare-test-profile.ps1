param(
    [string]$Profile = 'D:\work\cosmoteer-global-war\.test-run',
    [string]$ModPath = 'D:\work\cosmoteer-global-war\build\mod',
    [string]$OwnerSettings = "$env:USERPROFILE\Saved Games\Cosmoteer\76561199240971302\settings.rules"
)

$ErrorActionPreference = 'Stop'
$save = Join-Path $Profile 'save'
$cache = Join-Path $Profile 'cache'
New-Item -ItemType Directory -Force -Path $save, $cache | Out-Null

# Cosmoteer loads mod folders only from RootSavePath\Mods (or Steam workshop), so the test
# profile needs its own copy of the mod to get mod.rules actions and localized strings.
$modsDst = Join-Path $save 'Mods\globalwar'
if (Test-Path -LiteralPath $modsDst) { Remove-Item -LiteralPath $modsDst -Recurse -Force }
New-Item -ItemType Directory -Force -Path $modsDst | Out-Null
Copy-Item -Path (Join-Path $ModPath '*') -Destination $modsDst -Recurse -Force

$dst = Join-Path $save 'settings.rules'
if (-not (Test-Path -LiteralPath $OwnerSettings)) {
    throw "Owner settings not found: $OwnerSettings"
}
Copy-Item -LiteralPath $OwnerSettings -Destination $dst -Force

$text = Get-Content -LiteralPath $dst -Raw -Encoding UTF8
$yaml = 'D:/steam/steamapps/workshop/content/799600/3577650065'
$modFwd = ($modsDst -replace '\\', '/')

$enabledMatch = [regex]::Match($text, '(?s)EnabledMods\s*\[\s*.*?\s*\]')
if (-not $enabledMatch.Success) { throw "EnabledMods block not found in $dst" }
$enabledReplacement = "EnabledMods`n`t[`n`t`t`"$yaml`"`n`t`t`"$modFwd`"`n`t]"
$text = $text.Substring(0, $enabledMatch.Index) + $enabledReplacement + $text.Substring($enabledMatch.Index + $enabledMatch.Length)

$trustedReplacement = "TrustedMods`n`t[`n`t`t`"$modFwd`"`n`t]"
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
