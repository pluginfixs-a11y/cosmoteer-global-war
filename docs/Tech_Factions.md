# Tech_Factions: фракции, отношения, репутация (Этап 6a, план `specs/012-stage6/plan.md`)

Дата: 27.12.2026. Факты - из исходников (`src/GlobalWar.Core/Factions/FactionModel.cs`, `src/GlobalWar.Core/Strategy/StrategyFactions.cs`), `D:\steam\steamapps\common\Cosmoteer\Data\factions\factions.rules` и `D:\Temp\decomp\cosmoteer\Cosmoteer.Factions\FactionRules.cs`.

## 1. Модель фракций (Core, `FactionModel`)

| Id | Фракция | Kind | Ванильная фракция | Военный / гражданский playerIndex | Blueprint-фракция |
|---|---|---|---|---|---|
| 0 | Коалиция A (сторона игрока) | Coalition | Centauri Imperium (`imperium`) | 300 / 301 | imperium |
| 1 | Коалиция B | Coalition | Cabal of Sol (`cabal`) | 200 / 201 | cabal |
| 2 | Пираты | Pirates | Fringe Systems Resistance (индекс `-2`, Barbarian) | -2 / -2 | fringe |
| 3 | Торговцы | Traders | Monolith Cooperative (гражданский) | 101 / 101 | monolith |
| 4 | Добывающие компании | MiningCompanies | Great House Io (`io`) | 500 / 501 | monolith (чертежей io в `BlueprintCatalog` нет) |
| 5 | Наёмники | Mercenaries | Fringe Systems Resistance (`fringe`) | 400 / 401 | fringe |
| -1 | Нейтралитет | Neutral | - | - | - |

- Ванильные `factions.rules`: monolith 100/101, cabal 200/201, imperium 300/301, fringe 400/401, io 500/501 (`FactionRules.MilitaryPlayerIndex/CivilianPlayerIndex`, `FactionRules.GetFaction(playerIndex)`).
- Свободные ванильные индексы fringe (400/401) и io (500/501) отданы наёмникам и добывающим компаниям; старые индексы 0/300/301/200/201/-2/101 не меняются, поэтому материализация (`StrategyAdapter.cs:245-253`), радар (`RadarGeometry.cs:163-177`, `RadarRuntime.cs:731-745`) и `GlobalWarSimModeManager.AreEnemies/AreAllies` для прежних фракций работают как раньше.
- `StrategyFactions` сохранён как фасад (`PlayerIndexFor`, `BlueprintFactionFor`, `TeamForPlayerIndex`, `TeamForFaction`, `Hostile`, `AreEnemiesByPlayerIndex`, `AreAlliesByPlayerIndex`) и делегирует в `FactionModel`; добавлены константы `MiningCompanies=4`, `Mercenaries=5`.
- Команды: 0/300/301 -> 0; 200/201 -> 1; -2 -> 2; 100/101 -> 3; 500/501 -> 4; 400/401 -> 5. `AreEnemiesByPlayerIndex`: пираты (`-2`) враги всем, коалиции 0 и 1 враги друг другу, торговцы/добытчики/наёмники (команды 3/4/5) ни с кем не враги (кроме пиратов), `-3`/`-4` (обломки/нейтральные) не враги никому. `AreAlliesByPlayerIndex`: внутри команды (кроме пиратов), 3/4/5 союзны только внутри своей команды.

## 2. Отношения

- Дипломатии и перемирий нет (Q25 A*): `FactionModel.BaseHostile(a,b)` - статическая матрица: пираты враждебны всем другим фракциям, коалиция A против коалиции B, остальные пары мирны; внутри фракции/коалиции - союз (Q24 B). Изменяет отношения только капитуляция (этап 6d, `WarSystem.IsHostile`: после капитуляции коалиции A и B не воюют, мир остаётся песочницей). С 013 вражда динамическая и в радаре/СПО (`RadarStepContext.IsHostile` -> `WarSystem.IsHostile`), и в карте войны (`MapDescription.Relation` с 016: не-враги - `Neutral`), и в ИИ; статическая матрица применяется только без `StrategyState`.
- Пираты часто обитают в астероидных полях (владелец 26.12.2026 15:14): стартовые 8 баз и 16 флотов пиратов привязаны к полям (`StrategyInitializer.cs:93-112,249-272`); юниты добывающих компаний и наёмников (спавн/контракты) - этапы 7-8/12.

## 3. Репутация игрока (общая на команду, О-5)

