# Bughunt 7.5 prewave: аудит находок

База: `6a4b4be`. 8 багхантеров на `opencode-go/iceman-contributor-free` (только чтение кода, отчёты в `reports/`). Каждая находка сверена с исходником главной сессией 30.12.2026. Приговор: `в 7.5` (чиним в рамках 7.5), `отложено` (не входит в 7.5, записано в бэклог), `отклонено` (не баг или осознанное решение). Отчёты: `reports/INDEX.md`.

## iceman-01 StrategicAI / приказы (1 major, 3 minor)

- `[major] StrategySim.cs:1231` `ResolveRealBattle` отвергает пару, если `!WarSystem.IsHostile` (после капитуляции A/B не враждебны), а pinned-проигравший сохраняет фракцию (`WarState.cs:351-361`) и pinned-пара снимается `TickContacts` (`StrategySim.cs:819-826`). Подтверждено кодом. **в 7.5** (шаг 2): разрешить закрытие реального боя для базово-враждебной пары (`FactionModel.BaseHostile`) при разных фракциях; тест «капитуляция во время pending-боя -> `RealBattleResolved`».
- `[minor] WarState.cs:327` `ConvertToPirates` не перенацеливает home/endpoints не-pinned флотов/конвоев, указывающие на сохранённую `pinnedHome` станцию (дубль iceman-02 major). Подтверждено. **в 7.5** (шаг 3): после конверсии станций перенацелить такие ссылки на ближайшую живую станцию фракции `Pirates` (детерминированно, по id), pinned не трогать; тест.
- `[minor] StrategicAI.cs:117` перехват обороны - разовый `EnRoute` к снимку позиции атакующего, может быть перебит O-10. Подтверждено, но это баланс/поведение ИИ вне DoD 7.5. **отложено** (7.6/баланс).
- `[minor] StrategicAI.cs:208` `StationUnderThreat` считает `HuntPlayer` флот угрозой станции. Подтверждено; спорно по замыслу (охрана по близости). **отложено** (баланс).

## iceman-02 война / территория / капитуляция (1 major, 1 minor)

- `[major] WarState.cs:327` конвой/флот проигравшего (не pinned) после `ConvertToPirates` ссылается на `pinnedHome` (осталась фракцией проигравшего) -> `TickMiningConvoy`/`TickTradeConvoy`/`TickFleets` застревают, ресапплай не работает. Подтверждено. **в 7.5** (шаг 3), см. iceman-01 minor.
- `[minor] StrategySim.cs:1016` `RetargetStationReferences` не обновляет `PatrolCenter` при перенацеливании home. Подтверждено. **в 7.5** (шаг 2): при назначении нового home ставить `PatrolCenter = nextHome.Position`; тест.

## iceman-04 boost / Q113 (3 major, 2 minor, 1 quickwin)

- `[major] BoostManager.cs:748` `NotifyAiCombat` отменяет любой буст без проверки `AiStarted` (ручной буст игрока ломается). Подтверждено. **в 7.5** (шаг 5): `if (!state.AiStarted) return false;`.
- `[major] BoostManager.cs:708` `TryStartAiBoost` может запустить AI-буст и выставить `AiStarted` на корабле игрока. Подтверждено. **в 7.5** (шаг 5): `if (ship.IsHumanPlayerShip) return false;`.
- `[major] StrategyRuntime.cs:1020/2661` детект боя для Q113 только по pending-парам, нет контакта/врага рядом/выстрела вне pending. Подтверждено. **в 7.5** (шаг 5): `HasHostileNearby` (30 км, не junk, `IsEnemiesWith`) + `inCombat` из pending; при бое/враге рядом AI-буст отменяется, старт запрещён.
- `[minor] BoostManager.cs:879` активный буст игрока не отменяется уроном (только Charging). Замысел неясен (правило Q113 про AI). **отложено** (этап 10/буст).
- `[minor] StrategyRuntime.cs:1037` хуки буста без MP-guard. **отклонено**: `StrategyRuntime.Update` выходит при `game.NetManager.IsMultiplayer` (`StrategyRuntime.cs:193,242`), `RunPass` в MP не вызывается (`:564`).

## iceman-05 сейв v4 / валидация / миграции (1 major, 3 minor, 1 quickwin)

- `[major] StationLod.cs:278-317` + `GlobalWarModeManager.cs:471-483` синхронизация HP/позиции станции меняет запись, не меняя ключ кэша `IntegrityHash` (`LiveRevision` не растёт) -> устаревший хэш целостности. Подтверждено. **в 7.5** (шаг 6): `StationLod` при фактическом изменении `record.Health`/`record.Position` зовёт колбэк бампа `StrategyRuntime.LiveRevision` (без бампа на no-op); тест невозможен без мода - проверка в смоуке/ревью.
- `[minor] GlobalWarState.cs:427` нет верхней границы `station.Health` (суда ограничены `<=1`). Подтверждено. **в 7.5** (шаг 5): валидация `Health <= 1f` (запись всегда клампится 0..1).
- `[minor] GlobalWarState.cs:894-904` `Serialize` выставляет `SchemaVersion` до валидации, мутируя объект. Подтверждено. **в 7.5** (шаг 5): проверять входную версию до штампа (недопустимую - отклонять без мутации).
- `[quickwin] StrategyRecords.cs` ручной `CloneForSave`. Подтверждено. **в 7.5** (шаг 7): тест roundtrip `CloneForSave` + `StrategyHash`/JSON.
- `[minor] GlobalWarState.cs:829-877` v4 расширялась на месте; правило для новых не-default-safe полей - v5. **отложено**: 7.5 не добавляет сохраняемых полей (`S<id>` - строки существующего `PendingPairs`, AI/материализация - рантайм). Записано в `docs/Tech_Sim.md` §15.

