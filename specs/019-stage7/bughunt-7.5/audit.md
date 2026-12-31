# Багхант 7.5 и совместимости (итерация 023b): аудит

База: `14f94f2` (7.5 `6d87cbb`, коммит после ревью/Goldfish drift-check). Запрос владельца 31.12.2026: пройтись по 7.5 багхантерами и отдельно проверить совместимость с предыдущими подэтапами. 12 отчётов `iceman-contributor-free` в `reports/`, сводка `reports/INDEX.md`, план `plan.md` (Goldfish до кода).

## Итог триажа

- 42 строки: 0 blocker, 12 major, 25 minor, 3 quickwin, 1 nit, 1 гипотеза.
- Подтверждено 40, ложных 1 (`03-5`: `RefreshCanExecuteCommands` — смоук показал `canExec=True`), отклонено как намеренное/не-баг 3 (`03-4` точное восстановление `Crew=0`; `08-4` em dash в дословной цитате требований; `11-2` pinned-флоты получают приказы — намеренное поведение 7.5), 1 дубль по корню (`12-1` = `01-3` captured).
- Чиним 32 (все major + дешёвые minor/quickwin), отложено 6 (`03-1`, `03-3`, `05-3`, `07-6`, `08-2`, `08-3`).

## Ключевые подтверждённые major (детали в INDEX.md)

1. `RealBattleTracker.Sync` (`01-3`, `12-1`, `12-2`): любой change faction станции считался `captured` с победителем = текущая фракция станции. Захват одной армией помечал sibling-бои другой армии той же коалиции (лишние `RealBattleResolved`/cooldown), захват третьей стороной давал reject, конвертация станции в пиратов при капитуляции — ложный `captured`/`resolve-false`.
2. `StrategySim` (`01-1`, `01-2`): захват материализованной станции шёл при паре со станцией + другой pending-паре; S-пара создавалась без учёта кулдауна `NextBattleTick`.
3. `StrategyRuntime` (`02-1`, `02-2`, `04-1`): fallback-Move к движущейся цели не переиздавался (кэш без позиции, проверка только `MoveCommand.IsValid()`); pinned-флот без стратегической цели пропускался до выдачи команд и до Q113-guard (AI-буст мог не отмениться).
4. `StationLod` (`07-1`..`07-4`): планировщик вытеснял станцию из pending-пары (бюджет 16 переполнялся), исключение alive-check трактовалось как гибель станции, пути гибели не бампали `LiveRevision`, fail-closed оставлял осиротевшую S-пару.

## Совместимость

- **7.4 станции** (`09`): контракты 7.4 целы (бюджеты 16/200, радиусы 30/35 км, теги/adopt/demat/remat, `IsMaterialized` JsonIgnore, станции вне сетки/автобоя, S-ключи в валидации/prune, owner sync, HP clamp); найден 1 minor (NaN-нормализация без `OnRecordMutated`) — чиним.
- **7.1-7.3** (`10`): giant/sun-safe/лимиты не сломаны; найдено: пиратский слот не проверял зазор до станций (на 100k кольца пересекаются), респавн мог ставить флот в занятое поле, устаревшая строка `Tech_World.md:114`, 50ч `Validate` без инвариантов пиратов, theory без зазора до станций — все чиним.
- **Стадии 1-6** (`11`): prewave-фиксы на месте (RadarGui click, WarMap `_inspectorUrgent`, Boost AiStarted/human/modeAllowsBoost, BaseHostile, pending-siege guard, PatrolCenter retarget, health<=1, Serialize no-mutate, S-пары); 1 minor `ConvertToPirates` (мёртвая пиратская станция) — чиним; pinned-приказы — намеренно.
- **Швы Core↔мод↔сейв** (`12`): captured-логика (шаг 1), каноничность pending-ключей (`F01:F2`), станция без junk/sim-check в `TryGetLiveShipForUnit` — чиним.

## Ложные утверждения (не всплывать снова)

