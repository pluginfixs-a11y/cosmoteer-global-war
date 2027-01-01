# Bughunt 8.8 — bugs lens: cross-stage seams 6↔7↔8 (beam-03)

Scope: StrategicAI.cs, FactionModel.cs, WarState.cs, TerritoryState.cs, StrategySim.cs, GlobalWarSimModeManager.cs, StrategyRuntime.cs, RadarRuntime.cs, WarMapGui.cs, StationLod.cs. Read-only; verified against source. Previous 018 audit consulted (no re-listing of closed findings).

[minor] [src/GlobalWar.Core/AI/StrategicAI.cs:221] — StationUnderThreat не исключает флоты, уже находящиеся в pending real-battle паре: такой флот всё равно считается атакующим и оттягивает защитника на перехват корабля, который в реальном бою не может быть перехвачен → добавить `|| InPendingPair(state, fleet)` в условие пропуска на строке 220. Риск: низкий. Проверка: StrategicAITests.

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:1785] — backfill туннелей при загрузке выполняется только при `Tunnels == null`; пустой список (Tunnels.Count==0) пропускает EnsureRecords/InitializeFromStations, активные туннели не инициализируются до первого тика → условие `Tunnels == null || Tunnels.Count == 0`. Риск: низкий. Проверка: код/миграция.

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:803] — NormalizeWrecksV6 создаёт список при null, но не удаляет null-элементы внутри; валидация отклоняет сейв с null-записью обломка → `RemoveAll(w => w == null)` перед подсчётом maxId. Риск: низкий. Проверка: код/тест.

[minor] [src/GlobalWar.Core/Territory/TerritoryState.cs:196] — station rebuild (StrategySim.TickStations) восстанавливает Health/Inventory, но не вызывает TerritoryState-хук: контроль сектора, потерянный при OnStationDestroyed, не восстанавливается при восстановлении станции → добавить восстановление контроля (или явный хук OnStationRebuilt) при rebuild. Риск: средний (баланс территорий). Проверка: гипотеза, нужен сценарий SimHarness.

[minor] [src/GlobalWar.Core/Strategy/StrategySim.cs:296] — rebuild станции ставит Health=1 и Defense+=bonus, но не сбрасывает CaptureImmuneUntilTick (остаётся от предыдущего захвата) → перезахват сразу после rebuild может быть заблокирован/разрешён некорректно → сбросить `station.CaptureImmuneUntilTick = 0` при rebuild. Риск: низкий. Проверка: код.

[minor] [src/CosmoteerGlobalWar/Strategy/StationLod.cs:185] — adopt junk-станции вызывает MarkStationDestroyedSafe, который при world==null (fail-closed) ставит DestroyedAtTick без DestroyStation: не начисляются war-счётчик, территория, страховка и обломок → либо гарантировать world!=null на этом пути, либо вызывать DestroyStation при наличии world. Риск: средний. Проверка: гипотеза (world обычно есть).

[quickwin] [src/GlobalWar.Core/AI/StrategicAI.cs:49] — `state.Factions ?? new FactionState()` при null создаёт пустую репутацию и теряет данные; заменить на ранний return/throw, чтобы не маскировать битый сейв → `if (state.Factions == null) return;`. Риск: низкий. Проверка: код.

[quickwin] [src/CosmoteerGlobalWar/Gui/WarMapGui.cs:2008] — маркер уничтоженной станции остаётся на карте с pointFaction=-1 (нейтральный); если требуется скрытие, добавить `if (liveStation.DestroyedAtTick > 0 || liveStation.Health <= 0f) continue;` при отрисовке маркера. Риск: низкий. Проверка: гипотеза (дизайн-решение).

Итог: 0 blocker, 0 major, 6 minor, 2 quickwin.
