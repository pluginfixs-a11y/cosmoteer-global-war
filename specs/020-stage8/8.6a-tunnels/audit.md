# 8.6a. Туннели: spike go/no-go (итерация 032): аудит

Дата: 01.01.2027. База: коммит `2e4f66d` (8.5). Требования: `requirements.md`, план: `plan.md` (Goldfish плана 0 blocker / 8 major / 5 minor - все учтены до кода, `reports/goldfish-plan.md`).

## 1. Триаж багханта старых швов (до кода)

### iceman-01 (буст/движение/коллизии, `reports/iceman-01-boost-motion.md`): 0 blocker / 3 major / 3 minor / 1 nit

| находка | сверка с исходником | решение |
|---|---|---|
| major `BoostManager.cs:268,320` `DragBound` односторонний: пересоздание тела (`ScenePhysicsWrapper.OnComponentActivated:623-637` создаёт новое тело, восстанавливает только `BasisVelocity`) теряет `BoostDragSolver` | подтверждено | **исправлено pre-fix**: `BoostManager.Tick` перевязывает, если `body.LinearDragSolver is not BoostDragSolver`; `BindDrag` ставит `DragBound` по факту; `BindDragForTunnel` идемпотентен |
| major `BoostManager.cs:449-487` assist пишет velocity после физики (Recovery - абсолютно, Charging/Active - доворот направления) | подтверждено; туннель меняет только drag-потерю, не thrust и не velocity | учтено: в Active assist сохраняет модуль скорости; Recovery - абсолютная кривая, туннель её не переопределяет (`DragLossFactor` = 0 при Recovery) - риск в §5 |
| major `BoostPatches.cs:216-241` + `BoostManager.cs:529-551,681-688`: Career/Creative сохраняют игру во время Charging/Active с нулевыми щитами | подтверждено (`SavePreparePrefix` возвращал true для не-GlobalWar режимов) | **исправлено pre-fix**: `BoostManager.PrepareAllForSnapshot(game)` + вызов из `SavePreparePrefix` для `CareerGameModeManager`/`CreativeGameModeManager` (SP, не blocked/saving; MP пропуск как в GlobalWar) |
| minor `BoostManager.cs:449-487` assist обходит линейный кап обёртки | подтверждено; сегодня `MaxAbsLinearVelocity=Infinity`, туннель - только drag | риск в §5 (жёсткий кап `MaxTranslation=200`/тик применяется в физике до assist) |
| minor `BoostConfig.cs:173-182` v0/v1 -> `AiBoostEnabled=true` перезаписывает явный false из v1 | по дизайну: поле введено в v2 (`76dcd08`), тесты `GlobalWarConfigTests.cs:302-305`, `Iteration016Tests.cs:512-519` это фиксируют | не баг; миграция v3 сужена до `ConfigVersion < 2` (v2 с явным `false` сохраняется; тесты) |
| minor `BoostManager.cs:459-503` ручной буст без `MoveCommand` не отменяется автоматически | подтверждено | политика: туннель не отменяет буст, только ускоряет drag и подавляет авто-отмену внутри зоны; вне зоны поведение прежнее (риск §5) |
| nit `BoostManager.cs:302-365` недетерминированный порядок обхода `ConditionalWeakTable` в телеметрии | подтверждено (логи, не состояние) | принято (риск §5) |
| minor `BoostManager.cs:897` телеметрия печатает бустовый фактор, а не эффективный | подтверждено | **исправлено pre-fix**: `TELEMETRY ... dragFactor=` берёт `BoostManager.DragLossFactor(ship)` |

### iceman-02 (бои/демат/waypoint 7.5-7.6, `reports/iceman-02-battle-waypoint.md`): 0 blocker / 3 major / 2 minor / 1 nit

