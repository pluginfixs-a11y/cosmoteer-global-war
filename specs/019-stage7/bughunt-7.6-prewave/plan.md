# Багхант 7.6-prewave (15 агентов, база `b696ce8`): план фикса

Требования владельца (дословно): «Пусти багхант на тяжелые части мода и ядро, сам же делай 7.6. Находки багхантов проверяй и чини.» Отчёты: `reports/iceman-01..15-*.md` (15 агентов `opencode-go/iceman-contributor-free`, у каждого свой проверяющий reviewer на той же модели). Сводка: `reports/INDEX.md`. Всего 67 находок: 0 blocker, 15 major, 43 minor, 8 quickwin, 1 nit. Главная сессия сверила каждую major с исходником (ниже — `path:line` по рабочему дереву после 7.6). Правки идут после 7.6-коммита отдельным коммитом; 7.6-файлы (`StrategySim.cs`, `StrategyRuntime.cs`, `StationLod.cs`) уже изменены в 7.6, поэтому часть находок сверить заново.

## 1. Подтверждённые major (чиним все 13 оставшихся; 2 закрыты в 7.6)

1. **iceman-01/runtime: `StrategyRuntime.CommitMaterializeJob`** — мёртвый/мусорный корабль multi-frame job (`deadShip`, ~1917) удаляется и `continue` без `NotifyShipLost`; запись остаётся в юните не-bound/не-pinned, job успешен. Фикс: удалить `rec` из юнита и сообщить потерю (`StrategySim.NotifyShipLost(strategy, rec.Id, strategy.Tick, pos)`), корабль убрать из сима (как сейчас), лог. Тест: runtime-недоступен xUnit → проверка кодом/ревью.
2. **iceman-01/runtime: `FlushJobs` демат без try/catch** — уже закрыто в 7.6 (try/catch вокруг `AdvanceDematerializeJob` в `FlushJobs` и `Update`, `_dematJob=null` + `RecordDematerializeFailure`). Закрыто.
3. **iceman-02/runtime: конвой в pending-бою без команды при нерезолвящейся цели** (~964) — fleet-ветка уже имеет `IssueMoveForPinnedUnit` fallback, конвойная только `continue`. Фикс: для convoy в pending без цели — `IssueMoveForPinnedUnit` к живой паре (или Patrol-Move к центру пары), без `continue`-залипания.
4. **iceman-04/save: `GlobalWarState.MigrateV3ToV4` `RemoveNullProperties` по всему дереву** (768,779-796) — `null` в `position`/`health`/`id` удаляется → default проходит валидацию. Фикс: удалять null только у stage-6 полей: ключи `defense`, `destroyedAtTick`, `targetStationId`, `huntPlayer`, `lastOrderTick`, `controlA`, `controlB`, `fullControlTicks`, `ownerSinceTick` и любые null внутри объектов `strategy.factions`, `strategy.tuning`, `strategy.war`; null в остальных местах оставить → STJ бросит `InvalidDataException` (fail-closed). Тест: v3 JSON с `position: null` отвергается; существующие v3→v5 тесты зелёные.
5. **iceman-05/lod: `AsteroidFieldLod`** — чтение `ship.WorldCenter` (315, 358) без try/catch; `Sim.Ships.Remove` (331, 374, 969) без try/catch → тик LOD прерывается и `_lastTickSeconds` уже выставлен (LOD замирает). Фикс: обернуть чтение позиции и `Remove` в try/catch (как в world-reset/SpawnRock), при ошибке — лог и продолжение, запись из `_active` убирать в `finally`-логике (не оставлять слот занятым).
6. **iceman-06/combat: `CombatPatches` sun-heat** — в 30-км ray-loop корабль, уничтоженный в 750-м цикле того же тика, не проверяется на `ExistsInSim`/`IsDisposed`/`null` (128-149, 163-215, 245-279) → исключение в `SunFixedUpdatePrefix` отключает жар на тик (fail-closed); NaN/Inf геометрия (`shipCenter`/`shipRadius`/`distToCenter`/`rayEnd`) не проверяется (191-213); crew-kill loop (252-258) без per-ship guard. Фикс: `IsFinite` guard всех входов и результата, `ExistsInSim`/`IsDisposed` guard в ray-loop, per-ship try/catch вокруг обработки корабля (лог один раз, остальные корабли продолжают) и вокруг crew-loop.
7. **iceman-07/boost: `BoostManager` Active залипает при потере пригодности** (799-807, 294-359) — во время Active потеря двигателя/реактора делает `IsEligible=false`, toggle отклоняет, Tick не выходит → системы выключены навсегда. Фикс: в `Tick` для Active (и Charging?) при `!IsEligible` — `ForceCancelToIdle` (с сохранением текущего поведения отмены) с логом; тест Boost.
8. **iceman-08/radar: `RadarRuntime` ветка `no observer`** (1075) — не вызывает `ResetStepState` (stale `LastStepTime`/`SweepDegrees`), не чистит `_lockStates`/`_lockSeen` (ложный `released reason=lost`). Фикс: в no-observer ветке `_observer.ResetStepState()`, чистка `_lockStates/_lockSeen` (как в observer-switch) + `_lockStates.clear` в `ApplyConfigIfChanged` (minor).
9. **iceman-11/core: `StrategySim.TickContacts` grid-автобой без guard «флот уже в станционной pending-паре»** (738-795) — не-pinned флот в F:S осаде получает абстрактный бой/кулдаун 1800 и срывает осаду; reviewer также указал nearPlayer-ветку. Фикс: helper `FleetLockedByStationPair(pending, pairKey, unitKey)` — если флот уже в другой pending-паре со станцией, контактная ветка для этой пары делает `continue` (не создаёт новую pending, не идёт в автобой, не трогает pending). Тест.
10. **iceman-11/core: keep-block F:S пары не проверяет кулдаун флота** (963-971) — пара держится при `fleet.NextBattleTick > tick`. Фикс: в keep-блоке для не-breaking пары (`!HasPendingBreak(state, pair)`) с участием станции и флота — `if (tick < fleet.NextBattleTick) continue;` (breaking-пары не трогаем, иначе 120-тиковый кулдаун 7.6 оборвёт разрыв). Тест.
11. **iceman-13/world: `WorldGenerator.Validate`** (1018) — `!tunnelEnds.Add(A) || !tunnelEnds.Add(B)` short-circuit пропускает reuse BId. Фикс: оба `Add` до проверки. Тест.
12. **iceman-14/war: `WarState.ConvertToPirates`** (425-446) — ретаргет endpoint'ов конвоев применяется ко всем non-pinned конвоям и всегда на пиратскую станцию. Фикс: ретаргетить только конвои с `FactionId == Pirates` (после конвертации/уже пиратские); home флота ретаргетит и при отсутствующей записи (`!TryGetValue`); в `pinnedHomes` добавить From/To pinned-конвоев; сброс приказов/охоты (StrategicAI `!hostileToPlayer`, WarState winner-hunters, ConvertToPirates pinned loser fleets) не трогает юнит в pending-паре (`FleetCommandRules.IsUnitInPendingPair`). Тесты.
13. **iceman-15/harness: `SimHarness.Validate.PendingUnitExists`** — закрыто в 7.6 (S-ключи + livingStationIds + проверки меты `pendingGrace`/`pendingBreaks`). Закрыто.

