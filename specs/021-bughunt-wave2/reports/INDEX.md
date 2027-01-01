# Багхант волна 2 (итерация 036, 01.01.2027) — сводка отчётов

Волна ~23 агента (`iceman-contributor-free` / `beam-contributor`), проверка каждой находки по исходнику — в `plan.md`.
Статус: закрыта 01.01.2027 (13 из 23 отчётов пришло; 10 помечены «не пришёл»).

| # | Отчёт | Область | Blocker | Major | Minor/QW | Триаж |
|---|---|---|---|---|---|---|
| M1 | `iceman-m1-money-runtime-sync.md` | деньги: runtime sync | 1 | 1 | 2 | blocker подтверждён (источник); major = та же причина |
| M2 | `iceman-m2-money-company.md` | деньги: компания | 0 | 2 | 1 | отложено: покупка груза компанией замысел 8.4, UnloadCompanyCargo non-Main замысел, CompanyAutoTick = SimHarness |
| M3 | `iceman-m3-money-economy.md` | деньги: экономика | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| M4 | `iceman-m4-money-mod.md` | деньги: мод-системы | 0 | 2 | 2 | подтверждает M1; прямых других записей `Money` нет |
| M5 | `iceman-m5-money-save.md` | деньги: сейв/регрессия | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| P1 | `iceman-p1-perf-mod-frame.md` | перф: кадр мода | 0 | 2 | 5 | 2 major подтверждены (`SyncRegistry` :3339-3340, :3372; `WorldPerfProbe.Tick` :220-248) |
| P2 | `iceman-p2-perf-harmony.md` | перф: Harmony-патчи | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| P3 | `iceman-p3-perf-core-tick.md` | перф: тик Core | 0 | 3 | 7 | частично подтверждён (`StrategySim.cs:166` словарь на тик, `:1673` `OrderBy` каждый тик) | ; починено: scratch индексы/списки Tick, in-place sort PendingPairs; отложено: остальные minor (SortedDictionary, ConvoyRoutes, TickAlerts)
| P4 | `iceman-p4-perf-save-materialize.md` | перф: сейв/материализация | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| P5 | `iceman-p5-perf-patches.md` | перф: Harmony-патчи (hot paths) | 0 | 1 | 6 | major опровергнут: `Thruster.ApplyForce(out Vector2)` (`Thruster.cs:321`), ноль до ветки Recovery = лишняя запись; minor/qw живые |
| P6 | `iceman-p6-perf-gui-render.md` | перф: GUI-рендер | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| P7 | `iceman-p7-perf-world-render.md` | перф: мир/рендер | 0 | 3 | 4 | частично подтверждён (`AsteroidFieldLod.cs:369` скан каждые 0.25 с) | ; починено: gating HasPendingGiantCandidate; отложено: скан камней и TunnelManager.Tick
| P8 | `iceman-p8-perf-logging-io.md` | перф: логи/IO | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| B1 | `iceman-b1-save-v6.md` | баги: сейв v6/миграции | 0 | 2 | 2 | major-a (v6 без `company`) отклонён: `StrategyState.Company` инициализируется `new CompanyState()` (Money=0), закреплено `Stage84Tests.SchemaV6_OldSaveWithoutCompany...`; major-b подтверждён и починён (T12 чистит `Company.Money`, тесты) |
| B2 | `iceman-b2-bugs-company-mp.md` | баги: команды компании/MP | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| B3 | `iceman-b9-radar-boost-combat.md` | баги: радар/буст/бой | 1 | 1 | 3 | blocker (буст-сейв) опровергнут: `PrepareSaveAsync:779` зовёт `PrepareBoostSnapshotsForSave:878-908` (отменяет буст на всех живых кораблях SP); major `MPBoostInput` guard и quickwin `BoostTimers.Toggle` подтверждены и починены; minor (sun heat `_shipEffects`, radar MP-сброс) отложены |
| B4 | `iceman-b7-ai-lifecycle.md` | баги: ИИ/жизненный цикл/события | 0 | 2 | 3 | починено: `WarState.cs:392-401` pinned hunter/`ConvoyResponseUntilTick` при капитуляции (major-1) + хвост победителя; отложено: `RealBattleTracker.cs:207-219` `RecordLoss` multi-pair (major-2) |
| B5 | `iceman-b5-stations-tunnels.md` | баги: станции/туннели | 0 | 2 | 2 | починено: `StationLod.cs:233` over-budget сбрасывает `IsMaterialized` (major-1); отложено: `:308` NaN HP (ValidateState запрещает NaN, нормализация :384-391 намеренная) и minor |
| B6 | `iceman-b6-bugs-economy-core.md` | баги: экономика/станции Core | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| B7 | `iceman-b3-convoys.md` | баги: конвои | 0 | 4 | 2 | подтверждено чтением: `ConvoyRoutes.cs:230` берёт threatened-пул при пустом safe; `:238-248` исключение aborted не работает при одном кандидате; починено: safe/threatened и aborted-цикл; `route=null` при безопасном пункте = прежний direct-flight fallback (не баг, Stage82/Q81); отложено: refund после грабежа (`StrategySim:881-916`), company-конвой без транспорта в вечном Loading |
| B8 | `iceman-b8-bugs-deferred-seams.md` | баги: отложенные швы | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| B9 | `iceman-b9-bugs-gui-config-strings.md` | баги: GUI/конфиг/строки | — | — | — | не пришёл к 14:06 (сессия запущена, отчёта нет) |
| b10 | `iceman-b10-comms-button.md` | кнопка связи со станциями | 1 | 1 | 1 | подтверждено: в Global War нет comms конструктивно (`GlobalWarSimModeManager.cs:10-58` только `SimModeManager`; `CreateModeSpecificGui` :351-355 без `CommsToolbox`); ванильный `CommsToolbox` кастит к `CareerSimModeManager` (`CommsToolbox.cs:326-327`) и `CareerGameModeManager` — нужен свой comms-слой |
| W8.8 | старый багхантер `ses_d2f3f08c5ffegQOGdTzfhX4DzE` | GUI/конфиг/скрипты/доки | — | — | — | отчёта нет к 14:17 |

## Ключевые подтверждённые находки (сверено с исходником)
- **Утечка денег (blocker)**: `StrategyRuntime.ApplyPlayerMoneyFromEconomy` (`src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:184-257`, вызов :639-640) применяет к `PlayerState.Money` дельты всей CoalitionA (NPC верфь `EconomyCycle.TryOrderShips:120-127`, NPC-конвои `ConvoyCycle.TryOrderConvoys:109`, NPC-трейд `StrategySim.cs:1111,1126`). Подтверждено M1, M4 и чтением.
- **Перф кадр мода**: `StrategyRuntime.SyncRegistry` (`:3339-3340`, `:3372`) аллоцирует 2 замыкания + `List` каждый кадр без боёв; `WorldPerfProbe.Tick` (`WorldPerfProbe.cs:220-248`) читает `Sim.IsPaused/ClockScale/Ships/Doodads` каждый кадр при `Probes.Count==0`.
- **Перф тик Core**: `StrategySim` словарь на тик (`:166`), `OrderBy` каждый тик (`:1673`) — частично, полный список в отчёте P3.
- **Перф мир**: `AsteroidFieldLod` безусловный `HasPendingGiantCandidate` каждые 0.25 с (`:369`) — частично, полный список в P7.
