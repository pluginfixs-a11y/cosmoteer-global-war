# Tech_Tunnels: туннели (8.6a spike go/no-go, итерация 032)

Дата: 01.01.2027. База: коммит `2e4f66d` (8.5). Код спайка: `src/GlobalWar.Core/Tunnels/TunnelRules.cs`, `src/CosmoteerGlobalWar/TunnelManager.cs`, конфиг `Tunnels` v3 в `BoostConfig.cs`, интеграция в `BoostManager.cs`/`BoostPatches.cs`/`ModEntry.cs`/`GlobalWarModeManager.cs`; тесты `Stage86Tests`. Флаг `GlobalWarConfig.Tunnels.Enabled=false` по умолчанию: при выключенном флаге поведение игры совпадает с 8.5. Отчёт и вердикт: `specs/020-stage8/8.6a-tunnels/audit.md`.

## 1. Запрос владельца (Q22/Q123)

- Q22: «туннели быстрого перемещения, строятся 2 дорогие постройки и между ними корабли ускоряются в десятки раз. туннели дорогие и имеют стратегическое значение».
- Q123: гипердвигатель (`FtlDriveRules`/`FtlManager`/`Ftl*Command`) не перерабатывается; gate/local-jump остаётся как есть.
- Разбивка 8.6a (`specs/020-stage8/breakdown.md:176-194`): spike go/no-go - зона между двумя постройками, патч скорости/drag для всех кораблей (NPC и игрок), направление, вход/выход, владение/разрушение, pathfinding/collision, MP-синхронизация; метрика - время пересечения; масштаб x5/x10/x20 отдельным капом, не связан с x10 разгона.

## 2. Факты ванили (0.30.5a, декомпил/данные; подробно - `requirements.md`)

- `FtlDriveRules`/`FtlManager`: только gate/local-jump (заряд `PowerStorage`, топливо, множители стоимости), непрерывного разгона/скорости в правилах нет.
- Движение: `ShipPhysics` (`IsBullet=true`, `CCDThresholdVelocity=22.5*UniformScale`, `LinearDragSolver = Ship.Rules.LinearDrag.CreateLinearDragSolver()`, `MaxAbsAngularVelocity=25`); `base_ship.rules`: `LinearDrag { Type=Exponential, Coefficient=7.111111e-5, Exponent=3, MinDampingCoefficient=40% }`, `MaxAbsLinearVelocity=Infinity` (мод `Limits` оставляет Infinity при `ForceUnlimitedLinearVelocity=true`).
- Ванильный drag (`ExponentialLinearDragSolver` + `BaseExponentialDragSolver.CalculateDamping`): доля сохраняемой скорости за шаг `kept = min(1/sqrt(1 + 2*a*v^2*dt), 1 - MinDampingCoefficient*dt)` (`a=7.111e-5`, dt=1/30): ниже ~75 м/с потери заморожены на 40%/с, выше - экспоненциальный спад `dv/dt=-a*v^3`. Поэтому терминальная скорость под сниженным drag-фактором растёт нелинейно (замер: `boost_probe` x5 -> 323 м/с, x10 -> 874 м/с, x20 -> 1574 м/с, а не 5/10/20-кратный рост).
- Автопилот `MoveCommand` (`Command.GetDesiredLinearSRA`): вычитает `CalculateDecelerationDistance(...)` (с текущим drag-солвером и реверс-тягой); при цели на расстоянии `R` скорость ограничена ~`sqrt(2*a_decel*R)` - замер: цель в 15 км впереди давала потолок 474-494 м/с для туннеля x10/x20 и буста, цель в 80 км за B - 874/1574/1940 м/с. Для waypoint-коридора 8.6b точки надо ставить далеко (десятки км) либо добавлять assist.
- Порядок шага физики (`Island.cs:307-345`): тяга в `_force` -> `ILinearDragSolver.SolveDrag(...)` -> интегрирование -> кламп перемещения `Settings.MaxTranslation=200` ед/шаг (`30 Гц` => верхняя граница 6000 ед/с; это не 600 м/с: `LIMIT SPEED>600` - только лог мода).
- CCD: включается при `IsBullet` и относительной скорости >= `22.5 * UniformScale`; шаг 60-200 м на ×20 делает тонкие тела (астероиды, части кораблей) фактором риска.
- Пересоздание тела (`ScenePhysicsWrapper.OnComponentActivated:623-637`) создаёт новое тело и восстанавливает только `BasisVelocity` - обёртку drag-солвера надо перевязывать (исправлено в `BoostManager.Tick`).
- Скорость времени: `SimRoot.ClockScale` (`MPValue<float>`), `GameSpeeds` до 8; в `.test-run` установлено `ClockScale = 8`, фактический темп ~×3.7 из-за кадрового лимита при 8 шагах/кадр.
- Автопилот: `MoveCommand.Location` + ванильный `CommandManager`/thruster solver; `SimNebulasManager.FindShortestPath`/`IsPassable` туннелей не знает (стена патчится `Limits`); автопилот тормозит у цели по `BrakeDistance`/`TargetReachedDistance`.

