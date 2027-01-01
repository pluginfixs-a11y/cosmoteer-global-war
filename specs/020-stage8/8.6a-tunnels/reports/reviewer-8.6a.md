# Review 8.6a (Tunnels spike) — reviewer-8.6a

Итог: 0 blocker / 0 major / 2 minor / 3 nit. Инварианты (Enabled=false без эффекта, MP fail-closed, O(1) и без исключений в `DragLossFactor`, Recovery=0, combine max(boost, tunnel), ownership/destruction, CWT+Reset/rewind, config v3/миграция v2->v3, схема v6 и число патчей) в целом соблюдены.

## Находки

- **minor** `src/CosmoteerGlobalWar/TunnelManager.cs:179-187` — Skip-ветки (`IsDisposed`, `!ExistsInSim`, `IsJunk`, `IsAsteroid`, `body == null`) делают `continue`, не сбрасывая `Factors` и `ShipTunnelState.Inside`. Реальный путь: корабль, разбитый в обломки (`IsJunk`) прямо в коридоре, остаётся в `sim.Ships` с `BoostDragSolver`; кэш остаётся `Active=true`, поэтому обломки продолжают получать tunnel drag `1/scale^3` (и `SuppressAutoCancel=true` при застрявшем Active-бусте) сколь угодно долго. Фикс: перед `continue` обнулять `cache.Scale=1f; cache.Active=false;` и `state.Inside=false; state.TunnelId=-1;` (с `LogExit`, если был вход).
- **minor** `src/CosmoteerGlobalWar/TunnelManager.cs:56` — При live-отключении `Configure` вызывает `ResetStates(logExit: true, reason:"disabled", now: 0.0, tick: 0)`: в лог падают `TUNNEL exit ... exitTick=0 simSec=0` при ненулевом игровом времени, хотя инвариант требует при `Enabled=false` только строку конфига. Фикс: `ResetStates(logExit: false, ...)` (или передавать реальные `sim.LogicalTime.Seconds`/`sim.Tick`).
- **nit** `src/CosmoteerGlobalWar/TunnelManager.cs:206-217,272-277` — `LogExit` вызывается до сброса `state.Inside`/`TunnelId`; при исключении в `ModEntry.Log` внешний catch оставляет `Inside=true`, и подавление авто-торможения зависает вне коридора. Фикс: сбрасывать поля до `LogExit`, сохранив старые значения в локальные переменные для лога.
- **nit** `src/CosmoteerGlobalWar/TunnelManager.cs:239` — `pos.X.ToString("0")` / `pos.Y.ToString("0")` без `CultureInfo.InvariantCulture` (в соседних полях он есть): в локалях с разделителем «,» формат строки `TUNNEL enter` плавает. Фикс: добавить `CultureInfo.InvariantCulture`.
- **nit** `docs/Tech_Tunnels.md:33` и `docs/Tech_Base.md:59` — упоминается `TunnelManager.DragLossFactor`; реальный метод `BoostManager.DragLossFactor` (`src/CosmoteerGlobalWar/BoostManager.cs:239`). Фикс: поправить имя в доках.

## Чего нет в тестах

`Stage86Tests.cs` покрывает только game-free Core (`TunnelRules`, конфиг v3/миграцию); тестовый проект не ссылается на игровые DLL, поэтому не покрыты：`TunnelManager.Tick` (вход/выход/смена коридора/деактивация/откат/MP/Reset), `BoostManager.DragLossFactor` в связке с `BoostDragSolver` и `SuppressAutoCancel`, перевязка drag-солвера при пересоздании тела, Career/Creative snapshot. Отдельно не тестируются: `TunnelsConfig.TelemetryIntervalSeconds > 3600` и `+Infinity`, дубликат записи станции для конца B в `IsTunnelActive`, миграция v1 с уже заданной секцией `Tunnels`.

## Проверки, реально запускавшиеся

- `dotnet test tests/GlobalWar.Tests/GlobalWar.Tests.csproj -c Release --artifacts-path D:\Temp\gw86-review-artifacts` (вне рабочего дерева): 43/43 по фильтру `Stage86Tests|GlobalWarConfigTests|BoostMathTests`. Полный прогон из этого каталога дал 717/736, 19 падений вызваны поиском repo root от каталога сборки (`Repo root with mod/strings not found`), а не кодом; `build.ps1` (736/736) не запускался, требует запуска в штатном окружении.
- `dotnet build src/CosmoteerGlobalWar/CosmoteerGlobalWar.csproj -c Release --artifacts-path D:\Temp\gw86-review-artifacts`: 0 ошибок (предупреждения CA1416/CS860x, в том числе в неизменённых частях).
- Прочитаны целиком: `TunnelRules.cs`, `TunnelManager.cs`, `BoostConfig.cs`, `BoostManager.cs`, `BoostPatches.cs`, `ModEntry.cs` (95–179), `GlobalWarModeManager.cs` (диф + контекст 294/524), `StrategyRuntime.cs` (3290–3445, 1490–1549), `Stage86Tests.cs`, `GlobalWarConfigTests.cs`/`BoostMathTests.cs` (диф), `BoostMath.cs` (1–209, 330–370), `WorldGenerator.cs` (350–389, 482–514), `StrategyInitializer.cs` (45–89), `FactionModel.cs`, `plan.md`, `audit.md`, `docs/Tech_Tunnels.md`, `docs/Tech_Base.md` (диф).
