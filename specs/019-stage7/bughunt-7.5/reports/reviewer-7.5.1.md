# Ревью 7.5.1 (hy4-flash)

Blocker/major не найдено.

- nit | `tests/GlobalWar.SimHarness/Program.cs:748` | `Validate` принимал `world`, но не использует его: из запланированных инвариантов пиратских рейдов проверены только `<=16` и `Kind=Pirate => faction=Pirates` | параметр убран, план/аудит приведены к фактическим проверкам (размещение — Stage75Tests/тесты респавна).

Проверено чтением и прогоном: `RealBattleTracker.Sync` (third-party/capitulation/sibling dedupe, winner из исходных сторон), `FleetCommandRules.HasOtherPendingPair` + канонические ключи в `TickContacts`/keep-цикле/`TickStationSieges`, `DestroyStation`/`MarkStationDestroyedSafe` (ранняя чистка S-пар), `StrategyRuntime` (`MoveCommand.Location` vs `FormationPosition` 100 м, fallback `fleet.Position`, `CancelAiBoostWithoutTarget`, `_runPassPendingScratch`, `TryGetLiveShipForUnit`), `StationLod` (`busyIds`, alive-catch, `OnRecordMutated`, `PrepareForSnapshot`, `finally _dematJob=null`), `GlobalWarState` (живые станции/ведущий ноль, v4), `WarState.ConvertToPirates`, `StrategyInitializer`/`PirateRespawnRules`, `SimHarness`, тесты и доки; `dotnet test --no-build` — 588/588 на момент ревью (после добавления 3 тестов — 591/591).
