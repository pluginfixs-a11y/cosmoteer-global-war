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
- Игра закрыта, `scripts\install-mod.ps1` установил сборку в профиль владельца (бэкап `settings.rules.bak-globalwar-20261227-164039`), SHA256 `GlobalWar.dll`/`A_GlobalWarCore.dll` совпадают с `build\mod` (после стыковки 4-5-6 переустановлено заново: `E44AF53BBC37208B...`/`D4E299B417394802...`, бэкап `settings.rules.bak-globalwar-20261227-171520`).

## 4. Что не проверено в игре

- Новые события этапа 6 в живом логе (`StationCaptured`, `StationDestroyed`, `StationBuilt`, `SectorCaptured`, `SectorResettled`, `Capitulation`) не наблюдались: прогон 10 с модельного времени не дошёл до первого решения ИИ (`tick 301`; сейв был на тике 1335, следующее решение 1501). Покрыты юнит-тестами и `SimHarness` 50 ч.
- Новая игра с этапом 6, 1280x720/EN, 300k/600k, MP не проверялись.

## 5. Смоук итерации 013 (после глубокого iceman-аудита, 27.12.2026 17:35)

- Профиль `.test-run` обновлён `prepare-test-profile.ps1` текущей сборкой (326/326 тестов); запуск `D:\steam\steam.exe -applaunch 799600 --rootsavepath ...`.test-run\save --rootcachepath ...`.test-run\cache --no-audio`.
- Лог: `17:35:24 CONFIG loaded: charge=10s base=5 max=10`, `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied`.
- Загрузка сейва v4 (клик «Продолжить»): `17:35:59 STRAT cache bytes=1765538 ms=98.67`, `MODE loaded: schemaVersion=4 seed=18037263601575199713 ...`, `17:36:08 WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765467 ms=16.96`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`, `MODE player ship=EC80D3B1 playerIndex=0 isLocal=True`. Исключений/ошибок за сессию (`Exception`/`ERROR`/`BLOCKER`/`STRAT error`) - 0. Игра закрыта.
- Не проверялось в игре: проявление новых правок 013 (динамическая вражда радара после капитуляции, обновление инспектора карты, деньги Observer, отказ неверного `Boost.Hotkey`) - покрыты Core-тестами/кодом; в живом логе проверены только загрузка и проход материалов/радара без ошибок.

## 6. Смоук финальной сборки 013 (27.12.2026 17:49)

- После волны 2 правок (валидация радарных хоткеев, сброс `AsteroidFieldLod`, кламп сводок, GUI): профиль `.test-run` обновлён, запуск `17:49:31 base initializing`, `17:49:31 CONFIG loaded: charge=10s base=5 max=10`, `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied`.
- Загрузка сейва v4 (клик «Продолжить»): `17:49:58 MODE loaded: schemaVersion=4 seed=18037263601575199713 ...`, `17:50:07 WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765467 ms=19.20`; исключений/ошибок за сессию - 0. Игра закрыта.

## 7. Смоук финальной сборки 014 (27.12.2026 19:12-19:13)

- Профиль `.test-run` обновлён `prepare-test-profile.ps1` из `build\mod` (336/336 тестов; хэши `GlobalWar.dll` и `A_GlobalWarCore.dll` совпадают с `build\mod`). Запуск: `19:12:33 base initializing`, `CONFIG loaded: charge=10s base=5 max=10`, `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied`.
- Загрузка старого v4-сейва через обновлённый валидатор (клик «Продолжить»): `19:13:01 MODE loaded: schemaVersion=4 seed=18037263601575199713 ...`, `19:13:10 WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765467 ms=19.12`, `RADAR reset loaded=true ...`; исключений/ошибок/`InvalidData` за сессию - 0. Игра закрыта.
- Не проверялось в игре: новые LOD-коллизии и не-респавн уничтоженных камней (нужен бой/добыча в поле), карта с владельцем 2..5, `AllowMPInput` в MP 2 ПК, откат времени буста; покрыты тестами/кодом.
- Финальная сборка после ревью (27.12.2026 19:33): `build.ps1` 339/339, `GlobalWar.dll` 279040 Б SHA256 `DA36F3315BFABCE3178191C44741E89B9DE661D24B59C9E2E5C057EA8AB7C7A7`, `A_GlobalWarCore.dll` 233472 Б SHA256 `B78C4213107AA7242F39E5ECF0F98E3979DDE60E2F594325CBF7EF54495FFBE2`; смоук `.test-run`: `PATCHES applied=18 failed=0`, `BOOT ok`, старый v4-сейв `MODE loaded schemaVersion=4`, `WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765467 ms=20.48`, `RADAR reset loaded=true`, ошибок 0; игра закрыта. `install-mod.ps1` установил эту сборку в профиль владельца (бэкап `settings.rules.bak-globalwar-20261227-193421`), SHA256 установленных DLL совпадают с `build\mod`.

## 8. Смоук финальной сборки 015 (27.12.2026 21:49)

- Профиль `.test-run` обновлён `prepare-test-profile.ps1` из `build\mod` (383/383 тестов). Запуск: `21:48:50 PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied`.
- Загрузка старого v4-сейва (клик «Продолжить»): `21:49:14 MODE loaded: schemaVersion=4 seed=18037263601575199713 ...`, `21:49:25 WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1765467 ms=17.93`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`, `MODE START loaded=True`.
- Runtime 015 в логе: `STRAT cmd record=F10 mode=patrol target=59251,41566 ships=16`, `F13 mode=move`, `F19 mode=patrol`; `BOOST ai start` на 53 кораблях военных pinned-флотов (конвои не разгоняются); исключений/ошибок/`STRAT error` - 0. Игра закрыта.
- `install-mod.ps1`: профиль владельца установлен, бэкап `settings.rules.bak-globalwar-20261227-214947`; SHA256 `GlobalWar.dll` `BFFC674533F8D86F2DBF3598F2D8F32D0F71F2DDCD57B47D5E73B381E3977E0F` (323072 Б), `A_GlobalWarCore.dll` `938B9F23E8A0166BE901F9A35F202C5C65E4A3FBA8DBC28D9D3BC87C6920BEDD` (251904 Б) совпадают с `build\mod`.
- Не проверялось в игре: реальный бой (`STRAT realbattle`, `STRAT player-action`), QuickSave/QuickLoad, Observer-смоук, карта/настройки после 015; покрыты `SimHarness --stage7-loop`, Core-тестами и кодом.

