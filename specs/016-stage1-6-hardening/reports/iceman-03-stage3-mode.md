# 016 stage 3 bughunt (mode/new game/Observer/DevShow/profile/money/save v1-v4/settings/config)

Scope: read-only review of `GlobalWarInit.cs`, `GlobalWarModeManager.cs`, `GlobalWarSimModeManager.cs`, `GlobalWarState.cs`, `GlobalWarSettingsGui.cs`, `GlobalWarModeConfigGui.cs`, `BoostConfig.cs`, `ModEntry.cs`, `GlobalWarHotkey.cs`, `mod/strings/{ru,en}.rules`, tests `GlobalWarStateTests.cs`, `GlobalWarConfigTests.cs`, `Iteration015Tests.cs`; cross-check with `AGENTS.md`, `Tech_Mode.md` §12, `Tech_Base.md`, `Tech_World.md` §1-2, `Owner_Feedback_2026-12-26.md`, `Vision_v1.md` §7/§10, `012-stage6/audit.md`, `015/plan.md`. No build/tests run.

## Findings

1. **major** `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:103-118,336-370` — Missing-StateJson recovery is half-broken for Main/DevShow.
   - Сценарий: сейв повреждён так, что `StateJson` пуст/отсутствует; load ctor логирует `STATE missing in save: recreated from Init ...` и создаёт свежий `CreateNew(...)` (WorldSpawned=false, дефолтный профиль/мир/стратегия).
   - Риск: `OnGameStarting(loaded=true)` не спавнит мир/стартовый корабль при `WorldSpawned==false` (только лог `WORLD legacy spawn skipped...`/`WORLD loaded...`) и не вызывает `SpawnStarterShip()`. Main/DevShow загружаются без корабля и без физических объектов мира, прогресс профиля потерян молча. Observer менее затронут (корабль не нужен).
   - Фикс (набросок): при missing-StateJson либо fail-closed (бросить `InvalidDataException` с понятной причиной), либо полноценный recovery: пометить восстановление, выставить `WorldSpawned` по факту/спавнить мир и стартовый корабль для Main/DevShow, явно залогировать сброс профиля/прогресса. Риск фикса: можно случайно заспавнить дубли на нестандартном повреждённом сейве; нужен тест на missing-StateJson + loaded path.

2. **minor** `src/CosmoteerGlobalWar/GlobalWarState.cs:206-217` (`ValidateState`) — контракт Observer/DevShow money==0 не валидируется.
   - Сценарий: вручную/повреждённый сейв с `playMode=Observer|DevShow` и `profile.money>0` проходит `ValidateState`/`Deserialize`.
   - Риск: состояние формально валидно, но противоречит Tech_Mode §12 («Observer/DevShow: 0») и `CreateNew()`; рантайм потом самолечится (`ForceObserverEconomy`/`SyncProfileFromGame`, `GlobalWarModeManager.cs:312-314,363-365,457-480`), но до sync/hash окно несогласованности остаётся, а файл может хранить неверное значение.
   - Фикс: добавить проверку `money == 0` для Observer/DevShow (или нормализовать при load с логом). Риск: ломает старые/ручные сейвы с ненулевым Observer money (но runtime уже их обнуляет).

3. **minor** `src/CosmoteerGlobalWar/BoostConfig.cs:155-203,204-221` — миграция конфига v0/v1 не сохраняется на диск.
   - Сценарий: старый `globalwar.json` (ConfigVersion 0/1) загружается; `Load()` мигрирует RwrMinAlpha (v0), форсирует `AiBoostEnabled=true` для <2, ставит `ConfigVersion=2` в памяти, но не пишет файл. `LoadOrCreate()` сохраняет только отсутствующий файл.
   - Риск: диск остаётся на старой схеме, миграция повторяется каждый запуск; поведение зависит от кода миграции, а не от файла. Функционально не ломает текущие значения (тестами зафиксировано), но усложняет диагностику/ручную правку.
   - Фикс: после успешной миграции `Save()` атомарно (или `LoadOrCreate` сохранять когда версия поднята). Риск: неожиданная перезапись пользовательского файла при загрузке (нужен лог/бэкап-поведение по существующему паттерну).

4. **nit** `src/CosmoteerGlobalWar/GlobalWarSettingsGui.cs:271-305,318-350` — игроку показывается сырой текст валидатора.
   - Сценарий: не-hotkey ошибка (например число вне диапазона, прошедшее мимо UI clamp) попадает в `CollectErrors()` как `Boost.* must be ...`; `ApplyDraft()` показывает `SettingsInvalidFmt` с этим английским текстом.
   - Риск: смешанный RU/EN текст в UI настроек (слоп/UX). Не ломает сохранение.
   - Фикс: локализовать known-коды ошибок или показывать общее локализованное сообщение + поле; детали оставить в логе. Риск: нужно добавить строки ru/en.

5. **quickwin** `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:105-113` — recovery-лог недостаточно явный.
   - Сценарий: missing StateJson.
   - Риск: лог говорит «recreated from Init», но не говорит, что деньги/репутация/слоты/флаги мира сброшены к дефолтам.
   - Фикс: добавить в лог `profile reset to defaults` / `worldSpawned=false` / `strategy=init`. Риск: нулевой.

## Проверено (без дефектов)

- New game: `GlobalWarInit` валидирует difficulty/playMode/radius и MP-only-main (`GlobalWarInit.cs:25-45`); GUI создаёт только SP (`GlobalWarModeConfigGui.cs:160-178`, `MPPlayers=null`).
- Observer/DevShow: `CreateNew` даёт money=0 для non-Main (`GlobalWarState.cs:150-160`); Observer не спавнит корабль (`GlobalWarModeManager.cs:184-196`), камера на HomeSpawn; DevShow спавнит корабль и логирует skeleton.
- Save/load stage 3 seam: schema v4, миграции 1->2->3->4 зарегистрированы (`GlobalWarState.cs:651-656,919-941`); required fields проверяются; старые schema>supported reject.
- Настройки/конфиг: hotkey валидируется через `GlobalWarHotkey.TryParse` + hook (`ModEntry.cs:85-97`, `BoostConfig.cs:259-301`); radar hotkeys валидируются; live-apply копирует клон и применяет Boost/Radar/Limits/GUI; restart только для `ForceUnlimitedLinearVelocity`.
- Строки: parity `ru.rules`/`en.rules` = 208/208 ключей, расхождений нет; ключевые stage-3 строки присутствуют.
- SimMode/hostility seam: `GlobalWarSimModeManager` использует static faction matrix + war-state A/B override (`GlobalWarSimModeManager.cs:35-61`).

Самопроверка вложенным проверяющим: **не запускалась** (узкая read-only задача, находки сверены прямым чтением исходников).