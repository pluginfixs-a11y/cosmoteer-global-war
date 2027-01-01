# Tech_Base: база (Этап 1) - лимиты и сверх-разгон

Обновлено: 25.12.2026 (актуальное на 27.12.2026 - блок ниже; остальной текст - история этапа 1). Код: `src/CosmoteerGlobalWar/`, `mod/`, `tests/`. План: `docs/plans/roadmap.md` (Этап 1), `docs/plans/base-boost.md`.

> **Актуальное на 27.12.2026 (007d; история - актуальное по 016 в конце файла, раздел «Итерация 016»):** радиус мира - пресеты 300 000 / 425 000 / 600 000 м, дефолт 425 000 (старые сейвы сохраняют свой радиус). `BoostManager.ApplyTurnCap`: каждый проход ставит `StoredBaseAngularVelocity * ActiveTurnRateFactor` от сохранённой ванильной базы (идемпотентно, мёртвая ветка восстановления удалена). `BoostGui` проверяет `NetManager` на null; `BoostPatches.AllowMPInput` postfix на момент 007d действовал только на `GlobalWarGameModeManager` (с 016 T05 `AllowInputPostfix` разрешает `MPBoostInput` в Career/Creative/GlobalWar, см. раздел «Итерация 016»). Ошибки сохранения настроек показываются игроку строкой `SettingsApplyError` (`SettingsApplyErrorFmt` для валидации). `NetManager == null` = одиночная игра. Факты итераций 006-010 - `docs/Tech_Mode.md` §12, `docs/Tech_Radar.md`, `docs/Tech_Sim.md`, `docs/Tech_World.md`.

## Что реализовано

- Лимиты мира: стена читает runtime-поле `GlobalWarWorld.WorldRadius` (2 замены `ldc.r4 100000f` -> `ldsfld` в `SimShipsManager.FixedUpdate` + 1 в `PathfinderState.IsPassable`, prefix `SimRoot.ClampWorldViewLoc` для камеры). Вне режима «Глобальная война» радиус 2 000 000 м; в режиме «Глобальная война» радиус из сейва (пресеты 300 000 / 425 000 / 600 000 м, дефолт 425 000; `GlobalWarStateRules.WorldRadiusPresets/DefaultWorldRadiusMeters`) ставится при new/load, postfix `GameModeManager.OnGameStarting` возвращает 2 000 000 для остальных режимов.
- Лимит скорости: `ShipPhysics.MaxAbsLinearVelocity = Infinity` (патч конструктора), `MaxBorders` ±500 в `mod/mod.rules` (1000x1000, `MaxDiagonalBorders` 2000x2000; действует и на NPC; лимиты, тестовый корабль `globalwar.heavy_grid` 2220 деталей и замеры - `docs/Tech_Grid.md`).
- Сверх-разгон (`BoostManager`, `BoostMath`, `BoostPatches`, `BoostGui`, `BoostNetwork`):
  - фазы: `Idle -> Charging (10 с) -> Active (без ограничения по времени) -> Recovery (7.5-15 с) -> Idle`; кулдауна нет;
  - тяга не умножается: `ThrustFactor = 1`, меняется только drag (`BoostDragSolver`); `DragLossFactor = 1 / target^3`, предельная скорость = обычная * target;
  - Charging: `target = 0.5`, drag x8, скорость падает к половине обычной;
  - Active: `target = Multiplier = clamp(5 * SizeScale(масса) + 1.0 * super_engine, 1, 10)`;
  - Recovery: активное торможение, скорость экспоненциально падает до 1% входной за `RecoveryDuration`; drag отключён (`DragLossFactor = 0`), тяга всех двигателей не применяется (prefix `boost.Thruster.ApplyForce` пропускает силу и расход топлива);
  - flight assist в Charging/Active: при наличии `MoveCommand` с точкой вектор скорости плавно доворачивается к цели (tau 0.35 с, не быстрее 1 рад/с) без изменения модуля скорости; убирает дрейф и спираль;
  - авто-торможение (`BoostAutoCancel.Decide`): в Charging/Active при `MoveCommand` с точкой и `dist <= max(arriveRadius, BrakeDistance(speed, RecoveryDuration))` вызывается `ForceRecovery` -> Recovery; порога выравнивания нет (цель внутри радиуса виража всё равно тормозит, иначе был бы вечный Active по орбите); Active в точке назначения на скорости <= 1 отменяется в Idle (`CancelToIdle`), Charging в этой точке продолжает зарядку (можно успеть дать новый приказ); без `MoveCommand` авто-отмена не срабатывает (ручной разгон с места после зарядки остаётся Active, отмена по K); K в Charging/Active включает Recovery (ручное торможение);
  - Recovery перекрывает тягу и drag: на каждом fixed tick задаётся `velocity = BrakeVelocity * exp(-rate * elapsed)` от момента входа в Recovery;
  - HUD: статус и полоса только в Charging (`РАЗГОН: ЗАРЯДКА N с`) и Recovery (`РАЗГОН: ТОРМОЖЕНИЕ N с`); в Active плашки нет (скорость и выбранная кнопка), в Idle скрыто; кнопка `.IsSelected` только в Charging/Active;
  - кнопка разгона: иконка `Resources/boost_icon.png` без тёмного фона (только голубые шевроны), тултип с названием и кратким описанием (`GlobalWar/BoostTooltip`, подстановка `Boost.Hotkey`, задан также в `InputDisabledText`) показывается при наведении всегда по явному требованию владельца 25.12.2026 (отменяет прежний инвариант «в Idle тултип пустой»);
  - клавиша K (`Boost.Hotkey`), B = редактор корабля; сверх-двигатель отключается через postfix `MinActivation`/`MaxActivation` = 0.
