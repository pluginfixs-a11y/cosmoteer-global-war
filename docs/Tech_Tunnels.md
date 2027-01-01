# Tech_Tunnels: туннели (8.6a spike, решение B+C 01.01.2027 и 8.6b реализация)

Дата: 01.01.2027. Код: `src/GlobalWar.Core/Tunnels/TunnelRules.cs`, `TunnelSim.cs`, `src/CosmoteerGlobalWar/TunnelManager.cs`, `Strategy/StrategyRuntime.cs` (маршрут и waypoint), `BoostManager.cs`, `BoostPatches.cs`, `BoostConfig.cs` (конфиг v5), `GlobalWarState.cs` (валидация/нормализация), `StrategySim.cs`/`StrategyRecords.cs`/`StrategyInitializer.cs`/`StrategyTuning.cs` (Core-модель). Отчёты: `specs/020-stage8/8.6a-tunnels/audit.md` (§9 - решение владельца B+C и вердикт GO), `specs/020-stage8/8.6b-tunnels/audit.md`.

## 1. Запрос владельца (Q22/Q123)

- Q22: «туннели быстрого перемещения, строятся 2 дорогие постройки и между ними корабли ускоряются в десятки раз. туннели дорогие и имеют стратегическое значение».
- Q123: гипердвигатель (`FtlDriveRules`/`FtlManager`/`Ftl*Command`) не перерабатывается.
- Решение владельца 01.01.2027 (через смотрителя) по 8.6a: вариант **B+C**: boost x10 снизить до x7; поднять кап/масштаб туннеля и/или разрешить суммирование с супер-двигателями; перемерить на каноническом сейве; при «tunnel x10 не хуже boost x7» - go и 8.6b.

## 2. Ванильные факты (0.30.5a, декомпил/данные)

- `ShipPhysics`: `IsBullet=true`, `CCDThresholdVelocity=22.5*UniformScale`, `base_ship.rules`: `LinearDrag { Exponential, Coefficient=7.111111e-5, Exponent=3, MinDampingCoefficient=40% }`; `MaxAbsLinearVelocity=Infinity` (мод `Limits`), жёсткий предел перемещения `Settings.MaxTranslation=200` ед/шаг (30 Гц = 6000 ед/с).
- `ExponentialLinearDragSolver`: доля сохранения скорости за шаг `kept = min(1/sqrt(1 + 2*a*v^2*dt), 1 - MinDamping*dt)`; `BoostDragSolver` масштабирует потерю (delta) на drag-фактор. Из-за floor/нелинейности терминальная скорость под множителем не строго пропорциональна множителю (замеры ниже).
- Автопилот `MoveCommand`: `Command.GetDesiredLinearSRA` вычитает `CalculateDecelerationDistance`; при низком drag тормозной путь огромен и автопилот режет скорость задолго до цели (замер 15 км -> 476-494 м/с; фикс 8.6b: `boost.Command.DecelDistance`, только внутри активного коридора и при цели > 5 км, только для линейного вызова).
- CCD включается при относительной скорости >= `22.5*UniformScale`; при 1300-3000 м/с шаг 44-100 м/тик и тонкие тела - фактор риска (столкновение с препятствием в `.test-run` не проверялось).
- `Command.CalculateDecelerationDistance` (private, 8 аргументов, `IScalarDragSolver`) вызывается и из `GetDesiredRotationalSRA` (угловая ось); патч 8.6b (`boost.Command.DecelDistance`, приоритет 500) подавляет только линейный вызов через флаг `boost.Command.LinearSRA` (`Command.GetDesiredLinearSRA`, prefix/postfix).

## 3. Конфиг v5 (`GlobalWarConfig.Tunnels`)

- `Enabled=true` (8.6b production; в 8.6a spike было false, миграция v4 -> v5 включает), `SpeedMultiplier=10` (`[1, 20]`, пресеты x5/x10/x20), `CorridorRadiusMeters=2000` (`[100, 50000]`), `TelemetryIntervalSeconds=1.0` (`(0, 3600]`), `GateUpkeepSuppliesPerHour=2.0` (`[0, 1000]`; половина с каждых ворот раз в час), `ActivationCooldownSeconds=30` (`[0, 3600]`; тиков = секунды*30), `MaxActiveTunnels=3` (`[0, 4]`; 0 = выкл).
- `BoostTuning`: `BaseMultiplier=5`, `BonusPerSuperEngine=0.4`, `MaxMultiplier=7` (5 super_engine на малом корабле = x7). Миграция v<4: старые дефолты `(10, 1.0)` -> `(7, 0.4)` только при `BaseMultiplier <= 7` (кастомный Base > 7 не ломается); явные кастомные значения сохраняются. Миграция v<5: `Tunnels.Enabled` false -> true (явный `false` в v5 сохраняется). `CurrentConfigVersion=5`.
- `ModEntry`/`ApplyLiveConfig` прокидывают `TunnelManager.Configure(config)`; `GlobalWarModeManager.Update` перед `_strategy.Update` зовёт `TunnelManager.ApplyToStrategy(State?.Strategy)` -> `TunnelSim.ApplyConfig` пишет upkeep/cooldown/limit в `StrategyTuning` (при `Enabled=false` maxActive=0).

