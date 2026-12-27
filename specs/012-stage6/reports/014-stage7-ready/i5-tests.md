# 014-stage7-ready / i5-tests

## Scope
- Read-only аудит готовности тестов и `SimHarness` к переходу этапа 6 -> 7 (реальные бои/материализация/состав флотов/баланс).
- Файлы: `tests/GlobalWar.Tests/*.cs` (19 файлов, 264 атрибута `[Fact/Theory]`; docs фиксируют 326/326 проходов на этапах 6/012 — разница вероятно за счётом `[Theory]` InlineData-кейсов), `tests/GlobalWar.SimHarness/Program.cs`, `docs/Tech_Sim.md`, `docs/Tech_War.md` (§9), `docs/Tech_Perf.md`.
- Код/тесты/SimHarness не запускались; факты только из исходников и docs.

## Что покрыто (база)
- Core-тесты покрывают детерминизм/хэш/roundtrip (`StrategyTests.cs:393/975/1021`, `GlobalWarStateTests.cs:IntegrityHash_*`), планировщик материализации (`StrategyTests.cs:892-959`), автобой/контакты/пары (`StrategyTests.cs:446-699`), lifecycle-решения (`StrategyLifecycleTests.cs`, 10 тестов), войну/территории/ИИ/фракции (`WarTests.cs` 10, `TerritoryTests.cs` 11, `StrategicAITests.cs` 6, `FactionTests.cs` 4), миграции/валидатор сейва (`GlobalWarStateTests.cs`, 24).
- В тестах нет `Thread.Sleep`/`DateTime.Now`/`Random` (поиск по `tests/GlobalWar.Tests/*.cs` пуст). Порядконезависимость тика есть (`StrategyTests.cs:Tick_IndependentOfInputOrder`).
- `SimHarness` считает 50ч/детерминизм/перф и проверяет инварианты каждый тик (`tests/GlobalWar.SimHarness/Program.cs:199-200,383-526`).

## Находки

### [major] SimHarness.Validate слабее ValidateStrategy: пропускает ссылочную/enum/согласованную целостность
- `Program.cs:383-526` проверяет: Tick>=0, сортировка/уникальность id флотов/конвоев/станций, непустые Ships, NextBattleTick>=0, TargetStationId существует, позиции в 0.9R, неотрицательность/finite ресурсов, HealthFraction<=1, Next*Id>max, события/пары, контроль/owner/reputation bounds/news.
- Не проверяется (есть в `GlobalWarState.ValidateStrategy`, `src/CosmoteerGlobalWar/GlobalWarState.cs:238,251-273,330-343,452-535`): `HomeStationId`/`FromStationId`/`ToStationId` существуют; `FieldId` майнинг-конвоя существует; enum-валидность FleetKind/State, ConvoyKind/State, ShipRole/Class; factionId у конвоев/кораблей известен; глобальная уникальность ship id; `StateTicks>=0`; `StateBytesVersion` 0..2 и формат StateBytes; `War.WinnerFactionId` валиден и согласованность капитуляции/счётчиков; `ControlBelowTicks/MotherShipsLost/LastNewsId/LastBattleTick` неотрицательны; полнота ключей репутации 0..5; `Station.Health <= 1`; `DestroyedAtTick <= state.Tick` / event tick <= state.Tick.
- Риск: этап 7 добавит мутации состояния (результаты реальных боёв, материализация/дематериализация, изменения составов/состояний). SimHarness может печатать `ok`, пропуская состояние, которое сейв-валидатор отвергнет или которое сломает runtime.
- Фикс: вынести общий Core-валидатор инвариантов (или переиспользовать правила ValidateStrategy) и вызывать его из SimHarness.Validate; добавить проверки station/convoy refs, enum, ship-id uniqueness, war consistency.

### [major] StrategyRuntime не покрыт автоматическими тестами (только чистые StrategyLifecycleRules)
- Runtime: `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs` (материализация/дематериализация, `AdoptExisting`, `SyncLivePositions`, `RefreshLiveSummaries`, `PruneStateBytes`, `RebuildCache`/save cache, rewind/failure backoff, MP-disable, anchors) — нет прямых тестов; в `tests/GlobalWar.Tests` упоминание только в `StrategyLifecycleTests.cs:6` («pure StrategyRuntime lifecycle decisions»).
- Покрыто чистыми правилами: `StrategyLifecycleRules` (10 тестов) — classify materialize/adopt/permanent failure. Не покрыто wiring: реальный RunPass порядок, очистка `_failedMaterializations/_failedDematerializations` на rewind, prune по `StateBytesBudgetBytes/StateRetentionMeters`, refresh summary + clamp позиции, adopt stale/junk с живым Sim, обработка decode/create ошибок, MP gate.
- Риск: этап 7 меняет именно materialization/real-battle feedback (`BattlePendingReal` -> реальный бой -> запись результата). Регрессии в runtime не поймает `dotnet test` по Core.
- Фикс: выделить ещё pure-решения (prune selection, summary refresh contract, pass decision) или добавить тесты с тонким адаптером/фейковым Sim; минимум — тесты на prune/rewind/backoff/summary-clamp логику.

### [major] SimHarness не моделирует этап-7 контур (материализация, BattlePendingReal->real battle, адаптер)
- `Program.cs:170-199` гоняет только `StrategySim.Tick` + `Validate`; нет `StrategyMaterializationPlanner`, `StrategyRuntime`, `StateBytes`, реального боя/результата боя, player assets/actions.
- `StrategySim` при pinned/near-player только ставит `BattlePendingReal` (`docs/Tech_Sim.md:28`, `StrategyTests.cs:634-652`) — исход реального боя не симулируется.
- Риск: переход к этапу 7 делает core-only 50h прогон недостаточным доказательством: материализация, бюджет 200, roundtrip StateBytes, возврат урона/потерь в стратегию остаются вне прогона.
- Фикс: добавить режим harness с симуляцией materialization/battle-resolution callback (даже упрощённой) или отдельный runtime-smoke сценарий; фиксировать метрики pending->resolved/материализаций.

