# Goldfish плана 7.5: повторный проход (hy4-flash)

4 major прохода 1 закрыты в плане (гейт station-пар, `BaseHostile` в `ResolveRealBattle`, круг по базам + `PatrolCenter` у поля, замена `AttackCommand` перед снимком); API сверены.

- major | `TickStationSieges` | безусловный `IsUnitInPendingPair` сбрасывал флот до ветки `CaptureStationByShip`, чьё условие требует pending-пару `S<id>:F<fleetId>` -> захват недостижим | пропускать только pending-пары без `S<id>` этого флота / проверять захват до пропуска.
- major | `TickContacts` | станции в `units` без исключения из сетки -> `a.Convoy!.NextBattleTick` NRE и автобой со станцией | исключить `Station` из сетки/автобоя, station-пары отдельной веткой.
- major | шаг 3/7 `StrategicAITests.cs:188` | снятие `IsPinned`-скипов ломает `AI_PlayerThreat_ThresholdCooldownAndHuntOrder` (pinned fleetA -> Attack -> fleetB на оборону -> O-10 не находит охотника) | обновить сценарий теста (fleetA Medium с нечётным id) + отдельный тест pinned-приказа.
- major | `Iteration015Tests` | канонический ключ `F1:S7`, поэтому `TryParsePairKey("S7:F1")` остаётся false | ассертить `PairKeyFor == "F1:S7"`, `"F1:S7"` true, `"S7:F1"` false.
- minor | `ConvertToPirates` | формулировка про `HomeStationId` | оставить ссылку на `pinnedHome` при отсутствии пиратской станции (валидно, игнорируется `TickFleets`).
- minor | Q113 | при смене move/retreat -> patrol/hunt активный AI-буст не отменялся | при `!modeAllowsBoost` вызывать `CancelAiBoost` (гейт `AiStarted`).
- minor | `CloseForWipedUnits` | сила станции до `DestroyStation` ещё живая и искажает победителя | `S<id>` не через `CloseForWipedUnits`: `DestroyStation` (Health=0, пара снята) -> `Sync` закрывает как `separated`.

Все 4 major и minor учтены в плане и коде.
