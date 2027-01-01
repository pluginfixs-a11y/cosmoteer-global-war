# Tech_Perf: порог тяжёлых боёв, материализация и бюджет (Этап 5)

Дата: 26.12.2026. Основание: `specs/006-strategic-layer/plan.md` §3.6, §6; roadmap Этап 5/7 (перф-гейт G2). Числа - только из логов и замеров этой сборки (Ryzen 5 5600, 32 ГБ, RX 580; изолированный профиль 425k, RU, 1920x1080 Dpi125).

## 1. Порог материализации и бюджет

- Вход в активную зону: 30 км от ближайшего якоря игрока (SP Main - корабли локального игрока, Observer/DevShow или корабля нет - камера); выход: 35 км (гистерезис 5 км).
- Бюджет активной зоны: 200 реальных кораблей движка (`StrategyConstants.RealShipBudget = 200`, диапазон владельца 100-200, `MinRealShipBudget = 100`, `MaxRealShipBudget = 200`; 50v50 = 100 кораблей влезает). Считается сумма `Ships.Count` всех материализованных записей + новой записи; если новая запись не влезает - она ждёт, пока вытеснение не освободит место.
- Вытеснение (`MaterializationPlanner`): сначала записи вне 35 км (дематериализация), затем при превышении бюджета - самые дальние некритичные записи (сортировка по расстоянию убыв., затем Id); критические (коалиция 0, сторона игрока) и записи игрока не вытесняются, пока есть другие. Целые записи: повторный id в `ToMaterialize` не попадает.
- Историческая модель этапа 5 (до 015): одна запись за проход 0.25 с, полная материализация в одном Update. С 015 (актуально на 018) материализация идёт пошаговым `MaterializeJob` с бюджетом 8 мс/кадр (`StrategyRuntimeRules.MaterializationFrameBudgetMs`), дематериализация - под 6 мс/кадр; в проходе 0.25 с не более одной новой записи на каждый вид job. Порядок: mixed-rollback (018: не более одной записи за pass, пропуск pending/busy), затем `ToDematerialize`, затем `ToMaterialize`.
- Связь с перф-гейтом этапа 7: 50v50 = 100 кораблей в `StasisLiveRange` 2500 м (roadmap 7.2, методика G2 - §7). В этапе 5 бюджет 200 задаёт верхнюю границу реальных кораблей в зоне; критерий 30 FPS в 50v50 проверяется в этапе 7.
- Контакты в абстрактной модели: хэш-сетка с ячейкой 8 км; пара в 8 км ближе 30 км к якорю (или с `Pinned`-записью) - только событие `BattlePendingReal` (реальный бой - этап 7.1), абстрактный автобой не выполняется; вне 30 км - автобой + `BattleResolved` с кулдауном 1800 тиков на пару.
- **Тюнинг бюджета 7.7 (итерация 025):** активные корабли - `RealShipBudget = 200` (диапазон 100-200), `CriticalOverBudgetShips = 100`, новые `MaxPendingPairs = 16` (предел одновременно открытых pending-пар) и `MaxPendingShips = RealShipBudget + CriticalOverBudgetShips = 300` (суммарные корабли всех pending-пар); новая pending-пара сверх лимита не открывается и не уходит в автобой (существующие живут). Анти-deadlock: `StrategyMaterializationPlanner` материализует все записи pending-пар всегда (без overBudget-отказа; объём ограничен `MaxPendingShips` в Core), non-pending - только в пределах `shipBudget`; при Q143 A (`shipBudget=100`, `MaxPendingShips=200`) обе стороны каждой открытой пары получают реальные корабли (тест `Stage77Tests.Plan_TwoPendingPairs_AtBudget100_AllSidesMaterialized_NoDeadlock`). Станции - отдельный счётчик `StationSlotBudget = 16` (7.4), флотский бюджет не трогают. Обломки (`IsJunkShip`/wreck) вне бюджета планера: бюджет считает только `Ships.Count` записей планера (флоты/конвои), обломки остаются world debris и не вытесняют и не блокируют записи. Порог абстракции - 30 км вход / 35 км выход (гистерезис 5 км, 7.6); `StasisLiveRange = 2500 м`, `StasisPreloadRange = 3750 м` (`cosmoteer.rules`).

## 2. Замеры материализации (`ms=` в `STRAT materialize record=...`)

Замеры §2-§3 - исторические (015): полное время создания записи на главном потоке в одном `Update` (Stopwatch вокруг `MaterializeRecord`, включая `LoadFullShip` или gzip/OBNode-декодирование, `Add`, `RefreshShipPosition`). Актуальная архитектура - пошаговая (`MaterializeJob`, 8 мс/кадр); общий бюджет прохода и логи `STRAT materialize ... ms=`/`startedTs` в `StrategyRuntime.cs`.

| Тип записи | Кораблей | Источник | Время, мс |
|---|---|---|---|
| Large (старт новой игры) | 16 | чертёж | 1914.5, 2080.4, 2268.1, 1804.4 (первый Large в сессии, с JIT/загрузкой правил) |
| Medium (старт) | 8 | чертёж | 156.8, 170.1, 172.6, 181.8, 187.1, 193.5, 194.6, 242.7 |
| Medium (в полёте) | 8 | чертёж | 127.2, 135.1, 147.8 |
| Small/конвой (старт и полёт) | 3-6 | чертёж | 29.5-142.1 (6 кораблей: 96.3-134.7; 4-5: 23.4-80.5; 3: 23.4-36.9) |
| Large (возврат) | 16 | `StateBytes` (gzip+OBNode) | 1615.6 |
| Medium (возврат) | 6-8 | `StateBytes` | 57.7, 60.7, 62.1, 62.3, 66.0, 73.1, 94.5, 99.5, 135.1 (последний - F13 `restored=0`, по чертежу) |
| Small/конвой (возврат) | 1-5 | `StateBytes` | 22.8-62.1 (F221 4 корабля 24.0; F66 4 корабля 29.4; F107 5 кораблей 22.8; C10072 4 корабля 54.8; F96 1 корабль 45.1) |
| Старый v2-сейв после миграции | 16 | чертёж | 1703.3 (F11, первый Large) |

