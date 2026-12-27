# 013-08: iceman — непокрытые Core-модули (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only. Волна 2.

Прочитано: `StrategyProtocol.cs`, `StrategyHash.cs`, `StrategyEventText.cs`, `AutoBattle.cs`, `StrategyMaterializationPlanner.cs`, `StrategyLifecycleRules.cs`, `StrategyTuning.cs`, `StrategyInitializer.cs`, `StrategyRecords.cs`; `WorldRadarSources.cs`, `RadarGeometry.cs`; `StrategyTests.cs`, `StrategyLifecycleTests.cs`, `RadarTests.cs`; `SimHarness/Program.cs`; `docs/Tech_Sim.md`, `docs/Tech_War.md`.

## Находки (по убыванию)

- [major] `Strategy/AutoBattle.cs:41-45,103-137` — NaN в `ShipRecord.HealthFraction` не гасится (`Math.Clamp(NaN,0,1)` в .NET даёт NaN) => `RawStrength/strengthA` становятся NaN, `strengthA>=strengthB` ложно, победитель/потери/урон NaN, состояние портится; в контакте это уже не отфильтруется. Фикс: `float health = float.IsFinite(ship.HealthFraction) ? Math.Clamp(ship.HealthFraction,0f,1f) : 0f;` и guard `float.IsFinite(rawA/rawB)`.
- [major] `Strategy/StrategyInitializer.cs:199-239,171-176` — при `world.AsteroidFields.Count == 0` падает `% 0`/`NextInt(0,0)`: mining-конвой берёт поле (`199`), пиратский флот индексирует `fieldOrder[(i+PirateBases)%fieldOrder.Count]` и базу `pirateBases[i % pirateBases.Count]` (`231-239`). На обычном мире не бьёт, но `Create(seed,radius,world)` падает на валидной модели без полей. Фикс: ранний fallback (пропустить mining/pirates или назначить home-станцию) при `Count==0`.
- [major] `Strategy/StrategyProtocol.cs:88-129` + отсутствие в кодовой базе `BuildDelta/ApplyDelta` (поиск по `src/**.cs` пуст) — дельта-контракт незавершён: `ValidateDelta` проверяет только envelope (seq/base/null/пустой Json), но не `Tick>=0`, не `Seq>BaseSeq` отдельно, не валидность enum `Op/EntityKind`, не `Id>=0`, не размер/дубли ops; snapshot/delta не версионируют stage-6 поля, а применения дельт нет. Риск: при реализации MP-sync (этап 13) некорректная/подделанная дельта пройдёт валидацию. Фикс: добавить проверки `delta.Tick>=0 && delta.Seq>=0 && delta.BaseSeq>=0 && Enum.IsDefined(op.Op/EntityKind) && op.Id>=0`, лимит ops, тесты null/undefined-enum/negative.
- [minor] `Strategy/StrategyProtocol.cs:67-86` — `CanApply` возвращает `true` для host/client валидных случаев, но оставляет `reason=NotHost` (значение по умолчанию) и для host-не-Ack/Reject задаёт reason дважды; вызывающий, логируя reason при `true`, получит ложный `NotHost`. Фикс: выставлять reason только на отказе, при успехе `reason=default`.
- [minor] `Strategy/StrategySim.cs:957-1005` — `NotifyShipLost(..., long tick, ...)` игнорирует параметр `tick` и пишет/эмитит через `state.Tick`/`AddEvent`. Сейчас это совпадает с вызывающим рантаймом (док `Tech_Sim.md` §13 это фиксирует), но API вводит в заблуждение и сломается при вызове с историческим tick. Фикс: использовать `AddEventAt(state,tick,...)` или удалить параметр.
- [minor] `Strategy/MaterializationPlanner.cs:43-140` — нет валидации `r.ShipCount < 0` и нет верхней границы `shipBudget` (только `<0` throw). Отрицательный `ShipCount` ломает бюджет (`pinnedShips/total` уходит в минус), огромный бюджет/отрицательные записи молча дают неверный план. Фикс: `if (r.ShipCount < 0) throw ...` или `continue`.
- [minor] `Strategy/StrategyHash.cs:11-32` — `Deserialize` принимает `AllowTrailingCommas/Skip comments` и не проверяет неизвестные поля; не баг хэша, но `CanonicalJson`/`Deserialize` не симметричны по строгости. Риск низкий.

## SimHarness.Validate НЕ ловит (но мог бы)

- Нет проверки `fleet.LastResupplyEventTick < 0` (есть в `GlobalWarState.ValidateStrategy`, нет в `SimHarness/Program.cs:412-470`).
- Нет проверки enum-валидности (`FleetKind/State`, `ConvoyKind/State`, `ShipRole/Class`), `ship.Crew < 0`, `ship.HealthFraction > 1` для convoy-ветки, `ship.StateBytesVersion` 0..2, null-списков `Ships/Cargo/Inventory`.
- Нет проверки ссылок `fleet.HomeStationId`/`convoy.From/ToStationId/FieldId` существуют, `Defense <= MaxStationDefense`/тюнинг-диапазонов/`War.WinnerFactionId` валидности/репутация содержит все фракции.
- Нет прямого `HashSet<int> shipIds` на глобальные дубли shipId между fleet/convoy.

## Дешёвые улучшения

- [+20 строк, высокий эффект] В `AutoBattle.RawStrength/Resolve` нормализовать NaN/Inf health+supply и NaN strength + тест `NaN health does not poison battle`.
- [+25 строк, высокий эффект] В `StrategyAuthority.ValidateDelta` валидировать tick/seq/id/enum/лимит ops; в `StrategyProtocol` проверять `ProtocolVersion` при deserialize snapshot; 4-5 unit-тестов (`Protocol_*`).
- [+15 строк, средний] В `SimHarness.Validate` добавить `LastResupplyEventTick<0`, convoy `HealthFraction>1`, crew<0, enum checks, home/from/to station refs.
- [+10 строк, средний] `StrategyInitializer.Create`: guard `world.AsteroidFields.Count==0` + тест на пустые поля.
- [+10 строк, низкий] `StrategyMaterializationPlanner.Plan`: отклонять `ShipCount<0`; в `CanApply` не затирать reason при успехе.

## Docs vs код

- `docs/Tech_War.md` §13 отмечает, что delta не выражает `Factions/War/Tuning/News` (этап 13) — совпадает; `Tech_Sim.md` §13 про `NotifyShipLost` — совпадает (параметр `tick` мёртвый). Остальные проверенные обещания (cooldown 1800, hash-grid, pinned не автобоится, PendingPairs cleanup, EventCapacity 256) коду соответствуют.