## 2. Дешёвые minor/quickwin (в этот же коммит)

- iceman-04: `ValidateStrategy` отвергает `LastEventId < 0`; `StrategyProtocol.ValidateDelta` — `IsNullOrWhiteSpace`; тесты на оба.
- iceman-12: `StrategyRecords.CloneForSave` — null-guard `Factions.Reputation`; `MapDescription` — нейтральный `-1` не «Controlled by Neutral» (только контрол 0/1, иначе contested/neutral по классификации).
- iceman-01: сброс `_observerAnchorDeband = null` при неактивном дебаунсе; бамп `_liveRevision` при очистке битых `StateBytes`.
- iceman-02: `_commandTargets.Remove(key)` при preflight dead-mapping; guard `state.World == null` перед `ApplyRealBattleResolutions`.
- iceman-03 (StationLod): dispose старого `ShipAI` в `FinishStation`; `OnRecordMutated` + чистка failure-карт в ветках без binding/removed-but-threw; `now` читать до `try` в `AdvanceDematJob`.
- iceman-07: `TryStartAiBoost` — `BindDrag` при старте (без задержки эффекта); rewind — `ForceCancelToIdle`-эквивалент (shield restore + AiStarted) если безопасно.
- iceman-09: fallback прямоугольника обзора не хардкод `1920x1080` (если есть дешёвый источник размера); потребление клика панелью только при реальном действии.
- iceman-10: `FormatStrategyEvent()==""` не добавляет пустую строку в Summary; `FormatDescription` ловит любое исключение; закрытие карты/Esc при `GetWorld()==null`.
- iceman-11: station-loop в `TickContacts` — детерминированный обход станций по `Id`.
- iceman-15: `--report` пишется и при mismatch детерминизма; `prepare-test-profile.ps1` добавляет workshop `$yaml` в `TrustedMods`.
- iceman-06: `CombatRules` `BeamRangeT`/`LerpFullToOnePercent`/`SunHeatScale` — `IsFinite` вместо `IsNaN` (±Inf).