## iceman-06 мир / инициализация / якоря (3 major, 3 minor)

- `[major] WorldGenerator.cs:193-200` планеты/луны на 100k могут оказаться внутри `SunSafeRadiusMeters`. Подтверждено, но это не нарушение инварианта: солнце-безопасность введена для спавна/точек/полей/флотов/станций (7.2, `docs/Tech_World.md`); планеты - визуальные тела, жар действует на корабли. **отклонено** (не баг; если владелец захочет планетный минимум - отдельная правка раскладки).
- `[major] WorldGenerator.cs:698-861` `Validate` не проверяет `SunSafeRadiusMeters`. **отклонено**: осознанное решение 7.2 - старые v4-сейвы с точками/флотами в зоне жара не отвергаются (`docs/Tech_World.md`); материализация выталкивает из зоны жара.
- `[major] StrategyInitializer.cs:55-69` импорт точек мира в станции без проверок. **отклонено** по той же причине (старые сейвы); материализация станции уже пушит из зоны жара и от камней (`StationLod.FinishStation`).
- `[minor] StrategyInitializer.cs:526-539` `EnsurePirateFleetPosition` перебирает 3 радиуса x 72 угла и бросает исключение; на 100k дуга солнца сужает выбор. Подтверждено кодом. **в 7.5** (шаг 1): расширить перебор/фолбэк (солнце+giant-safe), тест на 100k; нужно для респавна пиратов.
- `[minor] StrategyInitializer.cs:466-523` стартовые позиции флотов/конвоев не проверяют дистанцию до станций. Подтверждено; редко, меняет раскладку и хэш. **отложено** (7.6/баланс).
- `[minor] GlobalWarModeManager.cs:301-328` сейв с `WorldSpawned=false` стартует стратегию/радар без спавна мира. Подтверждено; legacy-сейвы. **отложено** (7.6).

## iceman-07 карта войны / радар GUI (1 major, 2 minor)

- `[major] RadarGui.cs:332` клик по телу карточки радара не потребляется (`return false`), уходит в мир (случайный приказ за карточкой). Подтверждено. **в 7.5** (шаг 0): `return true` для `cardRect.Contains(mouse)`.
- `[minor] RadarGui.cs:1212` дуга `BearingOnly` отбрасывается по off-screen midpoint. Подтверждено. **отложено** (радар 7.6/007f).
- `[minor] WarMapGui.cs:1148` снятие выбора по видимости ставит `_inspectorDirty` без `_inspectorUrgent` (лаг до 0.25 с). Подтверждено. **в 7.5** (шаг 0): `_inspectorUrgent = true`.

## iceman-08 радар Core / строки / доки (4 minor)

- `[minor] RadarSystem.cs:634` новый контакт создаётся `Illuminated=false` даже в конусе лучшего корабля -> 1 тик радара лок отклоняется. Подтверждено. **отложено** (радар 7.6/007f, вне 7.5).
- `[minor] BoostConfig.cs:302` дубли хоткеев радара (Mode/Passive/Lock) не отвергаются. Подтверждено. **отложено** (радар 7.6).
- `[minor] RadarRuntime.cs:742` кэши статики/far не сбрасываются при смене `Cfg`. Подтверждено. **отложено** (радар 7.6/7.7).
- `[minor] docs/Tech_Radar.md:10` устаревшая подпись схемы v3. Подтверждено. **в 7.5** (шаг 10): поправить строку доки.

## iceman-03 реальный бой / осада станции (2 major, 1 minor)

- `[major] StrategySim.cs:872` материализованный флот в pending-паре может абстрактно осадить/захватить нематериализованную станцию и сбросить приказ (`ResetOrder`), пока идёт реальный бой. Подтверждено (`TickStationSieges` не проверяет pending-пару). **в 7.5** (шаг 2): пропускать осаду для флота, у которого есть pending-пара (`FleetCommandRules.IsUnitInPendingPair`); тест «pinned флот в pending-паре не наносит абстрактный урон станции и не теряет приказ».
- `[major] StrategySim.cs:1238` `ResolveRealBattle` отклоняет не-hostile пару после того, как трекер уже закрыл бой: теряются event/территория/война/откат/кулдаун (дубль iceman-01 major). **в 7.5** (шаг 2): разрешить закрытие для базово-враждебных фракций (`FactionModel.BaseHostile`) при разных фракциях; пара снимается, события/территория/война пишутся; тест.
- `[minor] StrategyMaterializationPlanner.cs:56` нет валидации радиусов (NaN/отрицательные/инверсия), в отличие от станционного планировщика. Подтверждено. **в 7.5** (шаг 3): те же guard'ы (`IsFinite`, `>= 0`, `materialize <= dematerialize`), тест.