Вывод: порог тяжёлых записей - Large (12-20 кораблей, ~1.6-2.3 с на запись, один кадр-заморозка при входе в 30 км) и Medium (6-10 кораблей, 0.06-0.25 с). Small/конвои (<=5 кораблей) укладываются в 0.02-0.15 с. Материализация происходит при пересечении радиуса 30 км, не каждый кадр; повторное создание той же записи - не раньше выхода за 35 км.

Фактические просадки кадров (`WORLD perf`):
- старт новой игры: `fpsAvg=112.4-151.6`, `fpsMin=4.0-6.9`, `frameMsAvg=6.58-8.57`, `frameMsMax=145.11-251.00` (`frames=599`, окно 4-5.3 с);
- полёт/возврат: `map-closed fpsAvg=160.4 fpsMin=20.7 frameMsMax=48.39` (без тяжёлой записи), `map-open fpsAvg=153.7 fpsMin=50.9 frameMsMax=19.64`, `map-closed fpsAvg=128.0 fpsMin=7.8 frameMsMax=128.52` (в окно попала материализация F33, `ms=127.2`).

## 3. Кэш `StateJson` и сохранение

- Пересборка кэша `StateJson` на главном потоке: 121.5-154.5 мс первый раз после новой игры (JIT/прогрев), 13.5-16.0 мс на зрелом состоянии (замер `STRAT cache bytes=... ms=...`), 5.6-6.4 мс после загрузки. Пересборка выполняется один раз перед стартом фонового сохранения (префикс `strategy.GameSaveHandler.TrySaveAsAsync`, патч 18); в `Update()` кэш не пересобирается.
- Размер `StateJson`: старт новой игры 1 765 304-1 772 699 символов (без `StateBytes`); после материализаций, дематериализаций и prune при сохранении - 1 988 134 символа (<= 4 МБ, план §3.6/§6). QuickSave-файл целой игры - 1 708 791 Б (gzip COSMOSAVE).
- Бюджет `StateBytes`: `StateBytesBudgetBytes = 2_000_000` (уменьшен с 4 000 000 после замера базового `StateJson` 1.76 МБ; план допускает уменьшение лимита; фактически сравнивается длина base64-строки в символах, ~1.5 МБ бинарных байт), retention 100 км. При превышении вычищаются самые дальние записи (`reason=cap`), сводка остаётся; потеря повреждений частей/груза/припасов до сводки - в `Tech_Sim.md` §5.
- Сжатие `StateBytes` (gzip `Fastest` + base64): Large 16 кораблей - `raw=10 468 706` Б -> `bytes=1 496 588`; 15 кораблей - `9 525 470` -> `1 389 108`; Medium 8 - `883 034` -> `157 136`; малый флот 5 - `212 982` -> `47 108`. Один Large-флот влезает в 2 МБ бюджет, два - нет (дальнейший вычищается).

## 4. Тонкая модель (Core) - бюджет тика

Замеры `SimHarness` на том же ПК (подробности и JSON - `Tech_Sim.md` §6): 50 ч на 2462 -> 1274 записях - avg 0.0507 мс, p99 0.1317 мс; 1000 записей - avg 0.1622 мс, p99 0.7022 мс (пересчёт на 1000: 0.1799 / 0.7785 мс). Бюджет DoD (avg <= 1 мс, p99 <= 5 мс на 1000 записей) выполнен с запасом.

## 5. Порядок фоллбэков Q143 при просадке 50v50 (7.7)

Единая упорядоченная лестница (Q143, `Cosmoteer_Global_War_Questions_v1.md:1056-1061`); триггер перехода к следующему шагу - `fpsMin < 30` в сцене `battle50` после предыдущего шага; после каждого шага - перемер (3 повтора). A, B и D меняют поведение/баланс, поэтому применяются только после явного согласования владельца (вопрос с числами), если базовый замер не проходит.

1. **C - автобой вдали, полный бой только рядом.** Уже в 7.6: реальные корабли дерутся в 30 км от якоря (Observer - камера), при уходе всех якорей за 35 км pending-пара после grace 10 тиков рвётся, обе стороны дематериализуются, пара закрывается абстрактным автобоем (кулдаун 120 тиков). Проверка - сцена `observer` (`STRAT pending break` -> `STRAT dematerialize` -> автобой, зонд с начала боя до закрытия пары).
2. **A - меньше активных кораблей.** `RealShipBudget 200 -> 100`, `MaxPendingPairs = 16`, `MaxPendingShips = 200` (вместо 300). Анти-deadlock сохраняется: Core не открывает pending-пары сверх лимитов, а планер материализует обе стороны каждой открытой пары при любом `shipBudget` - тест `Stage77Tests.Plan_TwoPendingPairs_AtBudget100_AllSidesMaterialized_NoDeadlock` (4 стороны 50+50 и 30+30 + pinned non-pending 50 при бюджете 100) и тесты `TickContacts_PendingPairCap_*` / `TickContacts_PendingShipCap_*` обязаны быть зелёными до применения. Перемер `battle15/25/50`.
3. **B - упростить боевые корабли.** Числовой критерий: боевые корабли сцен G2 переводятся с Medium (~500-800 деталей: `Kingfisher`/`Flamelicker`) на Small-чертежи `Falconet`/`Glimmer` (<=400 деталей); стендовый тестовый корабль `globalwar.heavy_grid` 2220 деталей не меняется (`HeavyGridBlueprintTests` и SHA256 PNG/meta `heavy_grid` сверяются до/после), форма/blueprint тестового корабля и состав 15/25/50 кораблей на сторону сохраняются. Перемер `battle15/25/50`.
4. **D - всё вместе.** C + A + B одновременно; последний перемер.

Вспомогательный рычаг (не фоллбэк боевого FPS, применять отдельно при переполнении сейва): `StateBytesBudgetBytes = 2 000 000` / retention 100 км - уменьшает размер сейва и стоимость дематериализации, при вытеснении теряются повреждения/груз дальних записей до сводки.

## 6. Не проверено