- Тепло и расплав сверх-разгона отключены и удалены из рантайма (отложенная идея). Уточнение 016 (T02): в `mod/ships/super_engine/super_engine.rules` у унаследованной детали остаются ванильные overclock heat-компоненты движка; это не тепло сверх-разгона, правила детали не менялись.
- Деталь `globalwar.super_engine`: наследует `base_med_part_terran_overclock.rules`, цена 60 steel / 40 coil / 10 tritanium / 5 hyperium, ThrusterForce 1500, MaxHealth 5000, ProhibitBelow 18.

## Числа и формулы

Значения по умолчанию (`BoostTuning` / `LimitsConfig`):

| Параметр | Значение |
|---|---|
| Радиус мира | вне GlobalWar 2 000 000; в GlobalWar из сейва: 300 000 / 425 000 / 600 000, дефолт 425 000 (в `globalwar.json` не хранится) |
| `Limits.ForceUnlimitedLinearVelocity` | true |
| `Boost.ChargeSeconds` | 10 |
| `Boost.BaseMultiplier` | 5 |
| `Boost.BonusPerSuperEngine` | 0.4 (до 01.01.2027 - 1.0) |
| `Boost.MaxMultiplier` | 7 (до 01.01.2027 - 10; 5 сверх-двигателей на малом корабле = x7) |
| `Boost.SmallShipMassTonnes` / `HugeShipMassTonnes` | 3000 / 30000 |
| `Boost.HugeShipSizeScale` | 0.5 |
| `Boost.ChargeMaxSpeedFactor` | 0.5 |
| `Boost.ActiveTurnRateFactor` | 0.25 |
| `Boost.RecoverySeconds` | 10 |
| `Boost.RecoverySmallScale` / `RecoveryHugeScale` | 0.75 / 1.5 |
| `Boost.Hotkey` | K |

Формулы:
- `SizeScale = 1.0 + (0.5 - 1.0) * normalizedSize(масса, 3000, 30000)` (1.0 до 3000 т, 0.5 от 30000 т, 0.75 при 16500 т).
- `RecoveryDuration = 10 * (0.75 + (1.5 - 0.75) * normalizedSize)` (7.5 с до 3000 т, 11.25 с при 16500 т, 15 с от 30000 т; Model-S 70.7 т -> 7.5 с).
- Recovery: `rate = -ln(0.01) / RecoveryDuration`; `speed(t) = v0 * exp(-rate * t)`; `BrakeDistance(v0) = v0 * 0.99 / rate`.
  - v0 = 500 м/с, T = 7.5 с: rate = 0.614 1/с, BrakeDistance = 806 м, остаток скорости 5 м/с.
  - v0 = 944 м/с, T = 7.5 с: BrakeDistance = 1522 м, остаток 9.4 м/с.
- `AutoBrakeLeadSeconds` удалён 25.12.2026 (лид задаётся `BrakeDistance`).

## Конфиг

