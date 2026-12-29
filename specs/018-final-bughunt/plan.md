# 018: финальный багхант и закрытие этапа 6 — план правок

Дата: 29.12.2026. База: коммит `51de376`. Отчёты: `reports/` (14 файлов), триаж: `reports/INDEX.md` (F01-F67).

## Требование владельца (дословно)

> в целом достаточно нравится. проведи финальный багхант и думаю можно будет закрыть этап 6

Приёмка этапа 6 владельцем 29.12.2026: «в целом достаточно нравится»; закрытие этапа 6 фиксируется после закрытия blocker/major этого багханта и зелёных гейтов.

## Объём

Только подтвержденные находки `reports/INDEX.md` (2 blocker, 17 major, выбранные minor/quickwin). Вне объёма: этап 7+, ранее отложенное T02/T04/T26/T35/T36/T55/T56/T66/T70/T75/T81, R19, станции/вышки как свои источники контактов, крупные рефакторинги. Изменения поведения игры не вводятся, кроме исправления ошибочного (скрытие имени непознанного, отмена охоты после мира, сохранение home-станции pinned-флота).

## Шаги

- [x] **Ш1. Конфиг: конечность и пределы (F21/F22 blockers, F08/F09, F23, F24).**
  - `src/CosmoteerGlobalWar/BoostConfig.cs`: `BoostTuning.Validate()` - `double.IsFinite` на всех числовых полях + разумные верхние пределы (`ChargeSeconds/RecoverySeconds <= 3600`, `BaseMultiplier/MaxMultiplier/BonusPerSuperEngine <= 1000`, массы `<= 1e8`, масштабы `<= 100`, `Recovery*Scale <= 100`); `LoadOrCreate` первый `Save` обернуть в try/catch с логом (как ветка миграции).
  - `src/GlobalWar.Core/Radar/RadarTuning.cs`: `Validate()` - `float.IsFinite` для всех float-полей (включая `CabinClarity`, `FalseContactChance`, `SnapshotBlendSeconds`, `OverlayFade*`, `Lock*`, `Rwr*`, `Signal*`); без «верхних» пределов, кроме существующих диапазонов.
  - Тесты (`tests/GlobalWar.Tests/GlobalWarConfigTests.cs`, `Radar017Tests.cs`): `BoostTuning`/`RadarTuning` проверяются перебором ВСЕХ числовых свойств (рефлексия по `double`/`float`/`int`-свойствам: подставить `PositiveInfinity`/`NaN` и убедиться, что `Validate()` не пуст; для int-полей - только существующие диапазоны); отдельно JSON `1e400` (`ChargeSeconds`, `ConeRangeFactor`) отклоняется `Load`/`ValidateAll`. `BoostConfig.cs` линкуется в тестовый проект (`GlobalWar.Tests.csproj:18`), `RadarTuning` - в Core.
- [x] **Ш2. Хоткей радара (F18, F23, F19).**
  - Вынести game-free синтаксис в `src/CosmoteerGlobalWar/BoostConfig.cs` (файл линкуется в тесты): `public static class GlobalWarHotkeySyntax` с `TryParseRadarHotkey(string? text, out string modifier, out string keyName)` - `Split('+', StringSplitOptions.TrimEntries)` без `RemoveEmptyEntries`; пустая часть или >2 частей - невалидно; `modifier=""|"Shift"|"Ctrl"|"Control"|"Alt"`; основная клавиша не пустая и не `Shift/Control/Alt/Ctrl` (нормализованные имена модификаторов запрещены как основная клавиша; остальное имя проверяет `GlobalWarHotkey.TryParse`).
  - `src/CosmoteerGlobalWar/Radar/RadarHotkey.cs`: `IsValid` и `TryCreate` используют `GlobalWarHotkeySyntax.TryParseRadarHotkey` (оба `Split` убрать), `TryCreate` затем парсит `keyName` в `ViKey` и создаёт `CustomInput`.
  - `RadarRuntime.cs`: в лог `RADAR config applied` добавить `lock=`; тесты `GlobalWarConfigTests`: (а) `GlobalWarHotkeySyntax.TryParseRadarHotkey` отклоняет `"Shift+"`, `"+O"`, `"Shift+Shift"`, `"Ctrl+Alt"`, `"Shift"` как основную, принимает `"Y"`, `"Shift+O"`, `"Ctrl+O"`, `"Alt+O"`, `"O+"`? нет - отвергает; (б) хук `RadarHotkeyValidator` на `badRadar.Radar.LockHotkey="NOTAKEY"` даёт ошибку `Radar.LockHotkey`.