## 3. Прототип

### 3.1 Core `TunnelRules` (game-free)

- `Contains(pos, radius, a, b)` - капсула вокруг отрезка A-B: проекция `along` в `[0, L]` и `distSq <= radius^2`; радиус `[100, 50000]` м; NaN/нулевая длина -> false.
- `IsTunnelActive(state, world, tunnel)` - обе станции-конца (`StrategicPointId == AId/BId`) существуют, живы (`DestroyedAtTick == 0 && Health > 0`), принадлежат одной фракции, не нейтрал (`-1`) и не пираты (`2`); `state == null`/дубли/нет конца -> false (fail-closed). Разрушение или захват одного конца -> туннель неактивен.
- `EffectiveDragLoss(boostTarget, tunnelScale, inActiveTunnel)`: вне туннеля `1/boostTarget^3` (как буст: Idle 1, Charging 0.5 -> drag x8, Active M); внутри туннеля `1/max(boostTarget, clamp(tunnelScale, 1, 20))^3` - кап отдельный, не произведение (×10 буст в ×20 туннеле -> ×20, не ×200).
- `DirectionSign(velocity, a, b)` (+1 A>B, -1 B>A, 0) и `SuppressAutoCancel(enabled, inActiveTunnel)`.

### 3.2 Мод `TunnelManager`

- `Tick(SimRoot)` вызывается из `BoostPatches.SimTickPostfix` (единственный существующий postfix `SimRoot.FixedUpdate`, priority 600; новых Harmony-целей нет, `PATCHES applied=30 failed=0`) ДО `BoostManager.Tick`: авто-отмена и flight assist видят коридор текущего тика.
- Гейты: `Tunnels.Enabled=false` -> ранний выход (нулевая стоимость); MP (`NetManager.IsMultiplayer`) -> принудительно выключено (fail-closed: локальный `globalwar.json` не синхронизирован); режим не `GlobalWarGameModeManager` / нет `State.World`/`State.Strategy` -> зоны неактивны (fail-closed).
- Источник мира/стратегии: `sim.Game?.Mode as GlobalWarGameModeManager` -> `State.World.TunnelCandidates` (2-4, обычно 3) и `State.Strategy.Stations`; читается каждый тик, без статических ссылок.
- Каждый тик: активные пары -> для каждого корабля `sim.Ships` (пропуск `IsDisposed`/junk/астероидов/без тела) проверка `Contains`; кэш фактора `ConditionalWeakTable<Ship, TunnelFactorCache>` (`Scale/Active`), вход/выход/телеметрия в лог `TUNNEL enter/exit/tele`; откат `LogicalTime` -> сброс состояния (`reason=rewind`); `Reset()` на `OnGameStarting`/`Dispose`.
- `BoostManager.DragLossFactor(ship)` (O(1), без исключений): Recovery -> 0; внутри активного коридора (`TunnelManager.TryGetTunnelDrag` из кэша) -> `EffectiveDragLoss(boostTarget, scale, true)`; иначе чистый бустовый фактор. `BoostDragSolver` общий: `BindDragForTunnel` оборачивает ванильный солвер без `ShipBoostState`.
- Авто-отмена буста (`TryAutoCancelOnArrival`): внутри активного коридора `TunnelManager.SuppressAutoCancel(ship)` -> возврат без Recovery/CancelToIdle; после выхода из коридора флаг false -> обычная логика (возврат после выхода). Recovery, начатый до/вне коридора, туннелем не переопределяется (абсолютная кривая торможения).
- Телеметрия `BOOST/TELEMETRY`: печатает эффективный `DragLossFactor` (виден туннель).

