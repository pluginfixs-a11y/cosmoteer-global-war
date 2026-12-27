# H5: сохранение, миграции, валидация, хэш, готовность к схеме v5

HEAD `c558c7b`, дерево чистое. Read-only: сборка, тесты и SimHarness не запускались. Все факты из исходников и документов с `path:line`.
Базовый путь ниже сокращён до `ROOT = D:\work\cosmoteer-global-war`; в тексте каждого пункта путь приведён полностью.

## Scope

- `ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs` (кодек, `GlobalWarStateRules`, `ValidateStrategy`, миграции v1→v4, `IntegrityHash`, `StateJson`-кэш)
- `ROOT\src\GlobalWar.Core\Strategy\StrategyHash.cs`, `StrategyRecords.cs`, `StrategyTuning.cs`, `StrategyProtocol.cs`
- `ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs`, `GlobalWarInit.cs`, `BoostPatches.cs` (часть сейва), `Strategy\StrategyRuntime.cs`, `Strategy\StrategyAdapter.cs`
- `ROOT\src\GlobalWar.Core\World\WorldGenerator.cs`, `Strategy\StrategySim.cs`, `War\WarState.cs`, `Strategy\StrategyEventText.cs`, `Radar\RadarRuntime.cs` (потребители полей)
- `ROOT\tests\GlobalWar.Tests\GlobalWarStateTests.cs`, `ROOT\docs\Tech_War.md`, `ROOT\specs\012-stage6\plan.md`, `ROOT\docs\plans\roadmap.md`

Итог: **блокеров на переход v4→v5 в текущем коде нет** (цепочка миграций инкрементальна и fail-closed). До старта этапа 7 нужно закрыть 2 major-риска: тихую подмену сейва старым кэшем при ошибке валидации и дыры валидации полей, которые этап 7 начнёт писать/читать.

## Находки

### [blocker]

Нет.

### [major]

**H5-1. При ошибке пересборки `StateJson` сохранение молча пишет прошлый снимок**
`ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:131-148`, `ROOT\src\CosmoteerGlobalWar\BoostPatches.cs:190-196`, `ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:123-129`
`SavePreparePrefix` вызывает `PrepareStrategySaveCache()` и возвращается `void`; тот ловит **любое** исключение из `_strategy.RebuildCache(State)` (`ROOT\src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:212-235`, внутри — `GlobalWarStateCodec.Serialize` → `ValidateState`), и повторно бросает только если `_strategy.CachedStateJson` пуст. При непустом кэше `WriteTo` на фоновом потоке пишет `StateJson = _strategy.CachedStateJson` от предыдущего успешного снимка.
- **Риск для этапа 7:** любая ошибка валидации нового v5-поля (или `StateBytesVersion=3`, см. H5-6) не остановит сохранение, а откатит блок состояния к прошлому сохранению с потерей всего прогресса сессии; в логе останется только `STRAT cache keep previous`.
- **Фикс:** при неудаче `RebuildCache` прерывать сохранение (бросать из префикса / отменять `TrySaveAsAsync`), либо явно писать диагностический маркер вместо тихого старого снимка; оставить fallback только на случай, когда `_cachedStateJson` пуст.