| находка | сверка с исходником | решение |
|---|---|---|
| major `StrategyRuntime.cs:1587-1605,1741-1747` цикл команд переписывает `MoveCommand` на одну точку формирования, в ключе кэша нет коридора | подтверждено | вне 8.6a: waypoint-маршрутизация в спайке не вводится, подавление авто-торможения идёт по позиции корабля в коридоре; ограничение 8.6b (риск §5) |
| major `MapOrder.cs:46-51` заказ по туннелю ведёт в середину A/B | подтверждено | вне 8.6a: направленный вход/выход A->B и B->A - объём 8.6b |
| major `StrategyRuntime.cs:2761-2766,2816-2833` демат снимает только буст/атаку, хука для туннеля нет | подтверждено | учтено в дизайне: состояние `TunnelManager` слабо-ключевое (`ConditionalWeakTable<Ship,...>`), не сериализуется и пересчитывается каждый тик из позиции; при исчезновении корабля CWT освобождает запись; сброс - `Reset`/rewind (риск §5) |
| minor `StrategyMaterializationPlanner.cs:163-179` гистерезис 30/35 км | подтверждено | настройка/8.6b |
| minor `StrategyRuntime.cs:1562-1578` прямой курс без waypoint | подтверждено | маршрутизация 8.6b |
| nit `StrategyRuntime.cs:3429-3433` `_commandProgress` не чистится при гибели владельца | подтверждено | **исправлено pre-fix**: `_commandProgress.Remove(ownerKey)` |

### Последние сливы обновы / гифки разработчика (шаг 1 плана)