- [x] **Ш3. Мод: устойчивость (F16, F47, F50, F64, F65, F48; F01 - в Ш5).**
  - `GlobalWarModeManager.cs`: в генконструкторе вычислить `initSummary = InitSummary()` до `Limits.SetWorldRadius`/`Active`/`SetCurrentGame`, лог после (при исключении статики не тронуты); в `Update()` обернуть вызовы после `base.Update()` (кроме `base`) в try/catch с `ModEntry.LogOnce("MODE update error: ...")`.
  - `World/WorldAnchors.cs`: чтение `ship.WorldCenter` и `Add` перенести в существующий try/catch (обе перегрузки).
  - `World/AsteroidFieldLod.cs`: post-spawn позиционирование/регистрация в try/catch; при ошибке удалить ship и вернуть false (без orphan с тегом).
  - `ModEntry.cs`: `LogOnce` - предел `LoggedOnce.Count >= 4096` (не добавлять/не логировать или clear; выбрать: если >= 4096 - не добавлять, логировать всегда? нет: `if (LoggedOnce.Count >= 4096) return;` до `Add`).
- [x] **Ш4. Радар: Core (F35-F40, F36).**
  - `RadarSystem.cs`:
    - миграция `fleet/convoy -> ship`: для не-Wreck раскрывать `Identity/Name/ClassLabel/ShipCount/PartCountEstimate` только при `moved.Classified`; иначе `Unknown/"",0,0` (Wreck как сейчас); проверки в `Radar017Tests` (миграция не раскрывает неизвестного) + обновить старый `Step_Migration_UpdatesIdentityAndLabelsBeforeClassification` под модель 017 (после классификации).
    - `dt`: `float dt = float.IsFinite(ctx.Dt) && ctx.Dt > 0f ? ctx.Dt : 0f;` (NaN/Inf → 0), тест `Step_NonFiniteDt_TreatedAsZero`.
    - `c.Illuminated` = геометрия лучшего корабля (active, blocks>0, target alive, dist<=DetectionRange(best,target,bestProfile,neb), InSector) - как в `UpdatePlayerLocks`; `TryTogglePlayerLock`/`CanLock` используют это поле; тест на контакт, освещённый другим кораблем, но не best (не лочится, reason `not_lit`).
    - пассивный best: пересечение луча не раскрывает и не обновляет контакт (`if (... && observer.BestActive)`), тест `Step_PassiveBest_BeamDoesNotRevealOrRefresh`.
    - `SweepDegreesAt`: `!double.IsFinite(time)` → `0f`.
    - `timeRewind`: `ctx.Time < observer.LastStepTime` (строго), тест микро-отката при Sphere.
- [x] **Ш5. Радар: мод-GUI (F01, F02, F03, F04, F29, F18).**
  - `RadarRuntime.cs`: вынести сбор выбранных судов `Sim.PlayerInput.SelectedShips` (сейчас встроен в `Step`: `:749-769`, выбор наблюдателя `:920-966`) в `FillSelectedShipKeys(Sim, HashSet<string>)`; в `Update` до `HandleHotkeys` заполнить `_pendingSelectedShipKeys`, сравнить с `_lastSelectedShipKeys`; при изменении и `_steppedOnce` выполнить `Step(...,0f)` + `UpdateContactLog/LockLog/RwrLog` (пин/сброс до хоткеев и клика; на паузе работает); в `Step` - тот же helper; в `OnGameStarting` (`:287,:306-307`, где чистятся `_steppedOnce/_selectedShipKeys`) чистить `_lastSelectedShipKeys`/`_pendingSelectedShipKeys`; `BestShipName` в `else` (`:1125-1129`) не искать заново.
  - `RadarGui.cs`: для `IsEdgeOnly` альфа `MathF.Max(0.12f, ContactAlpha(c,tuning)) * fade` (пол `0.55f` оверлея не трогать); `DrawWorldBoundaryArc`: `if (!TryWorldToUi...) { hasPrev=false; continue; }`, точки вне `viewRect` пропускать и сбрасывать `hasPrev`; fallback `TryGetContactPos`: `float.IsFinite(contact.RangeMeters)`.