## 3. Отложено (в `audit.md` с причинами)

- iceman-05: `_destroyedRocks` не в сейве (дизайн-изменение схемы, 7.7+); giantPending резерв после сбоя спавна (низкая частота); `OnGameStarting` `_rules.Clear()` (косметика, маскируется reset).
- iceman-07: NaN mass/position flight assist (защита от битого физического тела, редко; отдельный проход 7.7 перф/стабильность), rewind shield-restore если окажется небезопасным.
- iceman-08: `RadarShipScanner` signature по `Parts.Count` (эвристика; TTL/повреждения ловят; 7.7).
- iceman-09: 1920x1080 fallback (если источник размера неочевиден).
- iceman-10: дубли строк `FactionNeutral`/`UnitKm` (значения en одинаковые, ru разное; тест паритета ожидает текущие счётчики — менять вместе с тестом отдельно).
- iceman-12: зазор пиратских флотов при init (редкий кейс, влияет на старт мира — менять хэш/раскладку отдельно), unused `PickForRole`, nit `KindSuffix`.
- iceman-14: NaN `TerritoryState.Initialize` (защита от порчи сейва, отдельно).
- iceman-06: `ClampCoveragePostfix` x4 для всех оружий (задокументировано в `Tech_Combat.md:143`, решение по whitelist — 7.7/решение владельца); fallback origin (задокументировано).

## 4. Шаги и проверка

1. Правки Core/мод по §1–2 (файлы: `StrategyRuntime.cs`, `GlobalWarState.cs`, `CombatPatches.cs`, `CombatRules.cs`, `AsteroidFieldLod.cs`, `BoostManager.cs`, `RadarRuntime.cs`, `RadarGui.cs`, `WarMapGui.cs`, `StrategySim.cs`, `WorldGenerator.cs`, `MapDescription.cs`, `WarState.cs`, `StrategicAI.cs`, `StationLod.cs`, `StrategyRecords.cs`, `StrategyProtocol.cs`, `SimHarness/Program.cs`, `scripts/prepare-test-profile.ps1`).
2. Тесты: новые кейсы в `tests/GlobalWar.Tests/` (v3 position null; LastEventId<0; ValidateDelta whitespace; tunnel endpoint reuse; station-pair lock/cooldown; WarState конвои/пинned endpoints; Boost Active ineligible cancel; Radar no-observer reset; CombatRules Inf; MapDescription neutral; CloneForSave null reputation).
3. `pwsh scripts\build.ps1` (тесты + 3 гейта SimHarness), 50 ч `SimHarness --determinism` (сверить, что хэш не изменился или объяснить: изменения WarState/StrategySim контактов могут поменять 50 ч — зафиксировать новый).
4. `reports/INDEX.md` + `audit.md` (триаж всех 67 строк: confirmed/fixed/deferred/false, счётчики), `AGENTS.md` (строка о багханте), `docs/Tech_*.md` при изменении поведения (War/Territory, Sim, Combat, Radar, Boost, World).
5. Ворота: Goldfish плана (1 линза, `hy4-flash`) до кода; `reviewer` (`hy4-flash`) после кода; коммит отдельно от 7.6.

## 5. Риски

- Изменения в `StrategySim`/`WarState`/`StrategyInitializer` могут сдвинуть 50 ч-хэш; если хэш меняется — перепроверить `invariants=0`, `DETERMINISM ok`, объяснить в отчёте.
- `WarState`/`StrategicAI` pending-guard использует `FleetCommandRules.IsUnitInPendingPair` из Core.Strategy — проверить доступность из `Core.War`/`Core.AI` (namespace GlobalWar.Core.Strategy уже используется).
- `CombatPatches` — Harmony-патчи, число замен `PATCHES applied=30 failed=0` не растёт.

**Статус (31.12.2026):** выполнено в одном коммите с 7.6 (ханки 7.6-файлов не разделяются): все 13 major §1 и 2 закрытия 7.6 подтверждены, §2 дешёвые minor внесены (кроме отложенных в audit), 617/617 тестов, uild.ps1 зелёный, 50 ч D:\Temp\gw_sim_50h_76b.json stateHash=39921e73e217bc60 DETERMINISM ok invariants=0, смоук D:\Temp\gw76_smoke_final_b.log, финальные DLL и установка — udit.md. Goldfish плана: 0 blocker, 2 major + 5 minor + 1 nit — учтены. Триаж 67 находок: eports/INDEX.md (45 fixed / 21 deferred / 1 false).