- Файл: `Saved Games/Cosmoteer/<id>/Mods/globalwar/globalwar.json` (создаётся с дефолтами при первом запуске, настройка логируется в `global-war.log`).
- Правило: после удаления/переименования полей в `BoostConfig`/`LimitsConfig` удалить (или пересоздать) `globalwar.json`, иначе старые значения/поля остаются в профиле. Лишние старые свойства при десериализации игнорируются, но конфиг всё равно пересоздаётся начисто.
- 25.12.2026 после удаления `AutoBrakeLeadSeconds` профильный `globalwar.json` удалён и создан заново с дефолтами.
- 8.6a/8.6b (01.01.2027, итерации 032/033): конфиг v5 - секция `Tunnels` (`Enabled=true` по умолчанию, `SpeedMultiplier=10` в [1, 20], `CorridorRadiusMeters=2000` в [100, 50000], `TelemetryIntervalSeconds=1`, `GateUpkeepSuppliesPerHour=2` в [0, 1000], `ActivationCooldownSeconds=30` в [0, 3600], `MaxActiveTunnels=3` в [0, 4]); миграция v<5 включает `Enabled` (v4 spike false -> true), v<4 переводит старую пару `Boost (10, 1.0)` -> `(7, 0.4)` при `BaseMultiplier <= 7`; `AiBoostEnabled=true` только для v<2. Boost: `BaseMultiplier=5`, `BonusPerSuperEngine=0.4`, `MaxMultiplier=7` (x7). `BoostDragSolver` читает `TunnelManager.TryGetTunnelDrag(scale, superFactor)` O(1); `EffectiveDragLoss = 1/max(boostTarget, scale * superFactor)^3` в активном коридоре; `AlignTick` выравнивает скорость по оси; `BoostManager.Tick` перевязывает drag-солвер при пересоздании тела. Новые Harmony-патчи 31/32: `boost.Command.DecelDistance` (`Command.CalculateDecelerationDistance`, приоритет 500; 0 внутри активного коридора при цели > 5 км, только для линейного вызова) и `boost.Command.LinearSRA` (`Command.GetDesiredLinearSRA` prefix/postfix, флаг линейного вызова); всего `PATCHES applied=32 failed=0`. Подробности - `docs/Tech_Tunnels.md`.

## Проверено в игре 25.12.2026 (логи и скриншоты)

Лог мода: `Saved Games/Cosmoteer/76561199240971302/Mods/globalwar/global-war.log`.

- Загрузка мода (историческая сборка базы 18:11; актуальная 21:54 — 15 патчей, 42 теста, см. `docs/Tech_Mode.md` §9): `PATCH boost.Thruster.ApplyForce ok`, `PATCHES applied=14 failed=0`, `BOOT ok: all required patches applied` (18:11:48); 18:12:05 `GUI installed for CareerGameModeManager`; сейв загружен, игра без краша (`D:\Temp\gw_final.png`). Скриншот `D:\Temp\gw_tooltip3.png` (18:07, текст с тех пор не менялся): кнопка без тёмного фона, тултип «Сверх-разгон» с коротким описанием и подставленной горячей клавишей K.
- HUD и управление (сборка 17:19, проверено до фикса торможения): Idle - HUD пуст, Charging/Active/Recovery показывали статус и полосу без строк про щиты/оружие; K и кнопка включают разгон, B открывает редактор без toggle разгона, H очищает `MoveCommand`. С 18:47 плашка в Active скрыта (требование владельца 25.12.2026), кнопка в Active остаётся выбранной.
- Ускорение (Model-S, 70.7 т): обычный разгон 6.3 -> 67.0 м/с за ~0.97 с (~62 м/с^2), предельная скорость 125.8 м/с. Active x5: 46.8 -> 195.4 м/с за 1 с (dv 148.6), `thrustFactor=1 dragFactor=0.008` (17:28:26-27); старый билд с умножением тяги давал 23.1 -> 267.3 м/с (dv 244).
- Лимит скорости >600 м/с: 17:28:31 `LIMIT SPEED>600 v=601.1 phase=Active` (x5, super=0); со 2 сверх-двигателями (x7, m=7) пик 944.4 м/с в 17:39:32; `maxLinear=∞`.
- Сверх-двигатель в редакторе: 2 шт. на Model-S дают `plannedM=7 super=2 mass=70.7`.
- Q125 (8.5, `docs/Tech_Economy.md` §13): деталь доступна в редакторе всегда (дефолт A+D); в кампании покупка на станции фракции в среднем/позднем этапе при репутации >= 25 (`Friendly`) за `StrategyTuning.SuperEngineBasePrice` (25 000), продажа обратно 50% (12 500); владение - `CompanyState.SuperEnginesOwned`, сборка конвоя со `SuperEngine=true` тратит деталь.
- Q118 (8.5, `docs/Tech_Convoys.md` §11): флаг `ConvoyRecord.HasSuperEngine` на абстрактном конвое - ссылка на механику разгона 7.1/10.1, без дублирования группового разгона: скорость x2 (`ConvoySuperEngineSpeedMultiplier`), расход рейса x2 (`ConvoySuperEngineSupplyMultiplier`); физические корабли по-прежнему разгоняет `BoostManager` по деталям `super_engine` (AI-буст конвойных кораблей подавлен runtime, ручной допустим); `BoostMath`/`BoostManager`/`BoostConfig` не менялись.
- Максимальное удаление от центра в текущем логе (до фикса торможения): 49 276 м (17:29:20); `LIMIT DIST>100km` не проверен.
- Авто-торможение по старой формуле лида (до фикса 25.12.2026): 17:29:22 `dist=147 closing=20 lead=151` -> Recovery -> Idle с v=0 у цели; 17:38:26 `dist=1285 closing=172 lead=1287` -> Recovery -> остановка в точке (17:38:44). Новая формула (`BrakeDistance` без порога выравнивания) в полёте не проверялась по указанию владельца 17:43: «в игре это проверять не надо, только на краши проверяй».
- Сборка 25.12.2026 18:47 (скрыта плашка Active, удалён неиспользуемый ключ `BoostActive`; до этого 18:11: drag 0 в Recovery, пропуск `Thruster.ApplyForce` в Recovery, `BoostAutoCancel.Decide` без авто-отмены ручного разгона без MoveCommand, `CancelToIdle` для Active в точке назначения, тултип с `{0}` и `InputDisabledText`) загрузилась без крашей: 18:47:54 `PATCHES applied=14 failed=0`, `BOOT ok`, 18:48:12 `GUI installed for CareerGameModeManager`, сейв загружен (`D:\Temp\gw_hud_nobanner.png`); тесты 14/14. Прежние ошибки `BOOST tick error: Collection was modified` (15:13-15:15) в текущей сборке не воспроизводятся.