- G2 (15v15/25v25/50v50, >=30 FPS) - этап 7, в этапе 5 реальных боёв флотов нет.
- Материализация на x4 отдельным замером кадра не выделялась: замеры `ms=` одинаковы на x1/x4 (материализация идёт по реальному таймеру прохода 0.25 с; `RunPass` не зависит от `ClockScale`). Просадки в `WORLD perf` сняты на x4 (полёт) и на старте (x1).
- Другие разрешения/масштаб (1280x720 Dpi100), EN-строки (новых строк в этапе 5 нет), MP 2 ПК.

## Итерация 016 (28.12.2026): замеры после hardening

- `SimHarness` 50 ч (`D:\Temp\gw_sim_50h_016.json`, `--determinism`, финальная сборка deaae86): `tickAvgMs=0.1043`, `tickP99Ms=0.2746`, `tickMaxMs=34.0224`, `per1000AvgMs=0.2851`, `per1000P99Ms=0.7503`, `stateHash=2741607726d7038b` (разброс по 5 прогонам: avg 0.10-0.13, p99 0.27-0.44; было 0.0466 / 0.1545); рост связан с изменением хвоста партии после капитуляции (T50: победитель атакует пиратские станции; `stationCaptured` 404 против 340, `fronts=14`), тик по-прежнему далеко ниже 1 мс.
- `--records 1000 --hours 1 --determinism` (финальная сборка deaae86): `tickAvgMs=0.3381`, `tickP99Ms=1.0752`, `per1000AvgMs=0.3803`, `per1000P99Ms=1.2094`, `stateHash=bd6f248d064281ea` (разброс по прогонам: avg 0.30-0.36 / p99 1.08-1.23; было 0.2654 / 0.8257; бюджет DoD <=1 / <=5 мс выполнен).
- `--stage7-loop --hours 1 --determinism`: `realBattles=1`, `invariants=0`, `syntheticContract=1`, `stateHash=c5fe5b5417b35c1d`.
- В `build.ps1` добавлены быстрые смоук-гейты `--quick --determinism` и `--stage7-loop --hours 0.1 --determinism` (не заменяют 50 ч/1000).
- В игре 016 (`.test-run`): см. `specs/016-stage1-6-hardening/game-evidence.md`; перф-замеры тика радара/карты не перемерялись (код радара менялся только в части fade/клика/кэшей конфига; ожидаемое влияние - нулевое).

## Итерация 018 (29.12.2026): финальный замер

- `SimHarness` 50 ч (`D:\Temp\gw_sim_50h_018.json`, `--determinism`): `tickAvgMs=0.1415`, `tickP99Ms=0.6249`, `tickMaxMs=29.1214`, `per1000AvgMs=0.3485`, `per1000P99Ms=1.5392`, `stateHash=60a271252146656e`, `DETERMINISM ok`, `invariants=0`, `negative=0 nan=0 outside=0`; DoD этапа 6 выполнен (`sectorCaptures=100>=10`, `stationBuilt=352`, `stationDestroyed=369`, `capitulationTick=39385>=36000`, `maxFullControlTicks=7200`). Изменение хэша от 016 - исправления F06 (ИИ обороны не реагирует на отступающий флот) и F42 (захват станции: `Health=1` + иммунитет 60 тиков против пинг-понга). Бюджет Core-тика (<=1 / <=5 мс на 1000 записей) выполнен.
- Профилирование радара/карты в 018 не перемерялось; 017 добавил дуги/точки/кнопку захвата и перф-правку `BestShipName` (без повторного скана сущностей на каждом шаге).

## Итерация 021 (30.12.2026): giant-рудные астероиды (7.3)

- `WorldPerfProbe` в `.test-run` (Observer, поле 1000, 196 ships, 65 doodads): финальная сборка после ревью - `asteroid-field fpsAvg=162.2 fpsMin=53.6 frameMsAvg=6.16 frameMsMax=18.67 frames=599 elapsedSec=3.7` (`D:\Temp\gw73_smoke_final4.txt`, чистое оседание после re-LOD; ранее `162.7/73.3` в `gw73_smoke_final.txt`; при загрузке уже осевшего поля `160.5/22.0` в `gw73_smoke_reload.txt` - проба включает стартовый гич); `field-traverse` (сборка до правок ревью `F397...`, плавный проход камеры 350 м/с, +-1800 м): `fpsAvg=164.2 fpsMin=74.8 frameMsAvg=6.08 frameMsMax=13.36 frames=599 elapsedSec=3.6` (`D:\Temp\gw73_smoke_traverse2.txt`). База 005 (`Tech_World.md:116`) - `asteroid-field 163.5/57.8`; giant (1600..3200 частей, ShipScale 14) в среднем без просадки (avg 162-164), fpsMin 53-75 (в прогоне с хуком до плавного прохода 40.3/57.7 - зависит от момента старта пробы). Критерий 7.3 `fpsMin>=30` выполнен.
- `startup` на старом сейве (re-LOD: 77 stale + 73 новых камня, включая giant) - `145.8/19.4`, `field-combat`/`field-edge` на старте - `144.4/19.4` (одно окно загрузки; не проба поля). Телепорт камеры +-1500 м дал `field-traverse 102.2/5.6` (артефакт рывка, заменён плавным проходом).
- `SimHarness` 50 ч (`D:\Temp\gw_sim_50h_024.json`): `stateHash=f25168f0ecb7b5a2`, `DETERMINISM ok`, `invariants=0`, `tickAvgMs=0.1208`, `tickP99Ms=0.2988` - Core-симуляция layout не вызывает, хэш не изменился.

## Итерация 022 (30.12.2026): физические станции (7.4)