### [minor] Детерминизм harness опционален, не часть обычного тестового прогона
- Второй прогон только по `--determinism` (`Program.cs:223-238`), возврат `3` при FAIL; по умолчанию `dotnet run --project SimHarness` сравнение не делает. `dotnet test` SimHarness не запускает (отдельный Exe).
- Риск: недетерминизм, появившийся с боевыми/материализационными изменениями этапа 7, увидят только при ручном запуске с флагом.
- Фикс: включить `--determinism` в стандартный smoke/CI-сценарий или добавить короткий детерминизм-тест на 0.5-1ч в pipeline.

### [minor] Часть тестов жёстко привязана к числам/таймингам/составу и будет шуметь при правомерном балансе этапа 7
- Точные тайминги/пороги AI: `StrategicAITests.cs:103` ожидает `10000 + StrategyConstants.LargeSpeed`; `StrategicAITests.cs:146-178` — decision ticks 301/601/2101, cooldown/dispatch counts.
- Полный снимок тюнинга: `TerritoryTests.cs:100-121` фиксирует все значения `StrategyTuning` (любая баланс-правка этапа 7 потребует осознанного обновления теста).
- Пороговые/шаговые числа войны/территорий: `WarTests.cs:91-110,193-200,233-248` (40%/2ч/MinCapitulationTick/penalty), `TerritoryTests.cs:173-223,251-259` (control shift/capture health math).
- Состав/счётчики: `StrategyTests.cs` проверяет детерминизм и конкретные исходы автобоя/событий (`446-447`, `584`, `617-652`, `699-741`, `774-814`, `935-959`).
- Риск: правомерные изменения этапа 7 (баланс автобоя/скоростей/состава флотов/порогов материализации) дадут массовый красный шум; часть — полезные guardrails, но их нужно пометить как «balance contract».
- Фикс: разделить тесты на инвариантные (детерминизм, bounds, отсутствие NaN/outside, ссылки) и баланс-контракты (snapshot тюнинга/точные числа) с явным именованием/комментарием.

### [minor] SimHarness `--records` perf-smoke режет состояние неканонически
- `Program.cs:300-366` (`TrimRecords`): «Perf smoke only… ids/events/pairs are NOT renumbered», обрезает ships у одного юнита.
- Риск: результат `--records 1000` годится только для грубой перф-оценки; при расширении проверок/этапа 7 может давать ложные invariant fail или скрывать проблемы реальных id/ссылок.
- Фикс: оставить только как отдельный perf-smoke с явным `perf-smoke` в выводе (уже есть) и не использовать для корректности; для корректности — только полный state.

## Покрытие по запрошенным модулям (дыры)
- `FactionModel`: 4 теста (`FactionTests.cs`) — базовая матрица/репутация/маппинг playerIndex. Нет прямых тестов на `AreAlliesByPlayerIndex` (кроме косвенных), NaN/Infinity delta guard, неизвестный action enum, TierFor граничные значения.
- `WarSystem`: 10 тестов (`WarTests.cs`) — капитуляция/hold/mother-ship/news/player action/strings. Нет прямых тестов на `RecordBattle` побочные поля, `ControlShare` при пустом мире, `NotifyMotherShipLost` для не-коалиции (throw), `AddNewsAt` порядок/позиция.
- `TerritoryState`: 11 тестов (`TerritoryTests.cs`) — контроль/осада/захват/разрушение/переселение/одновременная осада. Нет прямых тестов на `FindSector` miss, `OnStationDestroyed` контрольный сдвиг в изоляции, resettlement при капитулированном minority (ветка есть в коде: `WarSystem.IsCapitulated`), `Tick` пустых/NaN sector данных.
- `StrategicAI`: 6 тестов (`StrategicAITests.cs`) — атака/оборона/player threat/капитуляция/pinned threat/своя коалиция. Нет тестов на пиратский 900-tick цикл, правило выбора атакующих (all Large, every 2nd Medium, every 4th Small), очистку attack order при отсутствии врагов/победе, ретритующий/уже assigned флот, несколько player assets выбор сильнейшего.
- `StrategyRuntime`: 0 прямых тестов; только `StrategyLifecycleRules` (pure). Главная дыра для этапа 7.
- `SimHarness.Validate`: покрывает базовые numeric/order/id инварианты, но не ссылочную/enum/семантическую целостность (см. major выше).

## Что проверено
- Исходники/тесты/docs перечисленных файлов прочитаны (выборки с номерами строк через `Select-String`/`Get-Content`).
- Подсчёт `[Fact/Theory]` по `tests/GlobalWar.Tests/*.cs`: 264 атрибута.
- Поиск по тестам на time/random/sleep: совпадений нет.

## Не проверено
- Тесты/SimHarness не запускались (`dotnet test`, `SimHarness --determinism`, perf smoke) — запрещено задачей.
- Реальное поведение в игре, save/load runtime path, фактическая материализация и BattlePendingReal->real battle не наблюдались.
- Не анализировались тесты вне перечисленного набора (Radar/WorldGenerator/Map* просмотрены только по именам/числам для контекста хрупкости, не как основной scope этапа 7).
- Полный текст `GlobalWarState.ValidateStrategy` читался точечно (по grep), не целиком.