## Не проверено

- Новая логика торможения и flight assist в полёте: прямой полёт к точке без дрейфа/спирали; торможение у цели и остановка в радиусе прибытия; ручное торможение K без `MoveCommand`; повторный запуск после Recovery без кулдауна. Проверяет владелец по чеклисту ниже (по договорённости в игре это делает владелец, агент проверяет только краши).
- `LIMIT DIST>100km`: полёт за 100 км от центра, камера (`ClampWorldViewLoc`), pathfinder (`IsPassable`), возврат.
- Срыв зарядки уроном (`BOOST charge cancelled by damage`): проверен 31.12.2026 (7.8, итерация 026, см. ниже).
- `super_engine` save/load: сохранение/загрузка корабля и игры с деталью; точный текст/поведение сейва без мода.
- Потолок x10 (нужно 5 сверх-двигателей при массе <= 3000 т) проверен 31.12.2026 (7.8, `globalwar.boost_probe`, 106.7 т, m=10) - исторический замер до решения B+C; с 01.01.2027 потолок буста x7 (`MaxMultiplier=7`, `BonusPerSuperEngine=0.4`), поведение на крупных кораблях - только формулы/тесты `BoostMathTests`.
- Кооп 2-4, реальный кооп 2 ПК (стоп-гейт G1, Этап 2).

## Чеклист владельцу в игре

1. Выбрать корабль, правый клик по точке далеко впереди, нажать K (или кнопку): дождаться Charging -> Active; проверить, что корабль идёт прямо к точке, не дрейфует и не закручивается; в Active плашки нет, кнопка разгона остаётся выбранной.
2. На подлёте к точке: должен начаться Recovery, корабль должен затормозить у цели и остановиться в её районе (лёгкий остаток скорости в конце торможения гасит обычный автопилот).
3. Во время Active нажать K: корабль должен плавно затормозить по прямой до почти нуля за время Recovery.
4. Проверить тултип кнопки разгона (наведение): название «Сверх-разгон» и описание; тёмного фона у иконки нет; тултип виден и без выбранного корабля.
5. Проверить повторный запуск разгона сразу после Recovery (кулдауна нет) и HUD: в Idle надписей нет.
6. Проверить отмену без зависания: точка назначения в текущей позиции, нажать K; после зарядки Active должен сам сняться в Idle, щиты и оружие снова работают.
7. Ручной разгон с места без приказа: нажать K; после зарядки Active должен остаться (не сниматься), отмена по K.