- Смоук `.test-run` (Observer, старый v4-сейв, сборка 022): чистое поле `asteroid-field fpsAvg=162.3 fpsMin=63.8 frameMsAvg=6.15 frameMsMax=15.67 frames=599 elapsedSec=3.7` (`D:\Temp\gw74_smoke_final.txt`), `startup 138.2/6.4` (окно загрузки: re-LOD 77 камней + спавн 2 станций у поля). В прогоне с dev-хуком (`D:\Temp\gw74_smoke.txt`) `startup 83.1/3.3 frameMsMax=305.05`: камера телепортирована к станции, за 10 с материализованы 4 станции - спавн ванильной станции 62-160 мс (Small Imperium Trade/Arms Depot 62-150 мс, Med Imperium Trade Station 129-160 мс, демат 2-15 мс), первая станция `S20003` hp=0.600 `radius=58`; при загрузке уже осевшего поля с 3 адоптированными станциями `startup 151.8/17.7`, `STRAT station adopt tagged=3 stale=0 live=3/16` (`D:\Temp\gw74_smoke_reload.txt`). Критерий 7.4: `fpsMin>=30` выполнен. После ревью спавн станции двухфазный (7.4, 30.12.2026): загрузка чертежа `LoadFullShipAsync` на пуле потоков ~97-143 мс не блокирует кадр, коммит на главном потоке 5.0-9.0 мс (`station materialize ... ms=8.7 loadMs=143`, `D:\Temp\gw74_smoke3_async.txt`; `commit slow` при >8 мс - лог-онс), старт чистого смоука `164.4/82.0` (`D:\Temp\gw74_smoke3_async.txt`) против `startup 6.4` fpsMin при прежнем синхронном спавне (`gw74_smoke_final.txt`). Бюджет 1 станция за проход 0.25 с сохранён; риск конкурентности `Ship.Load` на пуле потоков - в `7.4-stations/audit.md`.
- `SimHarness` 50 ч: на 7.4 (`D:\Temp\gw_sim_50h_025.json`) `stateHash=f25168f0ecb7b5a2`, `DETERMINISM ok`, `invariants=0`, `tickAvgMs=0.1151`, `tickP99Ms=0.3051` (`IsMaterialized` в SimHarness всегда false); в финальной сборке 7.4 + багфикс 7.1-7.3 (`D:\Temp\gw_sim_50h_028.json`) `stateHash=e912d90cd260c1f3`, `DETERMINISM ok`, `invariants=0`, `tickAvgMs=0.0989`, `tickP99Ms=0.2232`, `tickMaxMs=21.13` (хэш изменился из-за стартовых позиций флотов багфикса).

## Итерация 024 (31.12.2026): Observer и переходы зон (7.6)

- `SimHarness --observer-zones --hours 0.1 --determinism`: детерминированный Core-сценарий 0.1 ч, `ticks=162`, 2 разрыва, 1 автобой, 0 инвариантов; в гейте `build.ps1` (быстрый, ~1 с).
- 50 ч `D:\Temp\gw_sim_50h_76b.json` (финальная сборка 7.6 + багфикс 7.6-prewave): `stateHash=39921e73e217bc60`, `DETERMINISM ok`, `invariants=0`, `tickAvgMs=0.1074`, `tickP99Ms=0.2416`, `tickMaxMs=24.0546` (на чистом 7.6 до багфикса было `73d3b2e61de88efd`, avg 0.1055 / p99 0.2537; после финального прохода ревью: avg 0.1074 / p99 0.2416; нагрузка grace/break O(pairs*anchors) на фоне 7.5 не изменилась).
- Наблюдение смоука (кандидат в 7.7): демат крупного материализованного флота (16 кораблей, `StateBytes` 20.5 МБ, raw 143 МБ) в Observer занял 13.4 с одним кадром (`STRAT dematerialize ... ms=13392`), 4-корабельный/флот 16 обычного размера — 1.1-2.6 с; `CommitDematerializeJob` кодирует `StateBytes` синхронно. Вне DoD 7.6, на FPS-гейт 7.7.

## 7. Методика G2 (итерация 025, 7.7)

### 7.1 Стенд

- ПК: Ryzen 5 5600 (6/12), 32 ГБ RAM, RX 580 (вывод), Windows 10 19045; игра Cosmoteer 0.30.5a, RU, 1920x1080 Dpi125, ClockScale x1, Observer (якорь = камера), `--no-audio`.
- Профиль `.test-run`: `scripts/prepare-test-profile.ps1` копирует сборку `build\mod` и настройки владельца; запуск `steam -applaunch 799600 --rootsavepath <repo>\.test-run\save --rootcachepath <repo>\.test-run\cache --no-audio`, кнопка Continue (сохранение Observer 425k `Quick-Save 2026-12-31_03-08-02.savedgame`, сид мира `141296857001809201`, схема v5, `NormalPlus`), после появления `SCENE start` в логе - снять паузу (Space; игра стартует на паузе).
- Сид состава сцен: `123456789` (выбор чертежей `BlueprintCatalog.Pick` и раскладка); сид мира - из сейва.
- Инструмент: временный сценарный хук `G2Scenario` (`gw-scene.json` в `Mods\globalwar`, см. §7.3; удалён после приёмки 7.8 31.12.2026, см. §7.6) + штатный `WorldPerfProbe` + строки `STRAT tick`, `RADAR tick`/`RADAR scene`, `SCENE done` в `global-war.log`; хелпер `D:\Temp\gw77_measure.ps1` (не в репо) прогоняет одну сцену N повторов и копирует лог в `D:\Temp\gw77_<scene>.log`, сводка - `D:\Temp\gw77_summary.ps1`.

### 7.2 Сцены, длительность, повторы, пороги

Повторы: 3 на сцену (`repeats: 3`), длительность окна 30 с (`seconds: 30`) для `normal/heavy/stasis100`; боевые сцены измеряются от материализации обеих сторон (старт `RealBattleTracker`) до закрытия последней pending-пары (`end=resolved|closed`) с минимумом 120 кадров и таймаутом зависшего боя 1200 с по учтённому активному времени (`end=timeout`; пауза/suspend не считаются). Hard-stop боевой сцены 1300 с, фазы ожидания вне зоны в `observer` 240 с. Порог считается по **худшему** повтору (минимум по 3 повторам для `fpsAvg`, `fpsMin`, `fpsP5`). Метрики: `fpsAvg = 1000 / avg(frameMs)`, `fpsMin = 1000 / max(frameMs)`, `fpsP5 = 1000 / p95(frameMs)`, `frameMsMax`, `frameMsAvg`, `frameMsP95`; пауза не семплируется, дельта >2000 мс = suspend (не входит в кадры и в знаменатель fpsAvg).