- Модель - **своя в Core** (`FactionState.Reputation`: `SortedDictionary<int,float>`, ключи 0..5, clamp [-100, 100]), а не `CareerGameModeManager`: репутация должна считаться детерминированно в `SimHarness`, переживать сейв v4 и синхронизироваться в коопе (этап 13). `CareerGameModeManager` остаётся ванильной карьерой и модом не используется.
- Старт: 0 у всех фракций (наёмник, фракция не доверяет - Q28). Тиры (`FactionModel.ReputationTier`): `Hostile` <= -50, `Untrusted` < 25, `Friendly` < 75, `Allied` >= 75. В этапе 6 тиры и значения - данные и события; влияние на цены/доступ к кораблям/товарам и приглашения - этап 12 (Q94, сложная в упрощённом виде).
- Изменения (`FactionModel.ApplyPlayerAction`, вызов - `StrategySim.RecordPlayerAction`, событие `PlayerAction` + новость):
  - `BattleAid` (игрок помог фракции в бою против её врага): фракция +5, её враги -5; контроль сектора: фракция +8, соперник-коалиция -8;
  - `DestroyedEnemyStation`: фракция +10, враг -15; контроль сектора: фракция +10, враг -10;
  - `CapturedEnemyStation`: фракция +15, враг -20; контроль сектора: фракция +15, враг -15;
  - `AttackedFaction` (игрок атаковал фракцию): фракция -25, её враги +5; контроль сектора: атакованная коалиция -10; контроль сектора принадлежит только коалициям (действия против пиратов/торговцев/компаний/наёмников контроль коалиций не двигают).
  - Неизвестная фракция - `ArgumentException` (без тихой деградации).
- В этапе 6 вражда/союз по умолчанию не зависят от репутации: враги по `WarSystem.IsHostile` (`BaseHostile` + отмена A/B после O-8). Репутация - вход для этапа 12 (цены/доступ) и для реакции ИИ: своя коалиция игрока с репутацией `Hostile` <= -50 преследует игрока (O-10), а после капитуляции победитель игрока не преследует (T49, см. `Tech_War.md`). `StrategyTickContext.PlayerAssets` в runtime заполняет `StrategyRuntime.FillPlayerAssets` (локальные корабли игрока; станции - этап 7.1/8).
- 8.5 (Q125, `docs/Tech_Economy.md` §13): репутация - вход рынка станции `StationMarket`: продажа `super_engine` на станциях фракций `Station/Hub/Shipyard` (фракции 0, 3, 4, 5; B - пока не вражда; пираты нет) в `Middle`/`Late` фазе при репутации фракции станции `>= SuperEngineReputationThreshold` (25, тир `Friendly`); ниже порога - отказ `low-reputation`. Тиры и значения репутации (`ReputationTier`, `ApplyPlayerAction`) не менялись; цены обычных товаров от репутации - этап 12. `ValidateFactions` требует явные ключи репутации 0..5 (M-05: отсутствующий ключ не читается как 0 для гейта).

## 4. Таблица решений О-5/7/8/9/10 (подпись владельца 27.12.2026 16:06)

| Код | Вопрос | Решение владельца (27.12.2026 16:06) | Реализация (этап 6) |
|---|---|---|---|
| О-5 | Q91 + Vision §11.5: деньги, репутация, флоты, базы, территории, выход игрока | Общее на команду: общие деньги, репутация, флоты, базы, территории; при выходе игрока корабли остаются команде и дематериализуются в записи | репутация команды в `FactionState` (одна на `StrategyState`); кооп-синхронизация - этап 13 |
| О-7 | Q26: порог капитуляции | Контроль < 40% контрольных точек непрерывно 2 ч; мать-корабль - потеря -15% контроля, не поражение (Q37) | `StrategyTuning`: `CapitulationControlShare=0.40`, `CapitulationHoldTicks=7200`, `MinCapitulationTick=36000` (10 ч, 20% срока 50 ч), `MotherShipLossPenalty=0.15`; контрольные точки = сектора + живые станции; `WarSystem` |
| О-8 | Q5: что после победы | Песочница, война завершена: новость + запись в `WarState`; проигравший прекращает войну, остатки становятся пиратами; мир и прогресс остаются, новая война не стартует | `WarState.WinnerFactionId/CapitulatedTick`, `WarSystem.IsHostile`, `ConvertToPirates` (кроме pinned-записей игрока) |
| О-9 | Q3: помощь фракциям в территориях | Бои и захват станций: реальные действия меняют контроль сектора и репутацию; миссии/контракты - позже | `RecordPlayerAction`/`ApplyPlayerAction` |
| О-10 | Q10/Q29/Q163: реакция на силу игрока | Порог силы + действия: при сумме мощи флотов и станций >= порога (10 = 1 Large) вражеская коалиция выделяет флот на позицию игрока; мелкий игрок - реакция за грабежи/атаки | `StrategicAI` (`PlayerThreat`, `HuntPlayer`), `PlayerThreatThresholdPower=10`; физическая охота - этап 7 |

Ответы получены через question-тул 27.12.2026 16:06 (все пять - рекомендованные варианты `*`); дословные формулировки - `specs/012-stage6/requirements.md` источник 2, `specs/012-stage6/plan.md` §3.1.

## 5. Что не проверено / отложено

- После капитуляции вражда A/B снята и в реальном симе (`GlobalWarSimModeManager.AreEnemies` спрашивает `WarSystem.IsHostile`), pinned-корабли бывших коалиций не воюют друг с другом; власть секторов после капитуляции не перераспределяется (песочница О-8). Влияние репутации на цены/доступ и контракты (этап 12; порог `Friendly` для `super_engine` - 8.5), юниты добывающих компаний и наёмников (этапы 7-8), кооп-синхронизация репутации и правило выхода игрока из кооп-сессии (этап 13), перекраска/иконки новых фракций в UI (этап 12).