- [x] **Ш6. Стратегия, война, ИИ (F05, F06, F41, F42, F44, F45, F66, F67).**
  - `War/WarState.cs` `ConvertToPirates`: перед конвертацией станций собрать `HomeStationId` pinned-флотов проигравшего и эти станции не конвертировать в пиратов; после `ConvertToPirates` в `ApplyCapitulation` сбросить `HuntPlayer/Attack/TargetPosition/TargetStationId/LastOrderTick` у охотников победителя (`FleetRecord` с `FactionId==winnerFaction && HuntPlayer`).
  - `AI/StrategicAI.cs`: `hostileToPlayer` считать в начале `DecideCoalition` (после капитуляции); при `!hostileToPlayer` сбрасывать `HuntPlayer` у флотов этой фракции (Patrol, null, 0); `StationUnderThreat` пропускает `fleet.State == FleetState.Retreat`.
  - `Strategy/StrategySim.cs`: `CaptureStation` ставит `Health = Math.Clamp(MathF.Max(0.5f, (state.Tuning ?? new StrategyTuning()).StationCaptureHealth + 0.15f), 0f, 1f)`; тест на `state.Tuning.StationCaptureHealth = 0.8f` до `StrategySim.Tick`.
  - Core-правило для mixed-демата: `StrategyRuntimeRules.ShouldDematerializeMixed(bool isMixed, bool isPending, bool isBusy)` (Core, `StrategyRuntimeRules.cs`) + тесты `MixedDematerialize_SkipsPendingAndBusy`, `MixedDematerialize_AllowsIdleMixed`; `StrategyRuntime.cs`: `DematerializeMixedRecords(game, strategy, maxR, now, pendingKeys, busyKeys)` вызывает правило (пропуск `pendingKeys`/`busyKeys` и активных `_matJob/_dematJob`), после первой попытки mixed-демата выходит из обоих циклов (не более одной записи за pass); preflight dead-mapping не трогать (F46 отложен); пустые catch в `FillPlayerAssets` (601/635) логировать `LogOnce`; `junkPos` fallback на `FindShipRecord(...).Position` + лог.
  - Тесты (`WarTests.cs`/`StrategicAITests.cs`/`TerritoryTests.cs`, новые имена): `War_Capitulation_PinnedFleet_HomeStationKept` (pinned-флот проигравшего + его home-станция: после `WarSystem.Tick` станция не пират, `TickFleets` дома респавнит/не дренирует), `AI_Capitulation_ClearsExistingWinnerHunter` (флот победителя с `HuntPlayer=true` до тика 301 → после тика снят), `AI_ReputationRestored_ClearsHuntPlayer` (`hostileToPlayer=false` при PlayerFactionId==factionId и высокой репутации), `StationCaptureHealth_HighThreshold_NoInstantRecapture` (`StationCaptureHealth=0.8`, после захвата `Health > 0.8`), обновить существующие при необходимости.
- [x] **Ш7. Карта войны (F13, F14).**
  - `WarMapGui.cs`: `StrategyMapHash` включает `CoalitionACapitulated/CoalitionBCapitulated`; `_inspectorDirty` по смене `LastEventId` только если `_selectionInfo == null`.
- [x] **Ш8. Скрипты и SimHarness (F25, F26, F32).**
  - `scripts/build.ps1`: перед `dotnet build -o $out` удалить `$out` и создать заново, затем копировать `mod/*` (без stale логов/конфигов/pdb).
  - `scripts/prepare-test-profile.ps1`: копировать только белый список `mod.rules`, `GlobalWar.dll`, `A_GlobalWarCore.dll`, `ships`, `strings` (как `install-mod.ps1`), с проверкой наличия; старые `global-war.log`/`globalwar.json` не переносить.
  - `tests/GlobalWar.SimHarness/Program.cs`: для всех value-флагов (`--hours --seed --radius --report --records --bucket-minutes`) проверять `i + 1 < args.Length`, парсить через `TryParse` с `InvariantCulture` и ловить `FormatException/OverflowException`; `--hours/--radius/--bucket-minutes` - конечные и > 0, `--records` >= 0; при ошибке - сообщение в stderr и exit code 2 (без `IndexOutOfRangeException`).