| Сцена | Состав | Что проверяет | Длительность | Порог |
|---|---|---|---|---|
| `normal` | штатный Observer-мир (сейв как есть), 5 с оседания + 30 с | обычная сцена (стратегия+радар+LOD без спецсостава) | 30 с x3 | `fpsAvg >= 60` |
| `heavy` | 1 корабль `globalwar.heavy_grid` (2220 деталей, 158x17, Huge) у `HomeSpawn`, 100% сцены = 2000+ деталей, полный цикл 30 с | тестовый корабль 2000+ деталей (7.1) | 30 с x3 | `fpsAvg >= 60`, `fpsMin >= 30` |
| `stasis100` | 100 Medium (`Kingfisher`, `imperium`, `BlueprintCatalog.Pick`) в `HomeSpawn`, формация <=700 м (`maxDistM` в логе), удерживается `Sim.Stasis.ForceSpawnsNear(HomeSpawn)`; доля 2000+ деталей 0% | 100 кораблей внутри `StasisLiveRange` 2500 м с учётом `StasisPreloadRange` 3750 м (`cosmoteer.rules`) | 30 с x3 | `fpsMin >= 30` |
| `battle15` | A `imperium` Medium (`Kingfisher`) vs B `cabal` Medium (`Flamelicker`), 15 на сторону, `HomeSpawn -2000 м` / `+2000 м`, `Crew=-1`, `State=Patrol`, припасы 100 | бой 15v15 (доля 2000+ деталей 0%) | до закрытия пары x3 | `fpsAvg >= 60` |
| `battle25` | то же, 25 на сторону (25v25 = 50 кораблей) | бой 25v25 | до закрытия пары x3 | `fpsAvg >= 60` |
| `battle50` | то же, 50 на сторону (50v50 = 100 кораблей) | бой 50v50; критерий провала `<30 FPS` | до закрытия пары x3 | `fpsAvg >= 60`, `fpsMin >= 30` |
| `observer` | 15v15 у камеры; после подтверждения боя (первая потеря живых кораблей или 120 с ожидания) выдержать 3 с, затем камера уходит на +45 км (вне 35 км): `PendingBreaks` -> grace 10 тиков -> демат обеих сторон -> автобой; при раннем завершении боя - `SCENE observer retry` | Observer-сцена: камера, реальный бой у камеры, переход зоны 30/35 км (7.6) | до закрытия пары x3 | `fpsMin >= 30` |

Состав боя: A и B спавнятся двумя враждебными флот-записями (F90001 фракция 0, F90002 фракция 1) с `HomeStationId` на две валидные домашние станции фракций 0/1 на `HomeSpawn + 100 км` (вне 30 км), `PatrolCenter = Position`, `TargetPosition = null`, `NextBattleTick = 0`; `StrategySim.Tick` открывает pending-пару, runtime материализует обе стороны и выдаёт `AttackCommand` по живой цели после обнаружения; `RealBattleTracker` ведёт бой до вайпа/разрыва зоны.

### 7.3 Запуск сцены (схема `gw-scene.json`)

`gw-scene.json` кладётся в `ModEntry.ModDir` (в `.test-run` это `.test-run\save\Mods\globalwar\gw-scene.json`) ПОСЛЕ `prepare-test-profile.ps1` (скрипт пересоздаёт папку мода) и ДО запуска игры. Без файла хук выключен и не пишет в лог.

```json
{"scene":"battle50","repeats":3,"seconds":30,"seed":123456789}
```

- `scene`: `normal|heavy|stasis100|battle15|battle25|battle50|observer` (обязателен; пустой/неизвестный -> `SCENE error reason=...`);
- `repeats`: число повторов (по умолчанию 1; для G2 - 3);
- `seconds`: окно timed-сцен `normal/heavy/stasis100` (по умолчанию 30; для боевых сцен не используется);
- `seed`: сид выбора чертежей (по умолчанию `123456789`).

Порядок: `prepare-test-profile.ps1` -> записать `gw-scene.json` -> запустить Steam с `--rootsavepath/--rootcachepath/--no-audio` -> Continue -> дождаться `SCENE start` в `global-war.log` -> Space (снять паузу) -> ждать `SCENE ALLDONE` (или `SCENE done` x repeats) -> закрыть игру -> скопировать `global-war.log` в `D:\Temp\gw77_<scene>.log`. В логе сцены: `SCENE validate errors=0`, `SCENE start/ready`, `WORLD perf label=<normal|heavy|stasis100|battle> ... fpsAvg/fpsMin/fpsP5/frameMsP95/frameMsMax/end=...`, `RADAR scene ms avg=... p99=... max=... n=...`, `STRAT tick t=... ms= msAvg= msP99=`, `SCENE done ... probesClosed=1 stateJsonChars=... stateBytes=... protectedBytes=...`, `SCENE ALLDONE`; для `observer` дополнительно `STRAT pending break`, `STRAT dematerialize`, `SCENE observer camera-out`.

Лимиты размера состояния в `SCENE done`: `stateJsonChars` <= 4 000 000 (базовый StateJson ~1.76-1.86 МБ, сценарии G2 не должны его превышать), `stateBytes` + `protectedBytes` <= 2 000 000 символов base64 (отдельной константы `StateBytesBudgetBytes` в коде нет; protected = pinned или pending-пара, `StrategyRuntimeRules.IsProtectedFromPrune`; критические фракции - только приоритет при вытеснении).

### 7.4 Результаты замеров (сборка 7.7: 632 теста, `GlobalWar.dll` SHA256 `6A56FF2D…`, `A_GlobalWarCore.dll` `A0FAE13B…`; финал 7.8: 635 тестов, `GlobalWar.dll` `3DBD0596…`, `A_GlobalWarCore.dll` `8008C8E6…`, см. §7.6)

