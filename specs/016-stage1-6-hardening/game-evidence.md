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

## Повторный смоук на финальной сборке (коммит `1821874`, 15:30:58 - 15:32:15)

- `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied` (15:30:58.682).
- `CONFIG saved ... globalwar.json` / `CONFIG migrated to v2` (15:30:58.570, T13-путь на первом старте), `BOOST config ... aiBoost=True`.
- `LIMIT runtime worldRadius=425000 reason=load save` (15:31:56.601), `MODE loaded: schemaVersion=4 seed=18037263601575199713 difficulty=NormalPlus worldRadius=425000 playMode=Main`.
- `GUI installed for GlobalWarGameModeManager` (15:32:08.150), `RADAR gui installed panel=(-184,-366,174,174) overlay=fill`, `WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`.
- `STRAT adopt tagged=106 stale=0`, `STRAT cmd record=F10 mode=patrol ... ships=16`, `record=F13 mode=move`, `record=F19/F30/F44 mode=patrol`.
- `BOOST ai start ship=E81542D1 name="Kingfisher" -> Charging ...` (AI-разгон Q113).
- Ошибок нет: 188 строк сессии, `Exception`/`ERROR`/` error`/`FAIL` (кроме `failed=0`) - 0 совпадений.
- Игра закрыта после прогона (`CloseMainWindow`, затем `Stop-Process` для зависшего окна); профиль `.test-run`, профиль владельца не затронут.
- Скриншот загруженного мира с предыдущего смоука той же ветки кода: `D:\Temp\gw016_smoke_loaded.png` (Enforcer, панель радара, СПО, миникарта, панель команд с бустом).

## Третий смоук на финальной сборке (коммит `deaae86`, 15:54:11 - 15:55:20)

- `PATCHES applied=18 failed=0`, `BOOT ok: all required patches applied` (15:54:11.895), `CONFIG migrated to v2` (15:54:11.814), `BOOST config ... aiBoost=True`.
- `MODE loaded: schemaVersion=4 seed=18037263601575199713 difficulty=NormalPlus worldRadius=425000 playMode=Main` (15:55:09.610).
- `GUI installed for GlobalWarGameModeManager` (15:55:20.686), `RADAR gui installed panel=(-184,-366,174,174) overlay=fill`, `WORLD loaded radius=425000 doodads=65 ships=113 sectors=151`, `STRAT adopt tagged=106 stale=0`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`.
- Ошибок нет: 188 строк сессии, `Exception`/`ERROR`/` error`/`FAIL` (кроме `failed=0`) - 0 совпадений. Игра закрыта.

## Четвертый смоук: буст по клавише K в SP (сборка после раунда 3 гейта качества, 16:03:57 - 16:05:20)

- `PATCHES applied=18 failed=0`, `BOOT ok`, `MODE loaded: schemaVersion=4 ... worldRadius=425000 playMode=Main` (16:04:54.461), `GUI installed for GlobalWarGameModeManager` (16:05:04.348), `RADAR gui installed`, `STRAT adopt tagged=106 stale=0`.
- Нажатие K при выбранном Enforcer (список управления, `RADAR init best=ship:126EE4F3 name="Enforcer"`) в 16:05:15.578: `BOOST toggle ship=126EE4F3 -> Charging plannedM=4,891 super=0 mass=4180 recovery=7,83`, `BOOST ship=126EE4F3 name="Enforcer" Idle->Charging m=4,891 ... v=76,7`; на скриншоте `D:\Temp\gw016_k_boost.png` HUD «РАЗГОН: ЗАРЯДКА 10 с» и полоса, панель радара/СПО/миникарта, `x1 ПАУЗА`.
- Это живое подтверждение цепочки `BoostGui` -> `BoostNetwork.RequestToggle` -> `NetManager.EnqueueInput(MPBoostInput)` -> `BoostPatches.AllowInputPostfix` (SP) -> `MPBoostInput.Execute` (подпись настроек, sender, owner) -> `BoostManager.HandleToggle` на 18 патчах в SP GlobalWar. MP 2 ПК (Career/Creative) и Creative default по-прежнему только код/юнит-тесты + ручная проверка владельца.
- Ошибок нет (190 строк сессии, `Exception`/`ERROR`/` error`/`FAIL` кроме `failed=0` - 0). Игра закрыта.

## Сборка и установка

- `scripts\build.ps1`: 421/421 тестов, SimHarness smoke ok (`--quick --determinism`, `--stage7-loop --hours 0.1 --determinism`), `GlobalWar.dll` 330752 Б SHA256 `6A62C2A32098047BA93C281A4C7F55A40F7BB4BA251ECF3F920DFE6D9900402F`, `A_GlobalWarCore.dll` 253952 Б SHA256 `196720100337CEBCAE23B5A829B02AA5239153092904276589C5BD2BA441BBD9`.
- `scripts\install-mod.ps1` при закрытой игре (16:06:18): бэкап `settings.rules.bak-globalwar-20261228-160618`, профиль владельца обновлён, SHA256 установленных DLL совпадает с `build\mod`.