- [x] **Ш9. Документация (F20, F31, F33, F54-F61, F19).**
  - Числа (один способ счёта: `dotnet test` total; ключи строк - число присваиваний `GlobalWar/... =` в каждом файле, уникальные имена отдельно; сейчас 222 ключа в каждом файле (220 уникальных имён), новых строк план не добавляет): тесты 442+ (факт после Ш1-Ш8), дата 29.12.2026 (017/018); обновить `README.md`, `docs/plans/roadmap.md` (статус + закрытие этапа 6), `docs/Tech_Radar.md` (строка 132: 442+/222/220 и дата; ссылка: заменить `RadarRuntime.cs:631` на `:700`), `docs/Tech_War.md` (222/220), `docs/Tech_Mode.md` (§5 live-настройки + обновить §13, при необходимости новый §14 с 017/018), `docs/Tech_Sim.md` (строка 10 - пометить «на 26.12.2026, 191/191»), `docs/Tech_Base.md`, `docs/Tech_World.md`, `docs/Tech_Coop.md`, `docs/Tech_Perf.md` (актуальная архитектура 8 мс/кадр + числа 50 ч/1000), `AGENTS.md` (структура `Radar*` без устаревшего числа, итог 018; строк ≤60 - новую строку не добавлять, заменить/объединить существующую), `docs/Next_Prompt_Radar_2026-12-26.md` (пометка исторического пути).
  - `specs/018-final-bughunt/audit.md`: ход, триаж, что починено/отложено, ложные/дубли, гейты, числа, установка, ссылки на Goldfish-отчёты.
  - `docs/plans/roadmap.md` (раздел «Статус на 29.12.2026»): этап 6 закрыт по приёмке владельца «в целом достаточно нравится» + финальный багхант 018; ссылка на `scorecard.md` (этап 6 = 84 > 80, 0 blocker/major; общий итог 84), честный caveat: этап 2 = 76, G1 на 18 патчах - ручная проверка владельца на 2 ПК.
- [x] **Ш10. Гейты и закрытие.**
  - `dotnet test` (все тесты, включая новые) и `pwsh -File scripts\build.ps1`; `SimHarness` 50 ч `--determinism`. Ш6 меняет стратегию: хэш может измениться - зафиксировать новый/старый, сверить DoD этапа 6 из `docs/plans/roadmap.md:163`: смены контроля `sectorCaptures >= 10`, `stationBuilt >= 1`, `stationDestroyed >= 1`, капитуляция не мгновенная (`capitulationTick >= 36000`), `invariants=0`, `negative=0`, `nan=0`, `outside=0`, события/новости есть; при смене хэша обновить числа в доках с причиной.
  - Чистый смоук `.test-run` на новой сборке (логи без старых строк, `PATCHES applied=18 failed=0`, ошибок 0; проверить смену выделения на паузе и отсутствие применения `O`/`Shift+O`/`Y` к старому наблюдателю - лог `RADAR observer changed ... reason=pin`/`best old=... new=...`, при технической невозможности в смоуке - записать в audit как ручную проверку), `install-mod.ps1` при закрытой игре (бэкап, хэши DLL).
  - Код-ревью `reviewer` (`opencode-go/deepseek-v4.1-flash`, 1 проход, до 2 раундов, промпт без плана/прошлых находок); Goldfish drift-check (1-2 `hy4-flash`, с путями `audit.md`/`INDEX.md`); точечный повторный багхант 2-4 агентами изменённых областей (радар, конфиг/мод, стратегия/война, доки) - по правилам `bughunt`, отчёты `reports/recheck-*` и обновить `INDEX.md`.
  - Коммит и push `origin/main`, память, финальный отчёт с строкой `багхант: ...` и `ревью: ...`.

## Отложено (осознанно, не блокирует закрытие этапа 6)

F07 (репутация после O-8 через статическую матрицу; меняет API), F10 (гонка visibility при фоновом сейве; JSON цел), F11 (перезапись битого конфига из UI; boot fail-closed уже есть), F12 (подписи карты при смене языка), F15 (устаревшее превью маршрута на открытой карте), F17 (порядок Save/Apply в настройках), F27/F28/F30 (перф-аллокации и O(N) на больших N; бюджет выполнен), F34 (мёртвое поле nit), F43 (тайминг pending-real), F46 (узкая гонка preflight), F49 (лимит радиуса >5M - нужно решение владельца), F51/F52 (будущие call sites/редкий rewind буста), F53 (MP-guard при отсутствии прямого вызова), F62 (имена отчётов в первоисточнике), F63 (реструктуризация истории AGENTS).

## Риски

- Изменение порядка проверки в `TryTogglePlayerLock`/`CanLock` и пассивного луча может изменить поведение мульти-корабля; покрыть тестами и сверить смоуком.
- Правки `WarState`/`StrategicAI` могут изменить 50 ч прогон (PlayerAssets пуст в SimHarness, но проверить хэш и инварианты; при смене хэша - обновить числа в доках с объяснением).
- Доки: массовая замена чисел - аккуратно, не ломать ссылки; `AGENTS.md` ≤60 строк.
