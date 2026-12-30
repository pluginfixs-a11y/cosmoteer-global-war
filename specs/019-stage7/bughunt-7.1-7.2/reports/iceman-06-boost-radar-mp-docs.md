# Bughunt 7.1/7.2 - iceman-06 (boost/radar/MP/docs seams)

Область: `BoostPatches.cs`, `BoostManager.cs`, `GlobalWarSimModeManager.cs`, `GlobalWarModeManager.cs`, `Radar/*`, `Strategy/MPStrategyInputV1.cs`, `WarMapPatches.cs`, `GlobalWarInit.cs`, `GlobalWarState.cs`, `src/GlobalWar.Core/Radar/*`, доки/AGENTS (7.1/7.2). База: `db11c0c`. Не повторял закрытое/отложенное из `7.1-grid/audit.md`, `7.2-combat/audit.md`, `reports/INDEX.md` (ClampCoveragePostfix, Impulse/fire-size, маркер `[1,1%]`, CrewSourceRoles, null-Link, meta/sha тест и т.п.).

## Находки

- [major] [src/CosmoteerGlobalWar/CombatPatches.cs:520-533] — `SensorSightRadiusPostfix` умножает обзор x4 только при `Sim.Mode is GlobalWarSimModeManager`, а x4 дальность/фоллофф оружия глобальны (rules `mod/mod.rules`, `ClampRangeToWeaponCoverage`/`BulletOrigin`/`MultiHitEffectScale`/`BeamGetRangeT`/визуал без gate по режиму). → В Career/Creative (не-GW sim mode) турели/ИИ видят по ванильному sight (~410 м, см. `docs/Tech_Combat.md` замер Kingfisher/Hardhat) и не берут цель на 700-1400 м, хотя снаряды/лучи летят на x4 и теряют урон по дистанции; ручная стрельба тоже упирается в sight-проверки цели. В Observer/DevShow/GlobalWar (все `GlobalWarSimModeManager`) и в GW MP работает. → Минимальный фикс: либо применить sight x4 и в Career/Creative (с явным решением по fog-of-war), либо ограничить weapon x4 тем же GW-gate/отдельным конфигом; задокументировать выбранный режим. → Риск фикса: sight x4 раскрывает fog-of-war/круги обзора в 4 раза и меняет ванильные режимы. → Проверка: код; рантайм Career/Creative с модом не запускался (гипотеза по сценарию, механика подтверждена кодом).

- [minor] [src/CosmoteerGlobalWar/CombatPatches.cs:520-533] — sight x4 в GW масштабирует весь `SensorManager.SightRadius` (любой читатель геттера), не только наводку оружия. → В GW пассивная видимость/fog-of-war (team sight circles) становится шире на x4; это побочный эффект, а `docs/Tech_Combat.md:10,72` описывает только наводку/ИИ/AttackCommand. Радар/СПО/туман/контакты нашего радара не используют `SensorSightRadius` (проверено поиском по `src/CosmoteerGlobalWar/Radar` и `src/GlobalWar.Core/Radar` - совпадений нет; радар использует `RadarTuning`/`WorldRadarSources`). → Минимальный фикс: уточнить доку (fog-of-war тоже x4) либо патчить точку наводки оружия, а не общий геттер. → Риск: точечный патч сложнее и может пропустить AI/sight-circle места. → Проверка: код + `Select-String` по Radar.

- [minor] [AGENTS.md:99] — «Этап 6 ... 18 Harmony-целей» устарело относительно 7.2. → Читатель ориентируется на 18 патчей; фактически `ModEntry.cs:149-153` регистрирует 5 классов, суммарно 30 целей (`report.Ok`/PatchOne: Limits 5 = `Limits.cs:81,87,99,114,129`, BoostPatches 11, BoostGui 1, WarMapPatches 1, CombatPatches 12), что совпадает с `docs/Tech_Combat.md:68,85`/`7.2-combat/audit.md`. Устарел только AGENTS. → Минимальный фикс: обновить AGENTS одной цифрой (30). → Риск: чисто док. → Проверка: код (пересчитано вручную и подтверждено reviewer).