- `03-5`: `RefreshCanExecuteCommands` не no-op — в смоуке 7.5 после вызова `canExec=True cp=750/418 providers=3 oper=3` (`D:\Temp\gw75_smoke_combat.log`, строка DEV75 tick=555; сам лог смоука проверяет поведение).
- `08-4`: em dash в `specs/019-stage7/breakdown.md:170` — дословная цитата требований `roadmap.md:174`, не правим.

## Отложено (причины)

- `03-1` `CaptureSummary` частичная мутация при редком throw — рефакторинг в общий буфер позже (не влияет на штатный путь).
- `03-3` `ClearAttackTargetForSnapshot` сбрасывает лишние confirmed-команды — для снимка приемлемо (после ремата команды перевыдаются).
- `05-3` переполнение `int` `NextFleetId`/`NextShipId` — латентно (2 млрд id), потребует long в схеме.
- `07-6` исключение после `FinishStation` — узкое окно логирования, `FinishStation` уже в try с удалением корабля.
- `08-2`/`08-3` автотесты runtime-гардов `BoostManager`/`StationLod` — Unity-зависимые классы, покрыты смоуком/ревью; тест-сим отдельно.

## Проверки (заполняется после кода)

- `build.ps1`, 50 ч `--determinism`, чистый смоук `.test-run`, Goldfish drift-check, `reviewer` (`hy4-flash`), `install-mod.ps1`, коммит/push — см. раздел «Итог» ниже.
## Итог проверок (7.5.1)

- Код: шаги 1-5 `plan.md` выполнены (Core/мод/тесты/доки); Goldfish плана — 4 major/3 minor учтены до кода (`HasOtherPendingPair` новый метод, живые станции в Validate/prune, `SimHarness` только `Kind=Pirate`, `ClearAttackTargetForSnapshot` после `spawnPos`, `now=0` до try, `PrepareForSnapshot` в `Unbind`/`AdoptExisting`, отдельный `_runPassPendingScratch`).
- Тесты: `build.ps1` — **591/591** (было 580; +11: `Stage75Tests` 10 новых `[Fact]` + theory с зазором до станций, `GlobalWarStateTests` 1), 0 ошибок.
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_75.json`): `DETERMINISM ok hash1=f30da32774257011 hash2=f30da32774257011`, `invariants=0 negative=0 nan=0 outside=0`, `battles=519 events=3755 lostFleets=216 lostConvoys=48 stationBuilt=1169 stationDestroyed=1242 stationCaptured=280 sectorCaptures=94 resettles=19 capitulations=1 capitulationTick=36000 winner=0 maxFullControlTicks=7200 fronts=9 shareA=0.859 shareB=0.141`, `tickAvgMs=0.1055 tickP99Ms=0.2508`; хэш изменился осознанно (респавн пиратов: выбор незанятого поля/перебор/зазор 1500, зазор до станций 2000, живые станции в prune/validate, captured-логика).
- Чистый смоук финальной сборки (`D:\Temp\gw75_smoke_final.log`): `PATCHES applied=30 failed=0`, `BOOT ok`, `STRAT fleet ai ok=Normal`, `station blueprints ok=16 missing=0 ai=1/1`, `adopt tagged=13 stale=0`, `STRAT cmd record=F45/F174/C10058/C10075`, `station materialize S20048 ms=10.0 loadMs=178`, `S20080 ms=4.6 loadMs=105`, 0 ошибок; `DEV75` в DLL нет.
- Сборка: `GlobalWar.dll` 390144 Б SHA256 `98195903C1FB04711B8D4B8F8D988D9627E96948CAEAAE087019DAE15B2D12E4`; `A_GlobalWarCore.dll` 285184 Б SHA256 `A8216B51C543F33A4A2AE55DBCAA86F25DAE2A5803091CFD6C7FBA1F8F1CCD77`.
- Коммит: `d090fd0` (push `main -> origin`); профиль владельца обновлён (`install-mod.ps1`, бэкап `settings.rules.bak-globalwar-20261231-013806`, SHA256 установленных DLL совпадают с `build\mod`).
