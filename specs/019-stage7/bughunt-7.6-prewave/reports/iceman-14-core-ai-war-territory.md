# Bughunt 7.6 prewave: core AI / war / territory / factions

Модель: `opencode-go/iceman-contributor-free`. База фактов: `b696ce8` (`git show b696ce8:<path>`), рабочее дерево игнорировалось. Область: `StrategicAI.cs`, `War/WarState.cs`, `Territory/TerritoryState.cs`, `Factions/FactionModel.cs`. Сверено с `specs/019-stage7/bughunt-7.5/audit.md` и `reports/INDEX.md` (дубликаты 7.5/11-1, prewave ConvertToPirates не поднимал этот scope-баг).

## Итог

- blocker: 0
- major: 1
- minor: 4
- quickwin: 0
- nit: 0

## Находки

[major] [src/GlobalWar.Core/War/WarState.cs:425-446] — при капитуляции ретаргет endpoint'ов конвоя применяется ко всем non-pinned конвоям и всегда выбирает пиратскую станцию (`NearestLivingStation(pirateStations, ...)`), хотя должен касаться только конвоев, ставших/оставшихся пиратскими. → На капитуляции любой не-pinned конвой победителя/торговцев/добытчиков/наёмников с невалидным endpoint (уничтоженная/пропавшая/чужая станция) будет тихо перенаправлен на пиратскую станцию; конвой начнёт ездить в чужую фракцию (невалидная логистика/зацикливание ожиданий по смыслу владельца). → Ограничить блок валидации/ретаргета условием `if (convoy.FactionId == FactionModel.Pirates) { ... }` после строки конверсии `convoy.FactionId = FactionModel.Pirates` для loser-конвоев. → Риск низкий: сужает область до intended prewave-фикса (iceman-01/02) и до реально пиратских конвоев. → Проверка: код (reviewer CONFIRMED). Гипотеза по частоте — зависит от наличия невалидного endpoint в момент капитуляции.

[minor] [src/GlobalWar.Core/War/WarState.cs:389-398] — ретаргет home флота выполняется только когда home-запись найдена, но невалидна; отсутствующая запись (`TryGetValue == false`) не ретаргетится, в отличие от конвойного блока (там missing считается невалидным). → Конвертированный в пиратов non-pinned loser-флот с dangling `HomeStationId` (записи нет в `stationById`) сохранит мусорный home; ресапплай/привязка будут работать как "дом не найден" до других механизмов, но поведение расходится с конвоями и оставляет битую ссылку. → Заменить условие на `if (!stationById.TryGetValue(fleet.HomeStationId, out StationRecord? home) || home.FactionId != fleet.FactionId || home.DestroyedAtTick > 0 || home.Health <= 0f) { retarget }`. → Риск низкий. → Проверка: код (reviewer CONFIRMED).

[minor] [src/GlobalWar.Core/AI/StrategicAI.cs:52-66] — при `!hostileToPlayer` StrategicAI сбрасывает `HuntPlayer`-флоты в Patrol и чистит target/order без проверки `InPendingPair`. Аналогично в [src/GlobalWar.Core/War/WarState.cs:303-317] (winner hunters после капитуляции) и [src/GlobalWar.Core/War/WarState.cs:374-386] (pinned loser fleets в ConvertToPirates). → Если охотник уже в реальной pending-паре в момент потери враждебности/капитуляции, стратегический приказ сбрасывается до Patrol/без цели, пока pending-пара ещё существует; возможен рассинхрон стратегического состояния и реального боя (особенно для pinned/materialized). → Перед сбросом пропускать флоты в pending-паре (`FleetCommandRules.IsUnitInPendingPair`) либо чистить только HuntPlayer-флаг, не трогая State/Target пока пара активна. → Риск средний: нужна сверка с жизненным циклом pending-pair/resolution. → Проверка: код (reviewer CONFIRMED кодовый факт); runtime-риск гипотеза.

[minor] [src/GlobalWar.Core/Territory/TerritoryState.cs:33-39,202-213] — `Initialize` берёт `a/b` из `world.ControlByFaction` и делает `Math.Clamp(a * 100f, 0f, 100f)` без проверки конечности; для NaN `Math.Clamp` вернёт NaN, `ClampPair` NaN не нормализует (NaN-сравнения ложны), далее `AddControl/TransferControl` могут распространять NaN. (`+/-Inf` clamp'ится в 0/100, проблема именно NaN.) → Повреждённый `ControlByFaction` с NaN превращает контроль сектора в NaN, ломая owner/transfer/resettlement для этого сектора. → Перед масштабированием подменять не-finite на `0f` (`float.IsFinite`). → Риск низкий. → Проверка: код (reviewer CONFIRMED частично, уточнение про Inf учтено); источник NaN — гипотеза.

[minor] [src/GlobalWar.Core/War/WarState.cs:327-343,410-427] — `pinnedHomes` собираются только из pinned loser fleets (`StrategySim.IsPinned(f.Ships)` у флотов), pinned loser convoys не защищают свои endpoint-станции. Затем pinned loser convoy продолжает жить как loser-faction (`State=Returning`), но её From/To станции могли быть конвертированы в pirates (если не pinnedHome какого-то флота), а ретаргета для pinned convoy нет. → Pinned/materialized loser-конвой после капитуляции может получить endpoint на станцию чужой (pirate) фракции; состояние конвоя/ссылки становятся невалидными по faction mismatch. → При сборе pinnedHomes учитывать и endpoint-станции pinned loser convoys, либо ретаргетить/валидировать pinned loser convoy endpoints на живые loser/pirate-совместимые станции по правилу O-8. → Риск средний: затрагивает pinned/materialized конвой. → Проверка: код (найдено reviewer'ом, подтверждено главной сессией по b696ce8).

## Не дублирую (уже в 7.5 audit)

- `ConvertToPirates` не проверял живость станции/retarget к pinnedHome (11-1/prewave iceman-01/02) — в b696ce8 уже исправлено.
- Pinned fleets получают приказы StrategicAI (11-2) — намеренно.
- Captured/RealBattleTracker/StationLod/Boost/Q113/runtime command issues — вне этой области или уже в 7.5 audit.

## Что проверено

- Прочитаны `b696ce8`: `src/GlobalWar.Core/AI/StrategicAI.cs`, `src/GlobalWar.Core/War/WarState.cs`, `src/GlobalWar.Core/Territory/TerritoryState.cs`, `src/GlobalWar.Core/Factions/FactionModel.cs`.
- Сверены docs/контекст: `docs/Tech_War.md`, `docs/Tech_Factions.md`, `src/GlobalWar.Core/Strategy/StrategyTuning.cs`, `src/GlobalWar.Core/Strategy/FleetCommandRules.cs`.
- Сверены прошлые аудиты: `specs/019-stage7/bughunt-7.5/audit.md`, `specs/019-stage7/bughunt-7.5/reports/INDEX.md`, `specs/019-stage7/bughunt-7.5-prewave/audit.md`.
- Reviewer (`opencode-go/iceman-contributor-free`, ses_d3643c1f8ffeyfWu7WZnWXU7ac): 1-3 CONFIRMED, 4 CONFIRMED частично (уточнён NaN/Inf), +1 minor подтверждён и добавлен (pinned loser convoy endpoints).
- Сборку/тесты не запускал (read-only багхант). Runtime-подтверждения нет — только код.