### 3.3 Конфиг v3

- `GlobalWarConfig.Tunnels` (`TunnelsConfig`): `Enabled=false`, `SpeedMultiplier=10.0` (пресеты 5/10/20, `[1, 20]`), `CorridorRadiusMeters=2000` (`[100, 50000]`), `TelemetryIntervalSeconds=1.0` (`(0, 3600]`); `ConfigVersion 2 -> 3`: значения сохраняются, `Tunnels` - дефолты; `AiBoostEnabled=true` при миграции ставится только для `ConfigVersion < 2` (v2 с явным `false` сохраняется); невалидные/не-конечные значения -> ошибка валидации.

## 4. MP-контракт (без реального 2 ПК)

- В 8.6a в MP туннели принудительно выключены (fail-closed): `StrategyRuntime` в MP выключен (`STRAT disabled reason=multiplayer`), `StrategyState` не синхронизируется, локальный `globalwar.json` клиентов может различаться -> физика зоны разошлась бы.
- Контракт для 8.6b: туннель - свойство детерминированного мира (`TunnelCandidates` из сида/радиуса) + состояние концов (`StrategyState.Stations`, после появления MP-стратегии этапа 13); вход/выход/направление/масштаб/эффект drag вычисляются локально из позиции/скорости корабля; новых пакетов и `MPInput` нет; игрок - ванильный `MoveCommand`, буст - существующий `MPBoostInput`; при подключении сверять подпись конфига `Tunnels` (по образцу `BoostNetRules`).
- Реальный кооп 2 ПК - этап 13, не проверялось.

## 5. Замеры `.test-run` (канонический сейв Observer, seed 141296857001809201, 89 кораблей, 83 записи, 3 станции)

Канонический сейв: активна пара id=2 (`S20137`/`S20135`, f=1, hp=1), длина коридора 184 697 м, радиус 2000 м, цель - 80 км за B (264 697 м по оси, предел 0.88R). Война в финальных замерах заморожена временным dev-хуком (удалён; в production не входит), т.к. в незамороженных прогонах врата меняли владельца/разрушались. `ClockScale=8` (фактический темп ~×3.7). Полная таблица и логи - `specs/020-stage8/8.6a-tunnels/audit.md` §4 (`D:\Temp\gw86_frozen1.log`, `D:\Temp\gw86_run5.log`).

| режим | корабль | drag | crossSec, с | maxSpeed, м/с | maxStep, м/тик | hits/hpLoss | endLat, м |
|---|---|---|---|---|---|---|---|
| normal | haywire | 1 | 1757.0 | 105.2 | 4.6 | 0/0 | 444 |
| boost x10 | boost_probe | 0.001 | 125.833 | 1940.3 | 83.2 | 0/0 | 140 |
| tunnel x5 | boost_probe | 0.008 | 584.9 | 323.3 | 15.1 | 0/0 | 32 |
| tunnel x10 | boost_probe | 0.001 | 252.9 | 874.1 | 37.1 | 0/0 | 156 |
| tunnel x20 | boost_probe | 0.000125 | 182.467 | 1573.9 | 62.0 | 0/0 | 102 |
| tunnel x5 | haywire | 0.008 | 274.8 | 693.0 | 30.1 | 0/0 | 1098 |
| tunnel x10 | haywire | 0.001 | 45.1 (fail lateral) | 587.3 | 22.5 | 0/0 | выход на 23.4 км |