## 4. Core-модель (8.6b, схема v6 additive)

- `TunnelRecord` (`StrategyRecords.cs`): `Id`, `Active`, `OwnerFactionId` (-1 неактивен), `LastUpkeepTick`, `InactiveSinceTick`, `UpkeepPaidCount`; `StrategyState.Tunnels` (`[JsonIgnore(WhenWritingDefault)]`, null у старых сейвов до `NormalizeStage8` или backfill в `GlobalWarState.Deserialize` для v6-сейва без списка).
- `StrategyTuning` (+3 поля, v6 additive): `TunnelUpkeepSuppliesPerHour=2`, `TunnelActivationCooldownTicks=900`, `TunnelMaxActiveTunnels=3`; `GlobalWarState.ValidateTuning` и `NormalizeStage8` проверяют/чинят значения, `ValidateStrategy` проверяет список `Tunnels` (id из `world.TunnelCandidates`, сортировка, уникальность, владелец, неотрицательные тики), `CloneForSave` копирует.
- `TunnelSim.Tick(state, world, tuning, tick)` вызывается в `StrategySim.Tick` после `TickStations`: активен только при живых вратах одной не-нейтральной/не-пиратской фракции, в пределах `MaxActiveTunnels`, после `ActivationCooldownTicks` с деактивации. Активный туннель раз в час (`TicksPerHour=108000`) списывает `UpkeepSuppliesPerHour/2` supplies с каждых ворот; неоплата/разрушение/захват/смена владельца/лимит деактивируют с событием `TunnelDeactivated` (reason=unpaid|gate|owner|limit) и стартом кулдауна; активация - событие `TunnelActivated`. `StrategyEventKind.TunnelActivated=18`, `TunnelDeactivated=19`, строки `EventTunnelActivated`/`EventTunnelDeactivated` в ru/en.
- `TunnelSim.InitializeFromStations` (инициализатор новой кампании и `NormalizeStage8`) выставляет начальные `Active` по текущим станциям без событий; `TunnelRules.IsTunnelActive` при наличии `state.Tunnels` требует `record.Active` (у легаси-фикстур без списка - прежняя проверка по станциям).
- Владение/разрушение/ремонт: станции-врата живут обычным циклом станций (`DestroyedAtTick`, `StationRebuildTicks=3 ч`, захват); при разрушении/захвате туннель гаснет, после восстановления/захвата обоих концов и кулдауна включается снова.

## 5. Движение, туннель и супер-двигатели

- `TunnelRules.EffectiveDragLoss(boostTarget, tunnelScale, superEngineFactor, inActiveTunnel)`: вне туннеля `1/max(0.01, boostTarget)^3`; внутри `1/max(boostTarget, clamp(scale,1,20) * clamp(superFactor,1,3))^3`; Recovery (drag 0) обрабатывает `BoostManager.DragLossFactor` до этого. `SuperEngineSpeedFactor = cbrt((normalForce + superForce)/normalForce)` по сумме `Thruster.Force` (обычные и `globalwar.super_engine`), 1 если нет супер-двигателей/обычной тяги; считается при входе в коридор и обновляется раз в 2 с в коридоре (`TunnelManager.ComputeSuperEngineFactor`, чтобы гибель/добавка двигателей не замораживала множитель), кэш `TunnelFactorCache.SuperFactor` читается в физике O(1).
- Почему не физическая активация супер-двигателей в туннеле: с включёнными щитами батарея садится за ~1 с (замер 610 -> 322 м/с, `gw86b_run1.log`); суммирование вынесено в drag-фактор. `BoostTimers`/`Thruster` Min/MaxActivation не менялись (супер-двигатели активны только в Charging/Active буста).
- `TunnelManager.Tick` в `BoostPatches.SimTickPostfix` до `BoostManager.Tick`; `TunnelManager.AlignTick` после `BoostManager.Tick` (без новых целей): внутри активного коридора проекция скорости на ось A-B (скорость сохраняется, боковой снос убирается; Recovery пропускается). Это лечит выход малого корабля из капсулы на x10 (замер 8.6b: haywire x10 прошёл 87.4 с, endLat 187 м, hits=0).
- `boost.Command.DecelDistance` + `boost.Command.LinearSRA` (Harmony-патчи 31/32, приоритет 500, всего `PATCHES applied=32 failed=0`): внутри активного коридора при `MoveCommand.Location` дальше 5 км линейный `CalculateDecelerationDistance` возвращает 0 (автопилот не тормозит заранее); угловой вызов из `GetDesiredRotationalSRA` не подавляется (флаг `boost.Command.LinearSRA` ставится prefix и снимается postfix на `GetDesiredLinearSRA`, сбрасывается в конце `SimTickPostfix`); вне коридора/близкой цели поведение ванильное. Порядок патчей: Save 750 -> Limits 700 -> Boost tick/GUI/Map 600 -> MP 590/580 -> Boost systems 500 (включая DecelDistance/LinearSRA).
- `BoostManager.DragLossFactor`: Recovery 0; в коридоре `EffectiveDragLoss(boostTarget, scale, superFactor, true)`; вне - бустовый фактор; `BindDragForTunnel`, перевязка при пересоздании тела, `SuppressAutoCancel` в коридоре, `PrepareAllForSnapshot` для Career/Creative save.
- MP: туннели принудительно выключены (`NetManager.IsMultiplayer` -> `_mpBlocked`, кэш/состояние чистятся); конфиг `Tunnels` в MP не синхронизирован, подпись конфига/реальный кооп 2 ПК - этап 13, не проверялось. `TunnelManager.Reset()` на `OnGameStarting`/`Dispose` сбрасывает `_mpBlocked`/кэш/состояние; `ResetStates` чинит состояние каждого корабля в try/finally; `ClearShip` при пропуске корабля в `Tick`.

