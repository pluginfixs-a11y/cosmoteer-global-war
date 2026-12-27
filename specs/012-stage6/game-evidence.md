# 012 (этап 6): игровые улики (27.12.2026, `.test-run`, RU 1920x1080)

Профиль `.test-run` обновлён `scripts\prepare-test-profile.ps1` из `build\mod` (хэши DLL совпадают с `build\mod`). Старый сейв `.test-run` (схема v3, прогон 007e 27.12.2026 15:11-15:15) сохранён.

## 1. Запуск нового мода

- Запуск: `D:\steam\steam.exe -applaunch 799600 --rootsavepath D:\work\cosmoteer-global-war\.test-run\save --rootcachepath D:\work\cosmoteer-global-war\.test-run\cache --no-audio` (команда `steam://run/799600//...` в этот раз открыла игру с профилем владельца без аргументов; рабочий путь - `-applaunch` с раздельными аргументами).
- Лог `.test-run\save\Mods\globalwar\global-war.log` (16:38:53): `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied`. Временных хуков нет.

## 2. Миграция старого v3-сейва (007e) -> v4

- Клик «Продолжить» в главном меню (105,30), 16:39:31:
  - `STATE migrated v3->v4 world=kept strategy=backfill spawn=true`
  - `STRAT cache bytes=1764418 ms=44.57`
  - `MODE loaded: schemaVersion=4 seed=18037263601575199713 difficulty=NormalPlus worldRadius=425000 playMode=Main ...`
  - `WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`
  - `STRAT adopt tagged=106 stale=0`
  - `STRAT cache bytes=1764418 ms=14.76`
  - `RADAR reset loaded=true ...`, `MODE player ship=EC80D3B1 playerIndex=0 isLocal=True`
- `Exception`/`ERROR`/`BLOCKER`/`STRAT ... error` - 0.

## 3. Тик, QuickSave/QuickLoad v4

- Space (снятие паузы): `STRAT tick t=1336 ... t=1345 fleets=211 convoys=74 events=70` (модельное время идёт с сохранённого тика).
- Ctrl+S: `16:40:03.484 STRAT cache bytes=1765538 ms=18.60`.
- Ctrl+L: `16:40:12.307 MODE loaded: schemaVersion=4 ...`, `16:40:21.413 WORLD loaded radius=425000 ... ships=113 sectors=151`, `16:40:21.451 STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765538 ms=6.39`; ошибок - 0.
- Игра закрыта, `scripts\install-mod.ps1` установил сборку в профиль владельца (бэкап `settings.rules.bak-globalwar-20261227-164039`), SHA256 `GlobalWar.dll`/`A_GlobalWarCore.dll` совпадают с `build\mod` (после стыковки 4-5-6 переустановлено заново: `B25BAE25AB8374C5...`/`D3666E961597FD92...`, бэкап `settings.rules.bak-globalwar-20261227-170735`).

## 4. Что не проверено в игре

- Новые события этапа 6 в живом логе (`StationCaptured`, `StationDestroyed`, `StationBuilt`, `SectorCaptured`, `SectorResettled`, `Capitulation`) не наблюдались: прогон 10 с модельного времени не дошёл до первого решения ИИ (`tick 301`; сейв был на тике 1335, следующее решение 1501). Покрыты юнит-тестами и `SimHarness` 50 ч.
- Новая игра с этапом 6, 1280x720/EN, 300k/600k, MP не проверялись.