Стенд: `.test-run`, канонический сейв `Quick-Save 2026-12-31_03-08-02.savedgame` (перед каждой сценой `.test-run\Saved Games` очищается до него, `AutoSave=false` в профиле), 3 повтора на сцену; в сводке - худший повтор (`min` по `fpsAvg/fpsMin/fpsP5`, `max` по `frameMsP95/frameMsMax`). Логи: `D:\Temp\gw77_<scene>.log`; сводка: `D:\Temp\gw77_summary.ps1`. Все сцены: `SCENE validate errors=0`, `probesClosed=1` на повтор, `end=resolved` у боев и `end=closed` у observer.

| Сцена | fpsAvg (худш.) | fpsMin (худш.) | fpsP5 (худш.) | frameMsAvg | frameMsP95 | frameMsMax | Повторы (avg/min) | Порог | Итог |
|---|---|---|---|---|---|---|---|---|---|
| `normal` | 80.4 | 10.8 | 40.4 | 11.85-12.44 | 22.94-24.74 | 47.4-92.73 | 80.4/21.1, 81.6/12.0, 84.4/10.8 | fpsAvg>=60 | PASS |
| `heavy` | 164.5 | 17.5 | 134.7 | 6.07-6.08 | 7.38-7.42 | 16.45/20.21/57.2 | 164.8/60.8, 164.8/49.5, 164.5/17.5 | fpsAvg>=60, fpsMin>=30 | avg PASS, min FAIL (худш. повтор; 2/3 прошли) |
| `stasis100` | 159.0 | 49.0 | 103.0 | 6.22-6.29 | 9.57-9.71 | 17.36-20.42 | 159.0/49.0, 160.8/56.9, 160.8/57.6 | fpsMin>=30 | PASS |
| `battle15` | 160.4 | 2.9 | 110.7 | 6.15-6.24 | 8.45-9.03 | 46.93-348.67 | 160.4/15.0, 161.1/2.9, 162.5/21.3; бой 215/312/447 с | fpsAvg>=60 | PASS |
| `battle25` | 157.8 | 6.0 | 96.2 | 6.31-6.34 | 10.33-10.40 | 61.48-166.28 | 158.1/14.6, 158.6/16.3, 157.8/6.0; бой 441/429/420 с | fpsAvg>=60 | PASS |
| `battle50` | 133.2 | 1.7 | 62.0 | 6.99-7.51 | 14.28-16.12 | 87.39/91.02/605.04 | 141.4/11.4, 143.1/11.0, 133.2/1.7; бой 507/600/400 с | fpsAvg>=60, fpsMin>=30 | avg PASS, min FAIL (все 3 повтора) |
| `observer` | 159.4 | 7.7 | 106.7 | 6.19-6.27 | 9.13-9.37 | 65.08-129.43 | 159.4/7.7, 160.2/15.1, 161.5/15.4; 57-61 с | fpsMin>=30 | avg/p5 PASS, min FAIL (все 3 повтора) |

Дополнительно (те же логи):
- `stasis100`: `SCENE ready ... live=100 stasis=0 maxDistM=700.0 liveRange=2500 preloadRange=3750` (все 100 кораблей внутри `StasisLiveRange` 2500 м с запасом до `StasisPreloadRange` 3750 м; доля 2000+ деталей 0%).
- `heavy`: `SCENE ready ... live=1` - 1 корабль `globalwar.heavy_grid` (2220 деталей, 100% сцены).
- `observer`: в каждом повторе `SCENE observer combat start live=30` -> первая потеря (`combat hit live=29`, 43-59 с) -> `camera-out pending=1` -> `dematerialize` F90001/F90002 (~107-359 мс на запись, суммарно 0.5-0.6 МБ `StateBytes`) -> `pending break ... reason=out-of-zone` -> автобой `BattleResolved` (`autobattle=1`).
- Тик стратегии (`STRAT tick ... ms/msP99` - замер всего `StrategyRuntime.Update`, максимум по логам): `normal` 19.28/8.86 мс (холодный первый тик), `heavy` 9.74/0.25, `stasis100` 26.51/80.95 (окно с первым тиком), `battle15` 13.24/45.67, `battle25` 14.39/46.79, `battle50` 26.52/47.22, `observer` 13.85/40.55 мс (p99 окна включает пик материализации/первого тика; msAvg окон 0.001-27.3 мс, вне материализации 0.006-0.04 мс).
- Тик радара: в сценах G2 профиль Observer (`RADAR no observer`, радара нет) - `RADAR tick/scene` не логируется; `RadarRuntime.FlushPerf`/`RADAR tick` остаются штатной метрикой для Main/DevShow.
- Размер состояния: `stateJsonChars` 144 828-1 837 554 (<=4 000 000), `stateBytes` 51 600 (normal) / 0 (сцены без `StateBytes` на момент `SCENE done`; в observer после демонта дематериализованные записи хранят 0.5-0.6 МБ до автобоя, `AutoBattle.Apply` очищает `StateBytes`), `protectedBytes=0`.

### 7.5 Решение G2 и статус Q143

- Целевые пороги по `fpsAvg` выполнены: `normal` 80.4 (>=60), `heavy` 164.5 (>=60), бои 15/25/50 - 160.4/157.8/133.2 (>=60). `stasis100` `fpsMin>=30` выполнен (49.0). `battle50` держит >=60 FPS в 95% кадров (`fpsP5=62.0`, `frameMsP95=14.3-16.1 мс`), средние 133-143 FPS.
- Формальный порог `fpsMin>=30` (1000 / худший одиночный кадр) **не выполнен**: `battle50` 1.7-11.4 (одиночные кадры 87/91/605 мс, у r3 `suspends=1`), `observer` 7.7-15.4 (65-129 мс, в т.ч. кадры кодирования `StateBytes` при демате), `heavy` в худшем повторе 17.5 (57.2 мс; повторы 60.8 и 49.5 прошли). В логах видны периодические ~100.2 с всплески и фоновые задачи машины (диагностика `slowAt`), а также отдельные пики дематериализации/GC; sustained-картина (avg/p5/p95) стабильна.
- **Решение владельца 31.12.2026 (вариант 1, через смотрителя):** G2 принят по **sustained-метрикам** (`fpsAvg`/`fpsP5`: в `battle50` avg 133-143 / p5 62, `normal`/`heavy`/`stasis100`/бои 15/25 - средние в норме), одиночные пики `fpsMin` (`battle50` 1.7-11.4, `observer` 7.7-15.4 из-за демата/GC, `heavy` 17.5 в 1 из 3) зафиксированы как известный фон/аномалии одиночных кадров. Шаги Q143 A/B/D **не применяются** (`RealShipBudget=200`, `MaxPendingShips=300`, боевые сцены на Medium). **G2 и 7.7 закрыты 31.12.2026.**