**H5-2. Валидация не покрывает ряд сохраняемых полей, которые этап 7 будет использовать в материализации/боях/станциях**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:209-343`, `:345-371`, `:519-529`
Не проверяются:
- `StationRecord.RadiusMeters`, `StationRecord.Kind`, `StationRecord.LastProductionTick` (цикл станций `:209-225` проверяет только `Id`, `StrategicPointId`, `Health`, `FactionId`, `Defense`, `DestroyedAtTick`, `Position`, `Inventory`);
- `FleetRecord.PatrolCenter` (`:229-250` проверяет `Position`/`TargetPosition`, но не `PatrolCenter`); потребитель — `ROOT\src\GlobalWar.Core\Strategy\StrategySim.cs:209,259` (задаёт `TargetPosition`, участвует в `ClampToDisk`);
- `SectorState.LastBattleTick` (`:311-329`);
- `ShipRecord.RotationRadians` (`:345-371`; потребитель — `ROOT\src\CosmoteerGlobalWar\Radar\RadarRuntime.cs:859,892`);
- `StrategyEvent.Summary == null`, `StrategyEvent.Position`, `FactionA/B` (`:296-306`; `Summary` читает `ROOT\src\GlobalWar.Core\Strategy\StrategyEventText.cs:39-41`), `WarNews.Position`, `FactionA/B` (`:519-529`);
- соответствие `strategy.Sectors` множеству `world.Sectors` (`WorldGenerator.Validate(..., requireSectors:true)` на `:152` проверяет только мир).
- **Риск:** NaN/отрицательный `RadiusMeters` или `PatrolCenter` проходит `Serialize`/`Deserialize` и попадает в сохранённый `StateJson`; при физическом спавне станций/боёв этапа 7 это даёт NaN-позиции, invalid geometry или сломанный следующий сейв; расхождение `Sectors` с миром ломает привязку контроля к гексам.
- **Фикс:** добавить проверки `FiniteNonNegative(station.RadiusMeters)`, `Enum.IsDefined(station.Kind)`, `station.LastProductionTick >= 0`, `ValidPosition(fleet.PatrolCenter, maxR)`, `sector.LastBattleTick >= 0`, `Finite(ship.RotationRadians)`, `ev.Summary != null`, `ValidPosition` для событий/новостей, `FactionModel.IsKnown` для `FactionA/B`, а также проверку набора `(Q,R)` секторов против `world.Sectors`.

**H5-3. Каждое новое сериализуемое поле `StrategyState` автоматически входит в MP integrity hash**
`ROOT\src\GlobalWar.Core\Strategy\StrategyHash.cs:20-45`, `ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:906-927`, `ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:433-437`
`IntegrityHash` микширует `Convert.ToUInt64(StrategyHash.Compute(state.Strategy), 16)`, где `StrategyHash.Compute` — FNV-1a по `CanonicalJson(state)` (все public-свойства `StrategyState`, camelCase, enum как строка). `GetIntegrityHash` добавляет это к ванильному `GameRoot.GetIntegrityHash`.
- **Риск для этапа 7:** поля боя/материализации/станций, если они будут локальными для клиента, зависеть от времени/порядка словаря или не детерминированно сериализоваться, вызовут расхождение integrity hash в коопе. Прецедент корректного исключения: `ShipRecord.IsPinned` помечен `[JsonIgnore]` (`ROOT\src\GlobalWar.Core\Strategy\StrategyRecords.cs:93-94`). Аналогично `WorldGenerator.ComputeStaticHash` (`ROOT\src\GlobalWar.Core\World\WorldGenerator.cs:656-679`) собирает только явно перечисленные поля `WorldModel`, поэтому новые mutable-поля мира туда не попадут автоматически, а в `CanonicalJson`/`StrategyHash` попадут.
- **Фикс:** для v5 разделить состояние на детерминированное (в `CanonicalJson`) и локальное (`[JsonIgnore]`), зафиксировать в тесте `StrategyHash` стабильность порядка новых коллекций (например `SortedDictionary`, как `FactionState.Reputation` в `ROOT\src\GlobalWar.Core\Factions\FactionModel.cs:48`).

### [minor]

**H5-4. `ValidateStrategy` досрочно выходит при любых ошибках, накопленных до его вызова**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:193-196`, `:174`
`ValidateState` передаёт в `ValidateStrategy` свой список `errors`, куда к строке 174 уже могли попасть ошибки `schemaVersion`, `difficulty`, `playMode`, `radius`, `world`, `profile`. Условие `if (errors.Count > 0) return;` отсекает **все** проверки стратегии, включая null-списки. Состояние всё равно отклоняется (вызывающие проверяют `errors.Count`), но диагностика неполная, и любая будущая авто-нормализация по списку ошибок не увидит повреждения стратегии.
- **Фикс:** запоминать `int before = errors.Count;` на входе и выходить по `errors.Count > before`, либо передавать отдельный список для стратегии.