## 6. Маршрутизация (NPC и игрок)

- `TunnelRules.FindRoute(world, state, from, to, speedMultiplier, minSavingMeters=1000)`: по активным парам выбирает направление A->B или B->A, минимизирующее `dist(from, entry) + len/speedMultiplier + dist(exit, to)`; маршрут только если экономит >= 1000 м; fail-closed без state/активных пар/NaN.
- `TunnelRules.TryNextWaypoint(world, route, pos, radius, insideCorridor)`: снаружи ведёт к точке входа `entry + dir*1500 м` (внутри капсулы), внутри - к точке `exit + dir*30000 м` (далеко за выходом, чтобы автопилот не тормозил; подрезается в диск 0.9R); корабль, выбитый боком из коридора за плоскость входа, ведётся вперёд по оси (не назад к входу); после выхода (за плоскостью exit) маршрут завершён -> конечная цель. Направление в коридоре: `TunnelRules.ResolveDirectionSign(prevDir, velocity, pos, a, b)` - нулевая скорость (Recovery/удар) сохраняет прошлый знак, первый нулевой замер берёт ближние врата.
- `StrategyRuntime.IssueMoveForPinnedUnit` (NPC флоты/конвои, материализованные): для не-атаки зовёт `TryTunnelWaypoint`; при маршруте команда `MoveCommand` идёт на waypoint без формационного разброса (все корабли в капсуле), сверка текущей команды и перевыпуск учитывают waypoint/коридор; при атаке/вне маршрута поведение прежнее. `IssueMoveCommand(..., rawPoint)` - точечная цель.
- `MapOrder.TryResolveTarget` для `MapHitKind.Tunnel` возвращает дальний конец от `HomeSpawn` (направленный заказ через туннель); игрок летит к дальним вратам, проходя коридор (при цели-точке автопилот тормозит у цели; при дальнем заказе - DecelDistance помогает).
- ИИ pathfinder (`SimNebulasManager.FindShortestPath`) туннелей не знает: маршрут через туннель применяется на уровне команд материализованным юнитам, абстрактные флоты/конвои в `StrategySim` туннель как ускоритель не используют.

## 7. Замеры `.test-run` (канонический сейв Observer, seed 141296857001809201, пара id=2, коридор 184 697 м, R=2000, цель 80 км за B, `ClockScale=8`)

8.6a/решение B+C (`D:\Temp\gw86b_run2.log`, dev-хук удалён из финальной сборки):

| режим | корабль | drag | crossSec, с | maxSpeed, м/с | maxStep | hits/hpLoss | endLat, м |
|---|---|---|---|---|---|---|---|
| tunnel x5 | boost_probe | 0.003973 | 444.167 | 433.8 | 18.8 | 0/0 | 184 |
| tunnel x10 | boost_probe | 0.000627 | 203.933 | 1282.5 | 52.9 | 0/0 | 487 |
| tunnel x20 | boost_probe | 0.000062 | 178.633 | 1594.8 | 65.2 | 0/0 | 84 |
| boost x7 | boost_probe | 0.002915 | 292.333 | 1003.5 | 43.9 | 0/0 | 31 |
| normal (8.6a) | haywire | 1 | 1757.0 | 105.2 | 4.6 | 0/0 | 444 |