### 7.6 MVP 10v10 (7.8, 31.12.2026): метрики battle-зонда

Сцены 7.8 запускались временным хуком (`gw-scene.json`, `G2Scenario`) и после приёмки 7.8 хук удалён: в финальной DLL строк `SCENE`/`DEV77`/`gw-scene` = 0, без файла сцен хук был тихим. Штатный battle-зонд `WorldPerfProbe` (`BeginBattle`/`End`, `WORLD perf label=battle`) остаётся в сборке. Стенд тот же, что в §7.1: канонический Observer-сейв `Quick-Save 2026-12-31_03-08-02.savedgame`, профиль `.test-run`, `AutoSave=false`, ClockScale x1.

Состав: A (фракция 0) `Kingfisher` x10, B (фракция 1) `Flamelicker` x10, позиции `HomeSpawn +/- 2000 м`, сид `123456789`, лимит 600 тиков. Замеры по методике §7.2 (battle-зонд от полной материализации сторон до `RealBattleResolved`), 2 повтора одним запуском:

| повтор | fpsAvg | fpsMin | fpsP5 | frameMsP95 | frameMsMax | frames | elapsedSec | ships | end |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 161.9 | 15.1 | 121.8 | 8.21 | 66.03 | 34127 | 210.8 | 69 | resolved |
| 2 | 162.6 | 22.7 | 121.5 | 8.23 | 44.04 | 35107 | 215.9 | 76 | resolved |

- Худший повтор по sustained-критерию владельца (31.12.2026, §7.5): `fpsAvg` 161.9 >= 60, `fpsP5` 121.5 >= 30. `fpsMin` 15.1 - одиночный кадр 66 мс (`slowFrames=4`, `slowAt` в логе, `suspends=0`), тот же фоновый всплеск машины, что в 7.7; Q143 A/B/D не применялись.
- Логи: `D:\Temp\gw78_mvp10v10.log` (2 повтора), скриншот `D:\Temp\gw78_mvp10v10.png`; критерии MVP (урон/потери/победитель/дубли/фракции) - `specs/019-stage7/7.8-mvp/audit.md`.
- Дополнительно battle-зонд в сценах 7.8: `mvpboost` fpsAvg 156.7 / fpsP5 119.1 (end=cancelled, 29 с), `mvpzone` fpsAvg 161.7 / fpsP5 121.6 (end=closed, 53 с).

### 7.7.1 8.6a/B+C/8.6b (01.01.2027): G2-перемер не проводился
- Решение владельца B+C (boost x7, туннели + супер-двигатели в drag-факторе) и 8.6b (`TunnelRecord/TunnelSim` в Core, `AlignTick`, `boost.Command.DecelDistance`/`LinearSRA`, маршрутизация `StrategyRuntime`) не добавляют объектов/эффектов в сцены 7.7 (`normal/heavy/stasis100/battle15/25/50/observer` буст и туннели не используют). Но `Tunnels.Enabled=true` по умолчанию (`BoostConfig.cs`), поэтому в кадровом пути появился per-tick обход всех кораблей и пар туннелей (`TunnelManager.Tick`, `AlignTick`), а Harmony-prefix `Command.CalculateDecelerationDistance` и `GetDesiredLinearSRA` вызываются для команд на каждом тике (подавление - только внутри активного коридора). Отдельный sustained-перемер не проводился: 50 ч Core `DETERMINISM ok e5f326ad85d2080a`, `invariants=0`, `per1000AvgMs=0.4728`/`P99=1.1012` (8.3: 0.5166/1.3387), перф-эффект обхода кораблей в кадре не измерен (`specs/020-stage8/8.6b-tunnels/audit.md`, риск зафиксирован). Sustained-вердикт 8.3/7.7 в силе для сцен без туннелей.

### 7.7 G2-перемер 8.3 (конвои, 31.12.2026 - 01.01.2027)