## Ограничения и известные краевые случаи

- Авто-торможение работает только при `Commands.CurConfirmedCommand is MoveCommand` с `Location`; ручной полёт без приказа не тормозит и не отменяется автоматически (отмена по K).
- Если новая цель ближе тормозного пути на сверх-скорости или сбоку/сзади (в том числе скорость направлена от цели), Recovery всё равно начнётся по достижении `BrakeDistance`: корабль затормозит по текущему направлению и может проскочить цель; после Recovery обычный автопилот возвращает его к точке. Вечного Active по орбите нет.
- Торможение перекрывает `LinearVelocity` каждый fixed tick; drag в Recovery отключён, thrusters пропускают `ApplyForce`; точность остановки в пределах шага симуляции (~0.5% тормозного пути) плюс остаток 1% скорости, который гасит обычный автопилот.
- Контакт/столкновение во время Recovery: присваивание скорости по кривой перекрывает отклик контакта в пределах тика, корабль может продолжать давить в препятствие до конца Recovery (краевой случай, не проверялся).
- Flight assist меняет только вектор скорости, не ориентацию корпуса; поворот корпуса ограничен `ActiveTurnRateFactor = 0.25` в Active.
- После удаления/переименования полей конфига удалять `globalwar.json`.

## Отложенные идеи (только с отдельного одобрения владельца)

- Тепло/расплав сверх-разгона: отключено и удалено из рантайма (раздел 4 roadmap).
- Q121: энергия в двигатели усиливает разгон.
- Q115/Q116: визуал и звук сверх-разгона (пост-шейдер/частицы/шлейф, спайк feasibility + фоллбэк).
- Q113: ИИ использует разгон только для отхода/перемещения вне боя.

## Итерация 015 (27.12.2026): буст AI/снимки, приоритеты Harmony, конфиг v2, настройки Radar

- H6-1: `BoostAiPolicy` (Core-тесты в `BoostMathTests`): в бою AI-разгон не стартует, активный прерывается, требуется `MoveCommand.Location`. API: `BoostManager.TryStartAiBoost(Ship, bool inCombat, double now)`, `NotifyAiCombat(Ship, double now)`, `CancelAiBoost(Ship, double now)`; `Tick` обходит только существующие `States` и чистит disposed; `AttackCommand`/`MoveCommand` без `Location` принудительно переводят в Idle (лог) вместо зависания в Active; ручной boost без команды не меняется; recovery-механика игрока не менялась; флаг `Boost.AiBoostEnabled`.
- H6-3: `ShipBoostState` снимает ресурсы щитов (`ArcShield.ResourceStorage.Resources`) при входе в Charging до `ZeroShields`; обычный Idle по-прежнему обнуляет щиты (контракт «ценой щитов и оружия»); принудительное снятие только для снимка/AI-отмены: `BoostManager.PrepareForSnapshot(Ship, now)` - `ForceIdle -> SyncPhase -> восстановление щитов` (`BOOST snapshot cancel ship=...`), вызывается перед `EncodeShipState`/дематериализацией и перед сохранением (`PrepareBoostSnapshotsForSave`). Буст не сериализуется.
- H6-4: приоритеты 0Harmony 2 (большее число выполняется раньше), все 18 точек, включая прямые `harmony.Patch`: `strategy.GameSaveHandler.TrySaveAsAsync` 750; `Limits` 5 точек (`SimShipsManager.FixedUpdate`, `PathfinderState.IsPassable`, `SimRoot.ClampWorldViewLoc`, `ShipPhysics.ctor`, `GameModeManager.OnGameStarting`) 700; `boost.SimRoot.FixedUpdate`, `BoostGui.CreateModeSpecificGui`, `WarMapPatches.OnToggleMapClicked` 600; `boost.GameModeManager.AllowMPInput` 590; `strategy.GameModeManager.AllowMPInput` 580; системы буста (`Thruster.Force/MinActivation/MaxActivation/ApplyForce`, `Weapon.HasPermissionToFire`, `ArcShield.ValidateShieldHit`, `Part.OnHealthChanged`) 500. Резерв <400: с 30.12.2026 (020/7.2) занят 340/330/320 (жар 4, оружие 7 после ревью/sight, визуал 1; `docs/Tech_Combat.md`), остаток под ИИ 7.5.
- H6-5: `GlobalWarGameModeManager.Dispose` очищает `Active`. H6-6: `MPStrategyInputV1.Execute` проверяет `playerIndex>=0`, `MessengerID`, `MessageType` из whitelist (`STRAT net rejected reason=...`); полная синхронизация - этап 13. H6-9: `BoostPatches.SimTickPostfix` логирует первые 5 ошибок тика, далее каждую 100-ю и итог `BOOST tick errors total=N suppressed=M`.
- H6-8/I4-minor: `GlobalWarConfig` v2 (`CurrentConfigVersion=2`, `Boost.AiBoostEnabled` default true, миграция 0/1->2, валидация 0..2); в GUI настроек секция Radar (`RwrMinAlpha` 0.2..1, `ModeHotkey`/`PassiveHotkey` с `RadarHotkey.IsValid`) и чекбокс AI; `ApplyLiveConfig` применяет `BoostManager`/`RadarRuntime`/`Limits.Configure` (`RequiresRestart` только для `ForceUnlimitedLinearVelocity`). Строки ru/en: паритет ключей сохранён (проверено тестом/ревью).
- Карта войны (H4-M3/H4-m3/I4-major хвост): статический слой кэша без `strategyHash`, но с `VisibilityHash`; динамический слой (контроль/владение/станции) перестраивается по `strategyHash`, кводы только изменившихся hex; `RebuildInspector` и `VisibilityHash` не чаще раза в 0.25 с логического времени; `MapSelectionInfo.StrategyControl` для владельца 2..5 отдаёт 100% владельца.