- [minor] [src/CosmoteerGlobalWar/BoostPatches.cs:210-229] — `PartHealthChangedPrefix` выполняется для любого режима/симуляции (нет gate GW) и вызывает `RadarRuntime.InvalidateScan` через статический weak-ref. → Вне GW/до бинда это лишний глобальный хук на каждое изменение HP; сейчас безопасно (try/catch + lookup по кэшу, `RadarRuntime.cs:InvalidateScanCore`), но это скрытая связь «буст-патч ↔ радар». → Минимальный фикс: gate на активный GW/наличие radar runtime или перенести invalidation в radar-патч. → Риск: легко потерять invalidation для GW. → Проверка: код.

- [quickwin] [docs/Tech_Combat.md:72] — фраза «Обзор: в режиме GW ...» не отмечает side effect на fog-of-war/sight circles при том же геттере. → Игровой смысл «вижу дальше на карте» неочевиден из дока. → Минимальный фикс: добавить 1 строку «также расширяет sight circles/fog-of-war в GW». → Риск: нет. → Проверка: код `CombatPatches.cs:520-533`.

## Проверено без новых находок

- `BoostPatches`: приоритеты 750/700/600/590/580/500, fail-closed `PatchReport` (`BoostPatches.cs:28-38,41-58`); SystemsEnabled=false в Charging/Active/Recovery отключает оружие/щит валидатор (`BoostMath.cs:35`, `BoostPatches.cs:155-177`).
- MP: `MPBoostInput` разрешён для Career/Creative/GlobalWar с sender validation (`BoostPatches.cs:267-320`); `MPStrategyInputV1` разрешён только для `GlobalWarGameModeManager` (`BoostPatches.cs:231-238`) и сам валидирует sender/type/seq/payload, не применяет состояние (`Strategy/MPStrategyInputV1.cs:43-97`).
- Сейв/Mode: `SavePreparePrefix` только GW + fail-closed при ошибке подготовки (`BoostPatches.cs:240-265`); `GlobalWarSimModeManager` сериализуется как `GlobalWarSim`, `AreEnemies` учитывает капитуляцию через `Active.State.Strategy` (`GlobalWarSimModeManager.cs:25-60`); миграции v1->v4, v4+ strict pending pairs, DevShow money нормализуется (`GlobalWarState.cs` миграции/ValidateState).
- Солнце/falloff: sun-патчи gated `GlobalWarSimModeManager` (CombatPatches.cs:99-176); weapon falloff/beam remap/coverage clamp/sprite глобальны (как в доке), маркер лучей не дублирую.

## Не проверено / границы

- Не запускал игру/тесты/сборку (read-only аудит). Career/Creative фактическое прицеливание при x4 без sight x4 - гипотеза по коду.
- Не проверял `DamageAttribution`, `WorldPatches.ApplyRuntimeRules` на режимных переходах вне прочитанного контекста, и ванильную семантику `Damage.GetValue` для `HitShieldPooled` (decompile не открывал).
- Не проверял MP 2 ПК, 300k/600k, старые реальные сейвы кроме кода миграций.

## Самопроверка

- reviewer (вложенный, та же модель `opencode-go/iceman-contributor-free`, session `ses_d383eb950ffeUqhw0LXlykibI8`): подтвердил F1/F2/F4; по F3 поправил арифметику (Limits=5, итого 30, совпадает с Tech_Combat) - отчёт исправлен, остаётся только stale AGENTS.

## Прочитано

- `specs/019-stage7/{breakdown.md,7.1-grid/audit.md,7.2-combat/audit.md,reports/INDEX.md}`
- `src/CosmoteerGlobalWar/{BoostPatches.cs,BoostManager.cs,GlobalWarSimModeManager.cs,GlobalWarModeManager.cs,GlobalWarState.cs,GlobalWarInit.cs,WarMapPatches.cs,CombatPatches.cs,CombatRuntime.cs,Radar/RadarRuntime.cs,Radar/RadarGui.cs,Strategy/MPStrategyInputV1.cs,ModEntry.cs}`
- `src/GlobalWar.Core/Radar/{RadarTypes.cs,RadarTuning.cs,RadarSystem.cs,WorldRadarSources.cs}`
- `docs/{Tech_Combat.md,Tech_Grid.md,Tech_Base.md}`, `AGENTS.md`
- Данные/проверки: `D:\steam\steamapps\common\Cosmoteer\Data\cosmoteer.rules` (StasisLiveRange/CellSize), `Select-String` по SightRadius/Radar и подсчёт PatchOne/report.Ok.