Требование `breakdown.md:59`: 8.3 конвои названы среди изменений, влияющих на кадр/объекты боя; сцены перемерены по методике §7.1-§7.3 (3 повтора, канонический сейв, тот же стенд). Хук `G2Scenario` возвращён на время замера из `1fcd754` (сборка с хуком: `GlobalWar.dll` 448512 Б, `A_GlobalWarCore.dll` 366080 Б) и удалён до коммита: в финальной DLL строк `SCENE`/`DEV77`/`gw-scene` = 0 (проверено ASCII/Unicode), финальный смоук без `gw-scene.json` (`SCENE`-строк 0), 680/680 тестов, `build.ps1` зелёный. Логи замера: `D:\Temp\gw77_<scene>.log` (прежние 7.7/7.8 копии - `D:\Temp\gw77_pre83\`), сводка - `D:\Temp\gw83_g2_summary.txt`; `normal` измерен 23:18-23:20, `heavy/stasis100` - 23:23-23:29, `battle15` - 23:41-00:10, `battle25` - 00:12-00:35, `battle50` - 00:36-01:05, `observer` - 01:05-01:16.

| Сцена | fpsAvg (худш.) | fpsMin (худш.) | fpsP5 (худш.) | frameMsAvg | frameMsP95 | frameMsMax | Повторы (avg/min; end) | Порог sustained | Итог sustained |
|---|---|---|---|---|---|---|---|---|---|
| `normal` | 76.3 | 5.6 | 37.5 | 11.32-13.11 | 22.81-26.65 | 36.87-178.89 | 81.3/15.4, 88.4/27.1, 76.3/5.6; auto | fpsAvg>=60 | PASS (avg 76.3, p5 37.5) |
| `heavy` | 164.4 | 16.1 | 135.5 | 6.07-6.08 | 7.27-7.38 | 14.79-62.20 | 164.7/43.8, 164.8/67.6, 164.4/16.1; auto | fpsAvg>=60 | PASS (avg 164.4, p5 135.5) |
| `stasis100` | 157.1 | 15.8 | 101.1 | 6.31-6.37 | 9.69-9.89 | 19.10-63.25 | 158.5/52.4, 157.1/36.6, 157.6/15.8; auto | fpsP5>=30 (avg>=60) | PASS (avg 157.1, p5 101.1) |
| `battle15` | 161.3 | 13.9 | 109.0 | 6.12-6.20 | 7.77-9.17 | 47.89-71.93 | 161.3/13.9 (350.4 с), 163.4/20.9 (1200 с timeout), 161.3/18.6 (184.6 с); resolved/timeout/resolved | fpsAvg>=60 | PASS (avg 161.3, p5 109.0) |
| `battle25` | 157.6 | 12.4 | 93.8 | 6.29-6.35 | 10.09-10.66 | 69.40-80.33 | 159.1/13.8 (534.6 с), 158.7/12.4 (449.7 с), 157.6/14.4 (364.3 с); resolved | fpsAvg>=60 | PASS (avg 157.6, p5 93.8) |
| `battle50` | 135.4 | 12.5 | 64.2 | 7.04-7.39 | 13.89-15.58 | 65.57-80.32 | 142.1/15.3 (554.9 с), 145.6/14.2 (684.5 с), 135.4/12.5 (429.7 с); resolved | fpsAvg>=60, fpsP5>=30 | PASS (avg 135.4, p5 64.2) |
| `observer` | 160.2 | 14.9 | 108.8 | 6.20-6.24 | 9.08-9.19 | 46.13-67.17 | 160.3/17.7, 160.2/14.9, 161.3/21.7; closed | fpsP5>=30 (avg>=60) | PASS (avg 160.2, p5 108.8) |

- **Sustained-вердикт (критерий владельца 31.12.2026, §7.5):** худший повтор по `fpsAvg` 76.3-164.4 (все >=60, кроме `normal` 76.3 тоже >=60), `fpsP5` 37.5-135.5 (все >=30). Сравнение с 7.7: `normal` 80.4->76.3 (p5 40.4->37.5), `heavy` 164.5->164.4, `stasis100` 159.0->157.1 (p5 103.0->101.1), `battle15` 160.4->161.3, `battle25` 157.8->157.6, `battle50` 133.2->135.4 (p5 62.0->64.2), `observer` 159.4->160.2 - в пределах разброса прогонов, деградации нет. Q143 A/B/D не применялись (`RealShipBudget=200`, `MaxPendingShips=300`, бои на Medium).
- **Формальный `fpsMin>=30`** (в 7.7 стоял у `heavy`/`stasis100`/`battle50`/`observer`; у `battle15`/`battle25`/`normal` - только `fpsAvg`): `fpsMin<30` во всех 7 сценах - `heavy` 16.1 (r3, один кадр 62.20 мс, `slowFrames=1 slowAt=4.5`; r1/r2 43.8/67.6 прошли), `stasis100` 15.8 (r3, один кадр 63.25 мс, `slowFrames=1 slowAt=14.1`; r1/r2 52.4/36.6 прошли), `battle15` 13.9 (r1, 71.93 мс), `battle25` 12.4 (r2, 80.33 мс), `battle50` 12.5 (r3, 80.32 мс; по 65-80 мс в каждом повторе, `slowFrames` 182-231 на длинном бою, `suspends=0`), `observer` 14.9 (r2, 67.17 мс; демат 129.8-338.4 мс на запись, `StateBytes` 0.58-0.60 МБ); `normal` 5.6 (r3, 178.89 мс, `slowFrames=60` кластером 2.5-22 с, r1/r2 15.4/27.1). Как и в 7.7, это одиночные (`heavy`/`stasis100`/`observer`) и кластерные в длинном бою (`battle25`/`battle50`) всплески кадров при стабильных avg/p5; по sustained-критерию все сцены PASS.
- **Отклонение `battle15` r2:** бой не закрылся за лимит 1200 с активного времени зонда (`end=timeout`, `elapsedSec=1200.0`, 27/30 потерь, остаток 2v1 с отступающим кораблём); sustained-метрики окна (`fpsAvg=163.4`, `fpsP5=128.7`, `fpsMin=20.9`, `suspends=0`) сняты полностью. Это не просадка FPS, а долгий хвост реального боя (straggler), зафиксировано как наблюдение; `probesClosed=1` у всех повторов.
- **Целостность:** `SCENE validate ... errors=0` у heavy/stasis100/battle15/25/50/observer (у normal отдельной `SCENE validate` строки нет, как и в 7.7); `probesClosed=3/3` во всех сценах; строк `Exception`/`SCENE error`/`SCENE timeout` = 0; `stateJsonChars` максимум 1 883 554 (normal, <=4 000 000; heavy 154 235, stasis100 228 178, battle15 169 996, battle25 178 953, battle50 204 867, observer 167 050), `stateBytes=0 protectedBytes=0` на `SCENE done` (кроме observer до автобоя 0.58-0.60 МБ); `observer`: 3/3 `camera-out -> dematerialize -> pending break -> autobattle=1`.
- **Финал 8.3:** `GlobalWar.dll` 435200 Б SHA256 `6E359D421421A6C4F84CB266356A507EF760CFE15FEC5534D168204C0F591D42`, `A_GlobalWarCore.dll` 366592 Б SHA256 `709C07C19FE9B7404B60272A78209A675CBB57F998BB3276680311FAC498864B`; 50 ч `stateHash=d1d01c8e02b95848` (`DETERMINISM ok`, `invariants=0`); смоук `.test-run` `PATCHES applied=30 failed=0`, `MODE loaded schemaVersion=6`, adopt 83/0, `STATE migrated v5->v6 ... economy=init`, ошибок 0.