- Пересечение 184.7 км: 1757 -> 585 (×3.0) -> 253 (×6.9) -> 182 с (×9.6); туннель действует на NPC так же (в незамороженном прогоне 8 NPC-кораблей прошли активный туннель 3 на 446-493 м/с).
- Boost x10 быстрее tunnel x10 (125.8 с / 1940 м/с против 252.9 с / 874 м/с): тот же drag 0.001 плюс тяга 5 `super_engine` (~×2.2); tunnel x20 (1574 м/с) на 45% медленнее boost x10 по времени. Вопрос владельцу - в `audit.md` §8.
- Владение/разрушение: при разрушении/захвате одного конца туннель деактивируется (drag 1, скорость падает), после захвата обоих концов одной фракцией (f=1/f=1 -> f=0/f=0) снова активен.
- Collision/CCD: `hits=0`, `hpLoss=0`, `maxStep` 37.1 м/тик на x10 и 62.0 м/тик на x20 (при 1573.9 м/с это ~52.5 м/тик номинально) - ниже `MaxTranslation=200`; столкновение с препятствием на 874-1574 м/с не проверялось.

## 6. Вердикт и риски

Вердикт 8.6a: **no-go по строгому критерию плана** (`specs/020-stage8/8.6a-tunnels/audit.md` §8) - технически туннель как drag-зона движком поддерживается без блокеров (пересечение 185 км: 1757 с normal -> 585/253/182 с на x5/x10/x20), но критерий «x10 не хуже boost x10» не выполнен (253 с против 125.8 с: boost x10 добавляет тягу 5 `super_engine`). Компромисс и варианты (A: принять как есть; B: поднять масштаб/кап; C: снизить boost x10) вынесены владельцу; 8.6b не начинался до решения владельца.

- Автопилот режет скорость по тормозному пути до цели (waypoint +15 км -> потолок ~476-494 м/с); в 8.6b нужны далёкие waypoint-точки или assist.
- Боковой снос малых кораблей на x10+ (haywire вышел из капсулы R=2 км на 23.4 км пути); нужен радиус/ассист/waypoint-коррекция.
- Waypoint-маршрутизация: в спайке нет промежуточных waypoint-ов и направления в `MoveCommand`/`MapOrder` (заказ по туннелю ведёт в середину A/B); подавление авто-торможения работает по позиции корабля в коридоре; цикл команд `StrategyRuntime` переписывает `MoveCommand` на одну точку формирования (iceman-02). Маршруты ИИ/pathfinder туннелей не знают. Это объём 8.6b.
- `MaxTranslation=200`/тик (6000 ед/с) и CCD `22.5*UniformScale`: замер `maxStep` 37.1 м/тик (x10) и 62.0 м/тик (x20, ~52.5 м/тик номинально при 1574 м/с); тонкие тела и столкновения на скорость 874-1574 м/с не проверялись.
- Flight assist Recovery пишет velocity абсолютно; буст в Charging/Active внутри коридора получает туннельный drag (`max(boostTarget, scale)`), Recovery не ускоряется.
- Ручной буст без `MoveCommand` авто-отменой не отменяется вне зоны; внутри зоны отмена подавлена до выхода.
- Перебор `sim.Ships` и станций каждый тик только при `Enabled=true`; в физике - O(1) чтение кэша; перф на 100+ кораблях не замерялся.
- Демат/гибель: туннельное состояние слабо-ключевое (`ConditionalWeakTable`), не сериализуется, отдельный хук демата не нужен; сброс на `OnGameStarting`/`Dispose`/откат времени.