**H5-5. Явный `null` в строковых полях обходит инициализаторы и меняет `StrategyHash`**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:296-306`, `:650-668`, `:878-898`; `ROOT\src\GlobalWar.Core\Strategy\StrategyRecords.cs:179`; `ROOT\src\GlobalWar.Core\Strategy\StrategyHash.cs:20-45`
`StrategyEvent.Summary` объявлен `= ""`, но JSON `"summary": null` при десериализации STJ записывает `null`, и `ValidateStrategy` это не проверяет (в отличие от `WarNews.Summary` на `:528`). `CanonicalJson` сериализует `null` иначе, чем `""`, меняя `StrategyHash` и `IntegrityHash`. `RemoveNullProperties` (`:650-668`) вызывается **только** внутри `MigrateV3ToV4` (`:638-640`), для текущей схемы `Deserialize` (`:853-904`) такой очистки нет.
- **Риск:** при добавлении в v5 новых строковых/коллекционных полей с дефолтными инициализаторами явный `null` в JSON пройдёт валидацию и даст расхождение хэша между логически одинаковыми состояниями.
- **Фикс:** проверять `ev.Summary != null` и ввести общую нормализацию/проверку non-null для новых полей в `Deserialize` и в миграции `v4→v5`, а не привязывать её к шагу `[3]`.

**H5-6. Миграции выполняются до валидации входных полей и без обёртки исключений**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:853-877`, `:766-780`, `:739-764`, `:878`, `:898`; `ROOT\src\GlobalWar.Core\World\WorldGenerator.cs:124-127`; `ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:90-94`
`Deserialize` вызывает `Migrate` раньше `ValidateRequiredFields` и `ValidateState`. `MigrateV1ToV2` зовёт `WorldGenerator.Generate(seed, radius)` (бросает `ArgumentOutOfRangeException` при невалидном радиусе), `MigrateV2ToV3` — `StrategyInitializer.Create(seed, radius, world)`; обёртки в `InvalidDataException` нет, в отличие от `WorldGenerator.DeserializeJson` в шаге `[3]` (`:624-631`, `:754-761`).
- **Риск:** битый v1/v2-сейв с плохим радиусом/сидом падает с `ArgumentOutOfRangeException`/`JsonException` вместо единого `InvalidDataException`; fail-closed сохраняется, но диагностика и контракт исключений различаются между шагами.
- **Фикс:** валидировать `seed`/`worldRadiusMeters` в начале `Deserialize` до миграции и оборачивать ошибки шагов в `InvalidDataException`.

**H5-7. Жёсткий потолок `StateBytesVersion = 2`**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:357`, `:360-364`; `ROOT\src\CosmoteerGlobalWar\Strategy\StrategyRuntime.cs:787`; `ROOT\src\CosmoteerGlobalWar\Strategy\StrategyAdapter.cs:88-104,222`
Валидация допускает версию только `0..2`; runtime пишет `2`; декодер выбирает raw OBNode при `<2` и gzip при `>=2`.
- **Риск:** если этап 7 изменит формат снимка корабля и поднимет версию до `3`, `ValidateState` отклонит состояние, что через H5-1 приведёт к тихому откату сейва.
- **Фикс:** синхронно поднять потолок валидации и декодер при смене формата, добавить тест round-trip новой версии.

**H5-8. Чек-лист констант для подъёма схемы v4→v5**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:815` (`CurrentSchemaVersion = 4`), `:606-611` (`Steps` = ключи 1,2,3), `:817` (`RequiredTopLevel`), `:125` (строгое равенство `SchemaVersion`), `:181` (`strategy.Version == 1`); `ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:82-87`; `ROOT\src\CosmoteerGlobalWar\GlobalWarStateMigrator` (`:580-601`); `ROOT\tests\GlobalWar.Tests\GlobalWarStateTests.cs:124,141,189,342`
`Migrate` проходит `fromVersion..toVersion-1` и fail-closed бросает `InvalidDataException` при отсутствии шага; `Deserialize` отклоняет `version > CurrentSchemaVersion` (`:869-872`). Для v5 требуется зарегистрировать `Steps[4]`, поднять `CurrentSchemaVersion`, при необходимости расширить `RequiredTopLevel` (сейчас список фиксирован и новые обязательные поля верхнего уровня не проверяются), обновить 4 ассерта тестов и решить, меняется ли `StrategyState.Version` (сейчас 1, отдельно от схемы). Лог `strategy=backfill` в `GlobalWarModeManager.cs:86` пишется для любого `originalSchemaVersion >= 3` независимо от того, что реально сделал шаг `[4]`. `Migrate` выставляет `root["schemaVersion"] = version + 1` **после** вызова `step(root)` (`:598-599`), то есть шаг видит старое значение.
- **Риск:** при добавлении v5-полей без шага `[4]` всеexisting v4-сейвы будут отклонены; при добавлении обязательного поля в `RequiredTopLevel` без backfill в шаге `[4]` миграция сломается на `ValidateRequiredFields` (`:878`).
- **Фикс:** единый PR v5: шаг `[4]` с backfill всех новых полей (дефолты/нормализация по образцу `NormalizeStage6` `:671-737`), обновление `CurrentSchemaVersion`, `RequiredTopLevel`, тестов цепочки `1→5`, `4→5`, `v4` с explicit null и round-trip `StrategyHash`.

