# Ревью 7.5 (hy4-flash)

Прочитаны 27 изменённых/новых файлов, `requirements.md`, `audit.md`, декомпиль `ShipAI`/`AttackCommand`/`CommandManager`/`Ship.IsWithinRadarOfTeam`, `FactionModel`; `git diff` против `6a4b4be`.

- major | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1032-1066` | В pending-паре цель вне радара команды даёт `attackValid=false`, и `IssueMoveCommand` отправляет корабль к стратегической точке (`PatrolCenter`/дом), а не к живой цели; при patrolling/retreat/move флот уходит от врага, `cacheKey` не меняется, бой не начинается и пара рвётся на 30 км | в обоих fallback-ветках подставлять `targetShip.WorldCenter` вместо `target`.
- minor | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1078` | `HasHostileNearby` (полный перебор `Sim.Ships` на каждый корабль) вызывается без условия даже для конвоев, `inCombat` и режимов без буста | `bool hostileNearby = modeAllowsBoost && !inCombat && HasHostileNearby(...)`.
- minor | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:209,222-230` | `AdoptExisting` меняет `record.Health`/`Position` без `OnRecordMutated` | вызывать `OnRecordMutated?.Invoke()` при присваивании.
- minor | `src/GlobalWar.Core/Strategy/StrategySim.cs:1031-1036` + `RealBattleTracker.cs:113-117` | `CaptureStationByShip` сбрасывает `Health=1` и удаляет `S<id>` до чтения урона трекером; при захвате без потерь кораблей `damaged=false` и бой молча отбрасывается | фиксировать захват как исход боя в трекере (смена владельца станции -> `captured`, победитель - захвативший флот).
- minor | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:956-960` | Fail-closed ветка гибели станции не сбрасывает `IsMaterialized` | добавить `record.IsMaterialized = false;`.
- minor | `src/GlobalWar.Core/Strategy/PirateRespawnRules.cs:59-76` | Респавн от одной базы всегда берёт ближайшее поле и первую свободную точку кольца -> несколько флотов стакаются | детерминированный сдвиг точки по `NextFleetId`.

Все 1 major и 5 minor исправлены; добавлены тесты `CaptureStationByShip_ThenRealBattleResolvesWithOriginalFactions` и `PirateRespawnRules_RepeatedRespawnsFromSameBase_DoNotStack`.
