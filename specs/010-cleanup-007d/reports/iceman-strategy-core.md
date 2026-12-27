# Iceman audit - Strategy Core (006/007d)

Область: `src/GlobalWar.Core/Strategy/*`, `tests/GlobalWar.Tests/StrategyTests.cs`, `tests/GlobalWar.SimHarness/Program.cs`, `docs/Tech_Sim.md`, `docs/Tech_Perf.md`. Код/доки не менялись.

| severity | path:line | issue | fix |
|---|---|---|---|
| medium | `src/GlobalWar.Core/Strategy/StrategySim.cs:538` / `StrategyRecords.cs:60` | `BattlePendingReal` эмитится, а `StationResupplied` только объявлен в enum/строках и нигде не эмитится (есть и в плане 008 как «не эмитится»). | Эмитить событие при фактическом снабжении у станции (с rate-limit) или убрать из контракта/доков до этапа 8. |
| medium | `src/GlobalWar.Core/Strategy/StrategySim.cs:608-626` | `RecordSectorBattle` всегда ставит `OwnerFactionId = winnerFaction` и молча выходит, если сектор не найден; владение/спор не считается, победитель-пират/торговец тоже становится «владельцем». | Явно определить правило владения (контроль/нейтрал) и логировать/считать miss сектора; не назначать владельца вне коалиций без правила. |
| medium | `src/CosmoteerGlobalWar/GlobalWarState.cs:175-340` | `ValidateStrategy` не проверяет `PendingPairs` (формат/ссылки/дубли), `NextBattleTick < 0`, диапазоны enum, `StateBytesVersion`/`StateBytes` payload, `Next*Id` против фактических max id fleet/convoy/station отдельно (проверка есть, но ship-id сравнивается с nextFleetId и т.п. — ложная связь типов). | Валидировать пары (`F/C:id:F/C:id`, существование, порядок, уникальность), неотрицательные cooldown/версии, допустимые enum, и сравнивать каждый `Next*Id` со своим max. |
| low | `src/GlobalWar.Core/Strategy/StrategySim.cs:276-323` | `ConvoyKind.Trade/Mining` реализованы минимально: Trade грузит 2 фикс. товара по id, Mining конвертирует ore только в `iron`, `ConvoyState.Raided` никогда не ставится, retreat конвоя = `Returning` без события/потерь груза. | Для этапа 5 ок как скелет; для 6/8 — добавить таблицу товаров/целей, состояние Raided при потере, сброс/потерю груза и событие. |
| low | `src/GlobalWar.Core/Strategy/StrategySim.cs:170-223` | `FleetState.Retreat/Patrol` есть, но `Fleet.RetreatTicks/StateTicks` не используются; патрульный рывок раз в 300 тиков по `(tick+id)%300`, что даёт синхронные «пульсы». | Либо использовать счётчики/джиттер от seed, либо удалить мёртвые поля до этапа 7. |
| low | `tests/GlobalWar.SimHarness/Program.cs:118-210` | Harness валидирует NaN/negative/outside, но не проверяет инварианты: пустые записи, дубли/refs id, PendingPairs, EventId/Capacity/order, NextBattleTick, StateBytes, sector ownership/count, детерминизм повторного прогона/хэш. | Добавить проверки инвариантов StrategyState + второй прогон с тем же seed и сравнение `stateHash`/счётчиков. |
| low | `tests/GlobalWar.SimHarness/Program.cs:212-260` | `TrimRecords --records` обрезает ships у одной записи и не пересчитывает `Next*Id`/события/пары; может дать непредставительный state (но сим его почистит). | После trim нормализовать ids/пары/счётчики или документировать как «только perf smoke». |
| info | `src/GlobalWar.Core/Strategy/StrategyProtocol.cs:96-149` | Кооп-скелет есть (snapshot/delta/ack/reject, authority, валидация base/seq/null), но нет apply/diff, нет проверки enum-значений и дубликатов ops; это соответствует этапу 13, не этапу 5. | Оставить как контракт; на этапе 13 добавить apply + строгую схему/enum validation. |

## Недоделанные механики (оценка объёма)
- StationResupplied/станции/верфи как игровые механики — **M/L** (сейчас только данные/производство; нет постройки, ремонта дока, UI, событий). 
- Convoy Raided/Trade economy/Mining delivery loop — **M** (движение есть, нет экономики, потерь груза, состояния Raided). 
- Retreat/Patrol глубина (поведение, цели, рассредоточение) — **S/M** (базовая логика есть, мёртвые счётчики/пульс). 
- BattlePendingReal → реальный бой — **L** (событие есть, бой/материализация/результат — этап 7). 
- StrategyProtocol/кооп sync — **L** (контракт есть, нет apply/snapshot stream/конфликтов). 
- StateBytes round-trip валидация/миграция версий — **S** (v2 gzip есть в адаптере, валидация payload/версии в state отсутствует).

## Quick wins
- `StrategySim.cs`: эмитить `StationResupplied` при `ResupplyAndRepair` > порога (1-5 строк) или удалить мёртвый enum-use из ожиданий.
- `GlobalWarState.ValidateStrategy`: проверка `PendingPairs` формата/refs + `NextBattleTick >= 0` + `StateBytesVersion is 0/1/2` (≈10-20 строк).
- `StrategySim.RecordSectorBattle`: не перетирать owner, если `winnerFaction` вне 0/1, или задокументировать правило (1 строка условия).
- `SimHarness`: второй детерминированный прогон того же seed и сравнение hash (≈10 строк) + проверка `pending/events/nextBattleTick` в `Validate`.
- `StrategyTests`: тест на `EventCapacity` trim и на «StationResupplied не теряется/не эмитится» (фиксирует контракт).