Не проверялось / недоступно: в этой итерации поиск публичных сливов/гифок разработчика (интернет, `firecrawl`) не выполнялся; факты ванили взяты из декомпила и данных игры 0.30.5a (`D:\Temp\decomp`, `Data\`), см. `requirements.md`.

## 2. Goldfish плана (`reports/goldfish-plan.md`, 0 blocker / 8 major / 5 minor)

Исправлено в `plan.md`/`requirements.md` до кода: комбинирование drag только внутри активной зоны; миграция v2->v3 сужена до `ConfigVersion < 2` и обновлены тесты версии; источник мира/стратегии - `sim.Game?.Mode as GlobalWarGameModeManager` (fail-closed); O(1)-кэш фактора в `TunnelManager.Tick` и безопасный `DragLossFactor`; `TunnelManager.Tick` до `BoostManager.Tick`; цель за B с учётом тормозного пути и замер по геометрии выхода; прямой `Commands.EnqueueCommand` и корабль `globalwar.boost_probe` с реальным `plannedM`; в требования добавлены `MaxTranslation=200`/тик (6000 ед/с) и CCD `22.5*UniformScale`; количественные критерии go/no-go и `synthetic` fallback; MP fail-closed; `Reset()`/rewind; телеметрия эффективного drag; «2-4 (обычно 3)» пары.

## 3. Реализация

- Core `src/GlobalWar.Core/Tunnels/TunnelRules.cs`: капсула `Contains`/`DistanceToSegmentSq`/`Length`/`DirectionSign`; `IsTunnelActive` (обе станции-конца живы, одна фракция, не нейтрал/-1 и не пираты/2; дубли/`state=null`/`world=null` -> false); `EffectiveDragLoss(boostTarget, tunnelScale, inActiveTunnel)` (вне туннеля `1/target^3`, внутри `1/max(target, clamp(scale,1,20))^3`; non-finite -> 1); `SuppressAutoCancel`.
- Мод `TunnelManager.cs`: `Tick` вызывается из существующего `BoostPatches.SimTickPostfix` (priority 600) ДО `BoostManager.Tick`, новых Harmony-целей нет (`PATCHES applied=30 failed=0`); гейты `Enabled=false` (ранний выход), MP (fail-closed), режим/`State.World`/`State.Strategy` null (fail-closed); активные пары считаются раз в тик; на корабль `ConditionalWeakTable<Ship, ShipTunnelState>` + `TunnelFactorCache` (фактор читается `BoostDragSolver` O(1), без исключений); вход/выход/телеметрия `TUNNEL enter/exit/tele`; откат времени -> `exit reason=rewind`; `Reset()` на `OnGameStarting`/`Dispose`.
- `BoostManager.cs`: `DragLossFactor` - Recovery 0; внутри активного коридора `EffectiveDragLoss(boostTarget, scale, true)`; вне - чистый бустовый фактор; `BindDrag`/`BindDragForTunnel`; `TryAutoCancelOnArrival` подавляется `TunnelManager.SuppressAutoCancel(ship)` внутри коридора и возвращается после выхода; `PrepareAllForSnapshot`.
- Конфиг v3 (`BoostConfig.cs`): `Tunnels { Enabled=false, SpeedMultiplier=10, CorridorRadiusMeters=2000, TelemetryIntervalSeconds=1 }`, валидация `[1,20]/[100,50000]/(0,3600]`, миграция 2->3 сохраняет значения и явный `AiBoostEnabled=false` (v0/v1 -> true), невалидные/не-конечные отклоняются; `ModEntry` прокидывает `TunnelManager.Configure` при загрузке и live-применении.
- Тесты: `Stage86Tests` (12 `[Fact]`: геометрия, активность/владение/разрушение, `EffectiveDragLoss`, `SuppressAutoCancel`, детерминизм/порядок, конфиг v3/миграция/валидация) + обновлены ожидания версии в `GlobalWarConfigTests`/`BoostMathTests`. Итого **736/736** (`build.ps1` зелёный).
- 50 ч `SimHarness --determinism` (`D:\Temp\gw_sim_50h_032.json`, лог `D:\Temp\longrun\gw50h_032.log`): `DETERMINISM ok hash1=hash2=c09df292ffa35231` (хэш не изменился - Core-стратегия не тронута), `invariants=0 negative=0 nan=0 outside=0`, `per1000AvgMs=0.4756`/`per1000P99Ms=1.1028`, 8.3-8.5 метрики не изменились (`minA=33 minB=33`, `robbed=7`, `companyEventsArrived=419`, `companyEventsRobbed=1`, `tripsSuper=306`, `capitulationTick=50185 winner=0`).
- Dev-хук `TunnelScenario`/`gw-tunnel.json`/`ConfigureDev` удалён до финальной сборки: в `src/` и DLL строк `gw-tunnel`, `TUNNEL dev`, `TunnelScenario`, `ConfigureDev` = 0; финальный смоук - §6.

## 4. Замеры в `.test-run` (канонический сейв Observer: seed 141296857001809201, radius 425000, 89 кораблей, 83 записи, 3 станции)

Канонический сейв: `D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame`. Из 3 пар-кандидатов активна пара id=2: `S20137` (f=1, hp=1) и `S20135` (f=1, hp=1), `A=(-190462,15457)`, `B=(-84157,-135581)`, длина коридора **184 697 м**, радиус 2000 м; цель полёта - `A + u*264697` (80 км за B, предел диска 0.88R). Сим. время ускорено `Sim.ClockScale=8` (фактический темп ~×3.7 из-за кадрового лимита при 8 шагах/кадр; в таблице `realMs` - реальное время прогона).

Корабли: `globalwar.boost_probe` (106.7 т, 5 `super_engine`, `plannedM=10`), `haywire` (vanilla builtin, 43.4 т, терминальная скорость 105.2 м/с; выбран самым быстрым из 14 проверенных обычных кораблей в speed-прогоне). Стратегическая война в финальных замерах заморожена временным dev-флагом (в production не входит), т.к. в незамороженных прогонах станции-врата меняли владельца/разрушались во время полёта (наблюдалось: f=1/f=1 -> f=0/f=0 после захвата; при разрушении одного конца drag возвращался к 1.0). Замер - от входа в капсулу (`along>=0`) до плоскости B (`along>=L`).

| режим | корабль | drag-фактор | crossSec (сим) | crossMs | realMs | maxSpeed, м/с | maxStep, м/тик | hits / hpLoss | endLat, м | лог |
|---|---|---|---|---|---|---|---|---|---|---|
| normal | haywire | 1 | 1757.0 | 1 757 000 | 446 006 | 105.2 | 4.6 | 0 / 0 | 444 | `gw86_frozen1.log` шаг 5 |
| boost x10 | boost_probe | 0.001 | 125.833 | 125 833 | 49 271 | 1940.3 | 83.2 | 0 / 0 | 140 | прогон full1/full2 (лог перезаписан; строки в сессии), `plannedM=10` |
| tunnel x5 | boost_probe | 0.008 | 584.9 | 584 900 | 171 594 | 323.3 | 15.1 | 0 / 0 | 32 | `gw86_frozen1.log` шаг 0 |
| tunnel x10 | boost_probe | 0.001 | 252.9 | 252 900 | 88 396 | 874.1 | 37.1 | 0 / 0 | 156 | `gw86_run5.log` шаг 0 |
| tunnel x20 | boost_probe | 0.000125 | 182.467 | 182 467 | 68 639 | 1573.9 | 62.0 | 0 / 0 | 102 | `gw86_run5.log` шаг 1 |
| tunnel x5 | haywire | 0.008 | 274.8 | 274 800 | 90 233 | 693.0 | 30.1 | 0 / 0 | 1098 | прогон full2 шаг 0 (лог перезаписан; строки в сессии) |
| tunnel x10 | haywire | 0.001 | 45.133 (fail: lateral) | 45 133 | 19 020 | 587.3 | 22.5 | 0 / 0 | выход на 23 368 м, lat 2005 | `gw86_frozen1.log` шаг 3 |

Наблюдения:
- **Скорость и время.** Туннель ускоряет все корабли одним и тем же drag-рычагом (NPC и игрок: в незамороженном full2 8 NPC-кораблей прошли активный туннель 3 на 446-493 м/с). Пересечение 184.7 км: normal 1757 с -> x5 585 с (×3.0) -> x10 253 с (×6.9) -> x20 182 с (×9.6). Терминальная скорость нелинейна по множителю из-за ванильного drag-солвера (`ExponentialLinearDragSolver`: `kept = min(1/sqrt(1+2*a*v^2*dt), 1-MinDampingCoefficient*dt)`, `a=7.111e-5`, `MinDampingCoefficient=40%`): x5 -> 323 м/с, x10 -> 874 м/с, x20 -> 1574 м/с (не 5/10/20-кратный рост); у haywire 105 -> 693 м/с на x5.
- **Сравнение с boost x10:** boost x10 на boost_probe быстрее: 125.8 с, 1940 м/с против tunnel x10 252.9 с, 874 м/с (boost x10 = тот же drag 0.001 + работающие 5 `super_engine` дают ~×2.2 тяги -> ×2.2 терминальной скорости; плюс 10 с зарядки, отключение щитов/оружия и Recovery). Tunnel x20 (1574 м/с) всё ещё на 45% медленнее boost x10 по времени пересечения. Критерий плана «x10 не хуже boost x10» **не выполнен** (см. вердикт и вопрос владельцу).
- **Автопилот и waypoint-коридор.** `MoveCommand` -> `Command.GetDesiredLinearSRA` вычитает `CalculateDecelerationDistance`: при цели в 15 км впереди скорость режется ~sqrt(2*a_decel*R) - в прогоне frozen1 с перецеливанием на точку +15 км boost x10/x10/x20 шли 474-495 м/с (потолок автопилота, а не туннеля). С фиксированной целью в 80 км за B туннель x10/x20 разгоняются до 874/1574 м/с; boost x10 упирается в потолок автопилота ~1940 м/с. Для 8.6b: waypoint-точки должны стоять далеко (десятки км), либо нужен assist/поддержка скорости.
- **Collision/CCD.** Успешные прогоны: `hits=0`, `hpLoss=0`; `maxStep` 62 м/тик при x20 (1574 м/с), жёсткий кап `Settings.MaxTranslation=200` не достигнут; CCD-порог 22.5*UniformScale превышен во всех туннельных прогонах, сбоев/NaN/застреваний нет. Реальное столкновение с астероидом/станцией на x10/x20 **не проверено** (на маршруте препятствий не было).
- **Боковой снос.** Малый корабль (haywire) на x10 вышел из капсулы R=2 км через 23.4 км (боковой снос ~0.3-0.5° рос с ростом скорости; на x5 и на normal укладывается в R=2 км: endLat 444/1098). У boost_probe снос мал (endLat 32-156 на x5/x10/x20). Для 8.6b: либо шире коридор/ассист удержания курса, либо waypoint-коридор с коррекцией.
- **Владение/разрушение.** Живой прогон full2: при разрушении/захвате одного конца `S20137` (hp 1 -> 0.6 -> смена владельца) туннель деактивировался (drag возвращался к 1, скорость падала с ~550 до 104 м/с), после захвата обоих концов одной фракцией (f=1/f=1 -> f=0/f=0) туннель снова активен (`gatecheck active=1`); пара 3 (f=0/f=1) стала активной после захвата и пропускала NPC-корабли. Логика `IsTunnelActive` подтверждена на данных игры + юнит-тесты.
- **MP.** В MP туннели принудительно выключены (fail-closed); реальный кооп 2 ПК не проверялся (этап 13) - контракт в `docs/Tech_Tunnels.md` §4.

## 5. Риски и ограничения (для 8.6b)

- Автопилот режет скорость по тормозному пути до цели (waypoint +15 км -> потолок ~476-494 м/с); нужна стратегия дальней цели/коридора или assist.
- Боковой снос малых кораблей на x10+ (выход из капсулы R=2 км); радиус/ассист/waypoint-коррекция.
- Столкновение/CCD на 874-1574 м/с не проверено; `MaxTranslation=200`/тик (6000 ед/с) - потолок для будущих скоростей.
- Маршрутизация: pathfinder туннелей не знает; `MapOrder.TryResolveTarget` ведёт в середину A/B (нет направленного входа/выхода); `StrategyRuntime` переписывает `MoveCommand` на одну точку формирования (iceman-02); подавление авто-торможения в спайке - по позиции в коридоре, без waypoint-ов.
- Flight assist Recovery абсолютен и туннелем не ускоряется; ручной буст без `MoveCommand` внутри коридора ускоряется drag, но не отменяется до выхода; буст внутри туннеля комбинируется как `max(boostTarget, tunnelScale)` (x10 буст в x20 туннеле -> x20 drag + супер-двигатели - не замерялось).
- `TunnelManager.Tick` при `Enabled=true` перебирает `sim.Ships` и станции (2-4 пары) каждый тик; перф на 100+ живых кораблях не замерялся (в замерах ~1-2 корабля + NPC стояли при замороженной страте).
- MP: конфиг `Tunnels` не синхронизирован; в 8.6a принудительно выключено в MP; для 13 нужна подпись конфига и MP-стратегия.
- Демат/гибель корабля: туннельное состояние слабо-ключевое, не сериализуется (хук `PrepareForSnapshot` не нужен); при гибели запись освобождает CWT.

## 6. Финальные ворота

- `build.ps1`: **736/736** тестов, 3 гейта `SimHarness` (`--quick`, `--stage7-loop 0.1ч`, `--observer-zones 0.1ч`) зелёные; `GlobalWar.dll` 456 704 Б SHA256 `C49E443ADDF69D9997D8674D5520DC5BD3E56891EB74FACBC3CE69D032C02375`, `A_GlobalWarCore.dll` 403 968 Б SHA256 `4E755FF8F32C48C4AED3D31825022B329E60E39E28E556F8390FE57E84A01D31`.
- 50 ч `SimHarness --determinism` (`D:\Temp\longrun\gw50h_032.log`): `DETERMINISM ok hash1=hash2=c09df292ffa35231`, `invariants=0`.
- Финальный смоук `.test-run` без dev-хука (`D:\Temp\gw86_final_smoke.log`/`.png`, после пост-кодовых фиксов; лог прогона `D:\Temp\longrun\gw86_final_smoke2.log`): `PATCHES applied=30 failed=0`, `CONFIG loaded` (v3, `TUNNEL config: enabled=False scale=10 radius=2000 telemetry=1`), `STATE migrated v5->v6`, `MODE loaded schemaVersion=6 playMode=Observer`, `STRAT adopt tagged=83 stale=0`, `MODE START loaded=True`, `TUNNEL dev`/`TUNNEL enter` = 0 строк, в обеих DLL `gw-tunnel`/`TUNNEL dev`/`TunnelScenario`/`ConfigureDev` = 0.
- Пост-кодовые ворота - §7.

## 7. Пост-кодовые ворота

- `reviewer` (`hy4-flash`, `reports/reviewer-8.6a.md`): **0 blocker / 0 major**, 2 minor + 3 nit - все исправлены: skip-ветки (junk/disposed/без тела) чистят кэш фактора и `Inside` (`ClearShip`); live-выключение `Tunnels.Enabled` сбрасывает состояние молча (без фальшивого `exitTick=0`); `LogExit` сбрасывает состояние до записи лога; `pos` в `TUNNEL enter` с `InvariantCulture`; доки `BoostManager.DragLossFactor`/`TryGetTunnelDrag`.
- Пост-кодовый багхант `iceman-03` (бесплатная модель, `reports/iceman-03-tunnel-code.md`): **0 blocker / 1 major / 2 minor** - все исправлены: MP-ветка теперь ставит `_mpBlocked` и чистит кэш/состояние (stale drag/авто-отмена не протекают в MP), `TryGetTunnelDrag`/`SuppressAutoCancel` проверяют `_mpBlocked`; `SpeedMultiplier=1.0` больше не включает коридор (нулевой выигрыш скорости не подавляет авто-отмену); Career/Creative save snapshot при ошибке теперь fail-closed (сохранение отменяется, как в GlobalWar).
- Goldfish drift-check (`hy4-flash`, `reports/goldfish-drift.md`): 2 major (нет пометки «не проверено/недоступно» о сливах/гифках разработчика; нет итога 8.6a в `AGENTS.md`) + 4 minor (вердикт vs критерий плана; пустой §7; несуществующий `TunnelManager.DragLossFactor` в доках; «52-62 м» без опоры на логи) - все исправлены: пометка о сливах добавлена в `requirements.md`/`audit.md`, вердикт приведён к критерию плана (no-go по пункту 1, вопрос владельцу), доки/§7 заполнены, итог 8.6a добавлен в `AGENTS.md`.

## 8. Вердикт: NO-GO по строгому критерию плана (технически осуществимо), компромисс и вопрос владельцу

**Критерий плана (`plan.md:102`):** go, если (1) туннель x5/x10/x20 даёт монотонное сокращение времени пересечения и «на x10 время не хуже boost x10»; (2) проход без застревания/NaN/исключений, `maxStep <= 200`; (3) на x5/x10 нет фатальных столкновений/потери корабля; (4) владение/разрушение переключает туннель; (5) 50 ч хэш не изменился, тесты/смоук зелёные. Иначе - no-go: компромисс + вопрос владельцу, 8.6b не начинать.

**Проверка критериев:**
1. Монотонность - да: 1757 -> 584.9 -> 252.9 -> 182.5 с (×3.0/×6.9/×9.6). **«x10 не хуже boost x10» - НЕТ:** tunnel x10 252.9 с (874 м/с) против boost x10 125.8 с (1940 м/с); даже tunnel x20 (182.5 с, 1574 м/с) на 45% медленнее boost x10. Причина: boost x10 к тому же drag-фактору 0.001 добавляет работающие 5 `super_engine` (~×2.2 тяги -> ×2.2 терминальной скорости), а туннель - чистый drag-множитель (`ThrustFactor=1`).
2. Да: 0 NaN/исключений/застреваний, `maxStep` 15.1/37.1/62.0 м/тик < `MaxTranslation=200`.
3. Да (на прогонах): `hits=0`, `hpLoss=0` на x5/x10/x20; столкновение с препятствием на 874-1574 м/с не проверялось (риск §5).
4. Да: разрушение/захват конца деактивирует (drag 1), захват обоих концов одной фракцией снова активирует (f=1/f=1 -> f=0/f=0); пара 3 активировалась после захвата.
5. Да: 50 ч `c09df292ffa35231`, 736/736, смоук 30/0, dev-строк 0.

**Вердикт по плану: NO-GO по пункту (1)** (критерий «x10 не хуже boost x10» не выполнен). Технически туннель как drag-зона движком поддерживается без блокеров (§4), поэтому компромисс на решение владельца:

- **Вариант A (рекомендуется, «go как есть»):** принять отставание от boost x10: туннель - бесплатный для всех кораблей (NPC и игрок) множитель без `super_engine`, зарядки, отключения щитов/оружия и Recovery; на x10 пересечение 185 км 253 с против 1757 с обычным полётом (×6.9). Тогда 8.6b стартует с условиями §5 (автопилотный потолок у близких waypoint-ов, боковой снос малых кораблей на x10+, CCD-тест столкновений, маршрутизация pathfinder/`MapOrder`/цикл команд, экономика врат, MP-контракт).
- **Вариант B:** поднять масштаб/кап туннеля (например `MaxTunnelScale` x30) или разрешить суммирование с супер-двигателями внутри туннеля (прототип уже даёт `max(boostTarget, tunnelScale)` - буст x10 в туннеле x20 даёт drag 1/8000 + тягу `super_engine`, но не замерялось).
- **Вариант C:** снизить boost x10 (перебалансировать `BonusPerSuperEngine`/`MaxMultiplier`), чтобы туннель был быстрее разгона.

Без решения владельца 8.6b не начинать; в этой итерации 8.6b не начинался.

## 9. Решение владельца 01.01.2027 (вариант B+C) и пересмотр вердикта: GO

**Решение владельца (через смотрителя, 01.01.2027):** вариант **B+C**: boost x10 снизить до x7; B - поднять кап/масштаб туннеля и/или разрешить суммирование с супер-двигателями внутри туннеля; перемерить на том же каноническом сейве; если туннель x10 не хуже boost x7 и прочие критерии плана живы - вердикт go и начинать 8.6b.

**Что сделано (B+C):**
- **C (перебалансировка буста):** `BoostTuning` defaults: `BonusPerSuperEngine 1.0 -> 0.4`, `MaxMultiplier 10 -> 7` (5 super_engine на малом корабле дают ровно x7: 5 + 5*0.4); конфиг v4: миграция старых дефолтов `(10, 1.0)` -> `(7, 0.4)` только при `BaseMultiplier <= 7` (кастомный `BaseMultiplier > 7` не ломается - iceman-06 major), явные кастомные значения сохраняются. BoostNetRules/7.1/7.7/Q113: формулы те же, меняются только значения по умолчанию; G2-сцены (7.7) буст не используют и нагрузка на кадр не менялась (новых объектов/хуков в кадре нет) - G2-перемер не требуется. 7.1 (тяжёлый корабль/лимиты) не затронут; Q113 (ИИ-разгон вне боя) сохраняет политику, плановый множитель <=7.
- **B (туннель + супер-двигатели):** `TunnelRules.EffectiveDragLoss(boostTarget, tunnelScale, superEngineFactor, inActiveTunnel)`: внутри активного туннеля целевой множитель = `max(boostTarget, clamp(scale, 1, 20) * clamp(SuperEngineSpeedFactor, 1, 3))`, где `SuperEngineSpeedFactor = cbrt((normalForce + superForce) / normalForce)` (сумма `Thruster.Force` супер-двигателей и обычных двигателей корабля, считается при входе в коридор и обновляется раз в 2 с, кэшируется O(1); при активном бусте x7 в туннеле x5 действует x7). Вне туннеля фактор супер-двигателей не применяется. Физическая активация супер-двигателей в туннеле проверена и отвергнута: с включёнными щитами 5 super_engine съедают батарею за ~1 с (замер: 610 -> 322 м/с, `gw86b_run1.log`), поэтому суммирование вынесено в чистый drag-фактор (без зависимости от энергии/щитов). `MaxTunnelScale` оставлен 20: x20 с супер-двигателями даёт `maxStep` 65.2 м/тик < `MaxTranslation=200`; x30 вывел бы корабль к пределу перемещения.
- Конфиг v5: `Tunnels.Enabled=true` по умолчанию (v4 spike `false` мигрирует), добавлены `GateUpkeepSuppliesPerHour=2`, `ActivationCooldownSeconds=30`, `MaxActiveTunnels=3` (валидация). В 8.6b это же прокидывается в `StrategyTuning` (Core).

**Новые замеры `.test-run` (тот же канонический сейв Observer, пара id=2, коридор 184 697 м, R=2000, цель 80 км за B; `ClockScale=8`; dev-хук удалён до финальной сборки):**

| режим (B+C) | корабль | drag-фактор | crossSec, с | maxSpeed, м/с | maxStep, м/тик | hits/hpLoss | endLat, м | лог |
|---|---|---|---|---|---|---|---|---|
| tunnel x5 | boost_probe | 0.003973 | 444.167 | 433.8 | 18.8 | 0/0 | 184 | `D:\Temp\gw86b_run2.log` шаг 0 |
| tunnel x10 | boost_probe | 0.000627 | 203.933 | 1282.5 | 52.9 | 0/0 | 487 | `gw86b_run2.log` шаг 1 |
| tunnel x20 | boost_probe | 0.000062 | 178.633 | 1594.8 | 65.2 | 0/0 | 84 | `gw86b_run2.log` шаг 2 |
| tunnel x10 | haywire | 0.001 | 27.8 (fail lateral) | 1848.4 | 71.4 | 0/0 | 2004 | `gw86b_run2.log` шаг 3 (до 8.6b-выравнивания) |
| boost x7 | boost_probe | 0.002915 | 292.333 | 1003.5 | 43.9 | 0/0 | 31 | `gw86b_run2.log` шаг 4, `plannedM=7`, `boost=Active` |
| normal (8.6a, для справки) | haywire | 1 | 1757.0 | 105.2 | 4.6 | 0/0 | 444 | `gw86a` `gw86_frozen1.log` |

(Первый прогон B+C `gw86b_run1.log`: tunnel x5 508.8 с при физической активации супер-двигателей, tunnel x10 253.1 с, tunnel x20 182.7 с, boost x7 377.2 с; после переноса суммирования в drag-фактор - таблица выше.)

**Проверка критериев плана (пересмотр):**
1. Монотонность x5/x10/x20: 444.2 -> 203.9 -> 178.6 с (×3.96/×8.62/×9.84 к normal) - да. **Туннель x10 (203.9 с) не хуже boost x7 (292.3 с) - да** (x10 быстрее на 30%; x20 быстрее на 39%).
2. 0 NaN/исключений/застреваний, `maxStep` 18.8/52.9/65.2 < `MaxTranslation=200` - да.
3. На прогонах `hits=0`, `hpLoss=0` на x5/x10/x20 и boost x7 - да (столкновение с препятствием на высокой скорости отдельно в 8.6b - CCD-тест);
4. Владение/разрушение переключает зону - подтверждено ранее (Core `IsTunnelActive` + `TunnelSim` upkeep/cooldown/limit в 8.6b, `Stage86Tests`);
5. Core 50 ч: после B+C (мод-только) хэш не изменился `c09df292ffa35231`; после 8.6b Core (`TunnelSim`) `e5f326ad85d2080a` `DETERMINISM ok`, `invariants=0` - да.

**Вердикт: GO** (решение владельца выполнено, критерии 8.6a выполнены с запасом; 8.6b «Туннели: реализация» начат: Core `TunnelRecord`/`TunnelSim`, `StrategyTuning` upkeep/cooldown/limit, маршрутизация `TunnelRules.FindRoute/TryNextWaypoint` + `StrategyRuntime`, `MapOrder` дальний конец, выравнивание в коридоре `TunnelManager.AlignTick`, подавление автоторможения `boost.Command.DecelDistance`, конфиг v5, `Stage86Tests`).
