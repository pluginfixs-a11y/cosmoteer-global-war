# 016: игровые улики (28.12.2026, `.test-run`, RU 1920x1080 Dpi125)

## Смоук `.test-run` (загрузка v4-сейва владельца)

Профиль: `pwsh -File scripts\prepare-test-profile.ps1` (копия `build\mod` в `.test-run\save\Mods\globalwar`, настройки владельца с включёнными `radistmorse.modloader` и `globalwar.cosmoteer_mod`). Запуск: `D:\steam\steam.exe -applaunch 799600 --rootsavepath D:\work\cosmoteer-global-war\.test-run\save --rootcachepath D:\work\cosmoteer-global-war\.test-run\cache --no-audio`. Игра запускалась и закрывалась штатно (`CloseMainWindow`), профиль владельца не трогался.

Лог `.test-run\save\Mods\globalwar\global-war.log`, сессия `15:14:44 - 15:17:2x` (после клика «Продолжить» в главном меню в 15:17:00):

- `PATCHES applied=18 failed=0` (15:14:44.365), `BOOT ok: all required patches applied`.
- `CONFIG saved ... globalwar.json` / `CONFIG migrated to v2` при первом старте (15:13:18, ветка T13), при втором старте `BOOST config ... aiBoost=True`.
- `LIMIT runtime worldRadius=425000 reason=load save` (15:17:00.548).
- `MODE loaded: schemaVersion=4 seed=18037263601575199713 difficulty=NormalPlus worldRadius=425000 playMode=Main` (15:17:00.658).
- `WORLD loaded radius=425000 doodads=65 ships=113 sectors=151` (15:17:11.205).
- `GUI installed for GlobalWarGameModeManager` (15:17:11.186), `RADAR gui installed panel=(-184,-366,174,174) overlay=fill`.
- `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`, `RADAR init observer=player:0 best=ship:126EE4F3 name="Enforcer" blocks=2 range=45km mode=Cone entities=598`, далее контакты `RADAR contact ... state=BearingOnly` и `RADAR rwr source=ship:9FBE31DD state=Illuminated`.
- `STRAT adopt tagged=106 stale=0`, `STRAT cmd record=F10 mode=patrol ... ships=16`, `record=F13 mode=move`, `record=F51/F65/F149 mode=patrol`.
- `BOOST ai start ship=E81542D1 name="Kingfisher" -> Charging plannedM=5 ...` (AI-разгон Q113 на pinned-флотах, `AiBoostEnabled=True`) и переходы `Idle->Charging`.
- Ошибок нет: строки `Exception`/`ERROR`/`RADAR ... error`/`STATE load error` в сессии отсутствуют (единственное совпадение с «missing» - штатное `STRAT blueprints ok=44 missing=0`).

Скриншот `D:\Temp\gw016_smoke_loaded.png`: корабль Enforcer, панель радара над миникартой (режимы «Конус»/«Активен», круг, луч, силуэт), СПО-дуги, миникарта, панель команд с кнопкой буста, HUD-профиль не показан.

## Что смоук НЕ проверяет (ручная проверка владельца)

- MP 2 ПК на 18 патчах: `AllowMPInput`/`MPBoostInput` в Career/Creative (SP и MP), подпись настроек `tuning-mismatch`, блок живых настроек в MP (`SettingsMultiplayerLocked`) - только код/юнит-тесты.
- Creative по умолчанию (LocalPlayerIndex=-4): буст на выбранном корабле (кнопка/горячая клавиша K) - код (`BoostNetRules.IsShipAuthorizedForBoost`, `BoostGui.IsOwnedByLocal`), тест `BoostNetRulesTests.Authorization_CreativeSentinel...`; в игре не проверялось.
- Клик по панели радара и fade панели/СПО при открытой карте войны (T72/T41/T44) - код/сборка, в игре не проверялось.
- Повреждённый сейв без `StateJson` (T11) - юнит-тест/код; в игре проверять на копии профиля.
- T49/T50/T51 (ИИ после капитуляции, пиратские цели, атрибуция урона репутации) - Core-тесты; в игре 10 с модельного времени не дошли до решений ИИ.

## Сборка и установка

- `scripts\build.ps1`: 416/416 тестов, SimHarness smoke ok (`--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`).
- `scripts\install-mod.ps1` при закрытой игре: бэкап `settings.rules.bak-globalwar-20261228-151808`, профиль владельца обновлён; DLL после финальной сборки сверены по SHA256 (см. `docs/Tech_Sim.md` §16 / итоговый отчёт).