## Итерация 016 (28.12.2026): буст, настройки, патчи

- T05: `BoostPatches.AllowInputPostfix` разрешает `MPBoostInput` для `CareerGameModeManager`/`CreativeGameModeManager`/`GlobalWarGameModeManager` (транспорт G1 снова работает в SP и MP Career/Creative; стратегический вход остаётся только в Global War). `StrategyAllowInputPostfix` без изменений. Creative по умолчанию: у всех людей (SP и MP) `LocalPlayerIndex = -4` (`GetInitHumanPlayerIndex`), а корабли несут `Metadata.PlayerIndex = 0` (`PlaceShipState`/`NewShipState`), поэтому владение/авторизация в Creative идут через `BoostNetRules.IsShipAuthorizedForBoost`/`IsOwnedByLocal` -> `CommandManager.IsCommandableBy(-4)` (ваниль разрешает любой корабль); `-4` принимается только в `CreativeGameModeManager`, неизвестный `-5` (наблюдатель/чужой) отклоняется. В MP наблюдатель берёт observer-index, `TryGetHumanPlayerIndex` его не находит, GUI буста ему не ставится. G1 подтверждён владельцем 25.12.2026 на сборке с 14 патчами; на 18 патчах не перепроверялся.
- T03: в фазе Active `BoostManager.Tick` каждый тик пере-применяет идемпотентный `ApplyTurnCap` (кап выводится из сохранённого ванильного `StoredBaseAngularVelocity`), внешний сброс `MaxAbsAngularVelocity` лечится сам.
- T06/T09/T10: payload `MPBoostInput` - JSON `{"sig":"...","ids":[...]}`; подпись `BoostNetRules.Signature(BoostTuning)` (FNV-1a по всем полям кроме Hotkey); лимиты 256 id / 4096 символов, дедуп, отказ с логом `BOOST net rejected reason=...` (`sender`, `invalid-payload`, `tuning-mismatch`, `input-sender`, `input-player-index`); парсер вынесен в чистый `BoostNetRules.cs` (линкуется в тесты).
- T08: `AllowInputPostfix` в SP принимает локальный вход как есть (`BaseSPManager` передаёт `MessengerID.Zero`/`IsMultiplayer=false`, в Creative индекс `-4`), в MP - `TryGetHumanPlayerIndex(sourcePlayerID) == sourcePlayerIndex` и `sourcePlayerIndex >= 0` (кроме Creative sentinel `-4`). `MPStrategyInputV1.Execute` дополнительно требует совпадение отправителя и `Seq >= 0`.
- T13: `GlobalWarConfigIO.LoadInternal(out migrated)`; `LoadOrCreate` сохраняет мигрированный конфиг (v0/v1 -> v2) один раз атомарно; `Load` на отсутствующем файле бросает `FileNotFoundException` как раньше.
- T14: локализованные ошибки настроек: `SettingsLoadError` (ошибка загрузки/разбора), `SettingsInvalidGeneric` (ошибки валидации черновика), `SettingsMultiplayerLocked` (живое применение в MP запрещено, запись не выполняется); сырой текст и детали - только в лог. `SettingsInvalidFmt`/`SettingsApplyError` остаются в строках (исторический шаблон/ошибка сохранения).
- T31: `SavePreparePrefix(..., ref Task<bool> __result)` пропускает подготовку при `IsGameSavingBlocked`/`IsSavingAsync`/`!AllowSaveGame` (оригинал сам покажет отказ), при исключении логирует `STRAT cache fail (save aborted)`, инвалидирует кэш (`InvalidateSaveCache`) и возвращает `__result = Task.FromResult(false)` без падения `QuickSave`/`AutoSave`; прямой `SaveTo` (краш-репорт/фидбек/ресинк) по-прежнему использует последний валидный кэш. В MP снимки буста при сохранении не снимаются.
- T51: `Part.OnHealthChanged` prefix пишет источник последнего урона в `DamageAttribution` (`Sim.CurrentActionSourcePlayer.PlayerId`); `SyncRegistry` пишет `AttackedFaction` только если локальный игрок нанёс последний урон.
- T60: при `report.Failures > 0` `ModEntry` вызывает `harmony.UnpatchAll("globalwar.cosmoteer_mod")` перед исключением (откат частичных патчей).
- T64: удалены мёртвые поля `_tickErrorsLogged/_tickErrorsSuppressed`, `Limit.ReplacedWallConstants`, `ShipBoostState.StoredMaxAngularVelocity`.
- T73: `BoostGui` подписан на `Strings.LanguageLoaded` через `WeakEventHandler.SubscribeStatic` (синглтон-слушатель, без захвата GUI) -> `RefreshHotkey()`.
- На 28.12.2026 (016): 18 Harmony-целей (новых нет), `PATCHES applied=18 failed=0`, 421/421 тестов; на 29.12.2026 (017/018): те же 18 целей, 458/458 тестов; на 30.12.2026 (020/7.2): 30 Harmony-целей (+12 бой/жар/визуал/обзор, после ревью), `PATCHES applied=30 failed=0`, 498/498 тестов; после багфикса 7.1/7.2 (30.12.2026): те же 30 целей, 514/514 тестов, 50 ч `stateHash=f25168f0ecb7b5a2`; после 7.3 (021, giant-рудные астероиды 500+ тайлов, итерация 021): те же 30 Harmony-целей (новых нет), 531/531 тестов, 50 ч `stateHash=f25168f0ecb7b5a2` (Core layout не использует), новые правила `mod/ships/giant_asteroid` + `mod/doodads/giants` (факты - `docs/Tech_World.md` §Итерация 021).

