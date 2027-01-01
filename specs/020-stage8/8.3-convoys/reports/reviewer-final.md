# Reviewer финальный: 8.3 конвои (база `a117426`, некоммиченные изменения)

- blocker 0, major 0, minor 3, nit 1.
- minor | `src/GlobalWar.Core/Convoys/ConvoyRoutes.cs:279` + `StrategySim.cs:512` — Q81 `RerouteOnDanger` вызывался и для конвоев, превращённых в пиратов по O-8; кэш угроз строится из их же пиратских флотов, поэтому пиратские станции/коридоры почти всегда «опасны» и рейсы массово отменяются. Фикс: ранний выход в `RerouteOnDanger` при `convoy.FactionId == StrategyFactions.Pirates`.
- minor | `src/GlobalWar.Core/Strategy/StrategySim.cs:40-65` — `ResetScratch()` очищал списки кэша угроз, но не сбрасывал `ThreatCacheTick`: при переиспользовании `StrategyTickContext` с тем же тиком `EnsureThreatCache` возвращался сразу, и Q81 видел пустой кэш. Фикс: `ThreatCacheTick = long.MinValue` + очистка списков в `ResetScratch`.
- minor | `tests/GlobalWar.Tests/Stage83Tests.cs:834-842` — тест клона не проверял глубокое копирование `Route` (непустой маршрут затирался пустым до `CloneForSave`). Фикс: маршрут `[ToStationId]` остаётся до клона, проверка независимости `clone.Convoys[0].Route` после `Clear()`.
- nit | `docs/Tech_Convoys.md:3` — `Stage83Tests (16)` -> `(17)`.
- Ложных нет. Блокеров/major нет; все minor/nit исправлены (0 отложено).
- Прочитано: требования/план 8.3, `breakdown.md:107-127`, все 5 файлов `Convoys/`, диффы 15 трекнутых файлов, `Stage83Tests.cs`, смежные участки `StrategySim`/`StrategyRuntime`/`WarState`/`StrategicAI`/`GlobalWarState`/`SimHarness/Program.cs`, `Tech_Convoys.md`, `audit.md`.
- Запущено ревьюером: `dotnet test -c Release` 680/680 зелёно; `SimHarness` 50 ч (`stateHash=97ba5a609a1c1e8c`, `DETERMINISM ok`, `invariants=0`, `minA=33/minB=32`, `robbed=16`, `cargoLost=5085.232`, 12/12 ресурсов); 10 ч сид 42 (`invariants=0`, `DETERMINISM ok`); `--records 1000`. Dev-хуков `G2Scenario`/`gw-scene`/`DEV77` в `src`/`tests` нет; `MaxPendingPairs=16`/`MaxPendingShips=300` не менялись. `build.ps1` и игровой стенд не запускал.