**H5-9. `FillSaveHeaderInfo.Fame` застывает на стартовом значении профиля**
`ROOT\src\CosmoteerGlobalWar\GlobalWarModeManager.cs:48-49,57,98,392-424,426-431`
`_cachedReputation` инициализируется из `State.Profile.Reputation` и в `SyncProfileFromGame` копируется из того же поля (`:413,418`). Поиск по `src` показывает, что `State.Profile.Reputation` нигде не обновляется из `StrategyState.Factions.Reputation` (этап 6, `ROOT\src\GlobalWar.Core\Factions\FactionModel.cs:43-58`). Фоновое правило соблюдено, но `saveHeaderInfo.Fame` не отражает командную репутацию.
- **Фикс:** если заголовок сейва должен показывать репутацию, синхронизировать `_cachedReputation` на главном потоке из `State.Strategy.Factions.Reputation` (агрегированно), либо явно зафиксировать в документации, что `Fame` не используется.

**H5-10. `PruneUnknownPendingPairs` выполняется при каждой загрузке, а не только для legacy-сейвов**
`ROOT\src\CosmoteerGlobalWar\GlobalWarState.cs:894-897`, `:390-418`
Метод вызывается без проверки `originalSchemaVersion` до `ValidateState`, мутируя `state.Strategy.PendingPairs`. Для корректного v4-сейва набор пар не меняется, но для повреждённого меняет `StrategyHash.Compute` относительно сохранённого `StateJson`.
- **Риск:** при повторном использовании `Deserialize` для сетевых снапшотов (этап 13) клиент может тихо получить состояние с другим хэшем, чем у хоста.
- **Фикс:** гейтить вызов по `originalSchemaVersion < 4` (или по явному флагу legacy-загрузки), в остальных случаях отбрасывать невалидные пары через `ValidateState`.

## Что проверено

- Кодек/миграции `v1→v2→v3→v4` прочитаны целиком: шаги зарегистрированы последовательно, прогресс v3 сохраняется в `MigrateV3ToV4`; отсутствие шага или версия новее текущей fail-closed (`GlobalWarState.cs:580-601, 865-877`).
- Загрузка/сохранение на фоне: `WriteTo` и `FillSaveHeaderInfo` не трогают `Game`/`Sim`/`State` (`GlobalWarModeManager.cs:123-129, 426-431`); `StateJson` пересобирается на главном потоке префиксом `GameSaveHandler.TrySaveAsAsync` (`BoostPatches.cs:31,190-196`); профиль кэшируется в `Update` (`:331-340,392-424`).
- Обратная совместимость: `GlobalWarInit` (`GlobalWarInit.cs:10-57`) сохраняет те же поля; `GlobalWarModeManager.cs:72-95` при отсутствии `StateJson` пересоздаёт состояние из `Init`, при наличии логирует миграцию; `ValidateState` требует текущую схему (`:125-128`), `Deserialize` отклоняет scheme > 4 (`:869-872`).
- `ValidateState`/`ValidateStrategy` прочитаны построчно, включая `ValidateTuning`, `ValidateFactions`, `ValidateWar`, `ValidateShips`, `PruneUnknownPendingPairs`, `LooksLikeBase64`; покрытие и пропуски зафиксированы выше.
- `IntegrityHash` (`GlobalWarState.cs:906-927`), `StrategyHash` (`StrategyHash.cs:20-45`), `WorldGenerator.StaticHash` (`WorldGenerator.cs:632-689`) и точка подключения к `GameRoot.GetIntegrityHash` (`GlobalWarModeManager.cs:433-437`) сопоставлены.
- `GlobalWarStateTests.cs` прочитан целиком: coverage схемы 4, цепочки 1→4, v3→v4 backfill, strict validation, integrity hash; ассерты на схему 4 в строках 124, 141, 189, 342.

## Что не проверено

- Сборка, запуск тестов, `SimHarness` и игровая загрузка/сохранение (запрещено заданием).
- Поведение `GameSaveHandler.TrySaveAsAsync` при исключении из Harmony-префикса (по декомпиляции не проверялось): H5-1 описывает только доступный из исходников мода путь, а не подтверждённый игровой сценарий потери файла.
- Реальная цепочка `v1/v2→v3→v4` на старых сейвах владельца (по коду и юнит-тесту `GlobalWarStateTests.cs:340-364`); v5-шаг не существует и не тестировался.
- Поведение STJ для явного `null` в `StrategyEvent.Summary` подтверждено чтением кода без выполнения десериализации.
- Полная таблица полей этапа 7 неизвестна: оценка рисков H5-2/H5-3/H5-5/H5-7/H5-8 дана по уже существующим контрактам и типу добавляемых данных (бои, материализация, станции).