## Итерация 020 (30.12.2026, 7.2): порядок патчей и среда боя

- Факты/числа/правила - `docs/Tech_Combat.md`; аудит - `specs/019-stage7/7.2-combat/audit.md`. Core `CombatRules`, Harmony `CombatPatches`/`CombatRuntime`, rules `mod/mod.rules`.
- Таблица «Порядок патчей» (0Harmony 2, большее число раньше; всего 30 целей, fail-closed `PatchReport`):

| Priority | Группа | Цели |
|---|---|---|
| 750 | сохранение (018) | `strategy.GameSaveHandler.TrySaveAsAsync` (1) |
| 700 | лимиты (015) | `SimShipsManager.FixedUpdate`, `PathfinderState.IsPassable`, `SimRoot.ClampWorldViewLoc`, `ShipPhysics.ctor`, `GameModeManager.OnGameStarting` (5) |
| 600 | буст/GUI/карта (015) | `boost.SimRoot.FixedUpdate`, `BoostGui.CreateModeSpecificGui`, `WarMapPatches.OnToggleMapClicked` (3) |
| 590/580 | MP input (015) | `boost.GameModeManager.AllowMPInput`, `strategy.GameModeManager.AllowMPInput` (2) |
| 500 | системы буста (015) | `Thruster.Force/MinActivation/MaxActivation/ApplyForce`, `Weapon.HasPermissionToFire`, `ArcShield.ValidateShieldHit`, `Part.OnHealthChanged` (7) |
| 340 | жар 7.2 (020) | `combat.sun.ProximityFixedUpdate`, `ProximityDraw`, `ProximityMinimap`, `ProximityRenderCircle` (4) |
| 330 | оружие 7.2 (020) | `combat.weapon.BulletOrigin`, `MultiHitEffectScale`, `HitShieldPooled`, `MediaIntensity`, `ClampRangeToWeaponCoverage`, `BeamGetRangeT`, `SensorSightRadius` (7) |
| 320 | визуал 7.2 (020) | `combat.weapon.BulletSpriteDraw` (1) |