8.6b (после `AlignTick` и `boost.Command.DecelDistance`, `D:\Temp\gw86b_run3.log`): tunnel x10 haywire 87.433 с (max 3007.7 м/с, maxStep 113.9, endLat 187, hits=0), tunnel x10 probe 201.633 с (1313.8 м/с, maxStep 53.2, endLat 21, hits=0), tunnel x20 probe 163.1 с (2144.3 м/с, maxStep 85.8, endLat 86, hits=0).

- B+C: tunnel x10 (203.9 с) быстрее boost x7 (292.3 с) на 30%, tunnel x20 (178.6 с) на 39%; монотонность x5 -> x10 -> x20 соблюдена; 0 NaN/исключений, hits=0, hpLoss=0, maxStep <= 65.2 < 200.
- 8.6b выравнивание убрало боковой снос на x10 (haywire x10 ранее fail lateral на 23 км, теперь прошёл до B с endLat 187 м); подавление торможения подняло скорость малого корабля в коридоре (3007.7 против 1848.4 м/с без патча).

## 8. Риски, ограничения и что не проверено

- MP: реальный кооп 2 ПК не проверялся (этап 13); в MP туннели выключены fail-closed; подписи конфига `Tunnels` в сетевом пакете пока нет.
- CCD/столкновения на 1300-3000 м/с: в прогонах путь чист (`hits=0`, `hpLoss=0`), отдельное столкновение с препятствием/станцией на высокой скорости не проверялось; тонкие тела и шаг 100+ м/тик - риск, `MaxTranslation=200` не достигнут.
- NPC-маршрутизация через туннель проверена юнит-тестами (`FindRoute`/`TryNextWaypoint`) и логикой `StrategyRuntime`; отдельный `.test-run` прогон материализованного NPC-флота по waypoint-маршруту не снят (в 8.6a NPC физически ускорялись в активном туннеле: 446-493 м/с).
- Абстрактные флоты/конвои `StrategySim` не используют туннель в качестве ускорителя (ускорение только физических кораблей в коридоре); экономия upkeep/кулдаун/лимит - в Core `TunnelSim`, 50 ч `SimHarness` `e5f326ad85d2080a` (`DETERMINISM ok`, `invariants=0`, events +8 `TunnelActivated/Deactivated`).
- Автопилот: при близкой цели (<5 км внутри коридора) DecelDistance не подавляется (обычное торможение); Recovery буста идёт абсолютной кривой и не ускоряется туннелем; boost внутри коридора использует `max(boostTarget, tunnelScale * superFactor)`.
- G2 sustained: отдельный перемер осознанно не проводился - новых объектов/эффектов в сценах 7.7 нет (буст/туннели сцены не используют, меняются только дефолты и чистые формулы), но при `Enabled=true` в кадровом пути появился per-tick перебор кораблей и пар (`TunnelManager.Tick`, `AlignTick`); см. `docs/Tech_Perf.md` §7.7.1.
- План-Goldfish для 8.6b не запускался (реализация по прямому решению владельца и breakdown 8.6b); код-ревью `reviewer` (`reports/reviewer-8.6b.md`) и drift-check (`reports/goldfish-drift.md`) `hy4-flash` - в `specs/020-stage8/8.6b-tunnels/reports/`.

## 9. 8.8 (итерация 035, 01.01.2027): фиксы и закрытие этапа

- **`TunnelManager` (багхант 8.8):** `_hasAnyState`/`_anyInside` - «есть состояние внутри коридора»; `_hasAnyState = false` во всех ветках выхода (disabled, mp, не-GM, нет коридоров, no-op при scale <= 1.0001 с `ResetStates(logExit:true, "inactive", ...)`, ранний возврат), в конце `Tick` `_hasAnyState = anyInside` (F2; ранее latch лип после выхода из no-op и подавлял авто-отмену буста). `GlobalWarStateRules` backfill туннелей при `Tunnels == null || Tunnels.Count == 0` (F9: активация при загрузке пустого списка, идемпотентно).
- **In-game (`.test-run`, сценарий 8.8, логи `evidence/gw88_scenario_afterfix.log`):** активная пара id=2, probe `globalwar.boost_probe` входит в коридор (`TUNNEL enter`), drag x10, super=1.26, скорость 97.8 -> 203.4 м/с за 8 сим-с (`GW88 tunnel result simSec=8.00 maxSpeed=203.4 sawDrag=true maxScale=10`), после фиксов F2 поведение то же. Полный проход 184.7 км - 8.6b; `MapOrder` в GUI не проверялся. Детали - `specs/020-stage8/8.8-closure/audit.md`.