- Итог 020 (после правок ревью): 498/498 тестов, `PATCHES applied=30 failed=0`, 50 ч `stateHash=60a271252146656e` `DETERMINISM ok` `invariants=0`, чистый смоук 30/0 + `STRAT blueprints ok=44 missing=0`, dev-зонд удалён. Ванильный обзор ~410 м закрыт постфиксом `combat.weapon.SensorSightRadius` (x4; после багфикса 30.12.2026 - глобально во всех режимах вместе с rules x4, см. `Tech_Combat.md`); повторный бой 10v10 после него не перезапускался.
- Багфикс 7.1/7.2 (30.12.2026, 12 багхантеров, `specs/019-stage7/bughunt-7.1-7.2/`): исправлены sight x4 (глобально), утечка visual-эффекта жара вне 30 км, fail-closed runtime-ошибки жара, солнце-безопасная раскладка мира/стратегии (HomeSpawn/точки/поля/станции/флоты/конвои вне 30 км, fallback пиратских баз на 100k, heat-push+overlap в `StrategyAdapter.CreateShip`), `Crew` default -1 с валидатором `<-1`, `BeamRangeT(NaN)=1`, кэш ID falloff/снимок `MaxRange`, скрипты install/build/prepare (чистка payload, все top-level ассеты, проверка до очистки, portable профиль), тесты/доки. Лимиты вне GW (стена 2M, скорость Infinity) и `MaxBorders` (только наследующие `base_ship.rules`) - принятое глобальное поведение, задокументировано. Новые числа/хеши - в `7.2-combat`/`bughunt-7.1-7.2/audit.md`.

## Итерация 026 (31.12.2026, 7.8): потолок x10, логи буста и конвоев ИИ в игре

- x10 проверен в игре: тестовый чертёж `globalwar.boost_probe` (`mod/ships/boost_probe/`, генератор `scripts/build_boost_probe_ship.py`: `Model-L` + 5 `globalwar.super_engine` + 1 `cosmoteer.shield_gen_small` + structure-подложка, 54 детали), масса 106.7 т (<=3000 т) -> `BOOST toggle ... plannedM=10 super=5 mass=106,7` и `BOOST ship=... Idle->Charging m=10 super=5`; ванильный `Model-S` (65.7 т, 0 сверх-двигателей) -> `plannedM=5 super=0` (`m=5`). В Charging/Active/Recovery `SystemsEnabled=false`, `Weapon.HasPermissionToFire()=0`, `ArcShield.ValidateShieldHit()=false` (лог `SCENE boost ... systems=0 shieldHit=0 weaponFire=0`); до старта в Idle щит заряжен (`shields=6000`), после Recovery->Idle системы снова включены. Детали и логи - `docs/Tech_Combat.md` §7.8, `specs/019-stage7/7.8-mvp/audit.md`.
- Срыв зарядки уроном проверен: `BOOST charge cancelled by damage ship=... phase=Charging` + `Charging->Recovery` (корабль с 5 сверх-двигателями в 0.8 км от флотов B, hp 0.998/1.000). Строка добавлена в `BoostManager.OnPartDamaged` (human, только Charging; поведение не изменилось).
- ИИ (Q113): добавлены логи `BOOST ai start ship=... -> Charging plannedM=...` в `TryStartAiBoost` и `BOOST ai cancel ship=... phase=... reason=...` для AI-стартовавших в `ForceCancelToIdle` (раньше писались только для human). В игре: `mvpai` - `BOOST ai start ... plannedM=5` за 30 км до врага, `BOOST ai cancel ... phase=Active reason=combat` при сближении до 30 км (`HasHostileNearby`), после контакта активных AI-бустов 0.
- QuickSave/QuickLoad в середине боя с активным бустом: `BOOST snapshot cancel` перед снимком, после загрузки буст `Idle` (не сериализуется, `PrepareBoostSnapshotsForSave`), сцена/сейв без дублей (`STRAT adopt tagged=20 stale=0` в момент боя, `tagged=83 stale=0` в штатном сейве).
- `BoostMathTests`: добавлены границы `ComputeMultiplier(5, 3000)=10`, `(0, 3000)=5`, `(5, 3001)<10`; `BoostProbeBlueprintTests` проверяет регистрацию чертежа, meta/hash и whitelist `build.ps1`.
