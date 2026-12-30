# Ревью 7.3 (021), раунд 1 (deepseek-v4.1-flash, 30.12.2026)

Отчёт зафиксирован по ответу ревьюера (`ses_d37db4badffeAgs0jflhmChJcu`); статическая проверка по диффу `ddc6871`..рабочее дерево + логам/декомпилу, сборка/тесты/игра не запускались.

## Находки

- major | `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:332,386` | кандидат-giant считается до `leadRadius+792` (3292 м), но при 80 занятых слотах `roomSlots==0`, а при 73..79 `CanFit` отклоняет giant; обычные камни дематериализуются только за 2800 м: стоя в 2.5-3.3 км от центра giant (край тела уже в радиусе 2.5 км), giant не появляется. | резерв `GiantSlotWeight` при неблокированном giant-кандидате (обычные не спавнить выше 72; дематнуть до 8 самых дальних обычных active-камней).
- minor | `AsteroidFieldLod.cs:178-186` | `_preflightDone=true` до `PreflightGiantRules()` вне try/catch `Tick`: исключение -> `_preflightOk=false` навсегда без лога `disabled reason=giant_rules`. | `_preflightOk` в try/catch с логом, `_preflightDone=true` после вызова.
- minor | `AsteroidFieldLod.cs:35,750` | `AdoptToleranceMeters=10`: астероид-шип можно сдвинуть столкновением >10 м; на след. загрузке камень удаляется как stale и спавнится заново с полным HP. | при совпадении `ShipRules.ID` и сдвиге до ~100 м снапать/адоптить, 10 м оставить для смены правила/layout.
- minor | `specs/019-stage7/7.3-giant-asteroids/audit.md:32` | `A_GlobalWarCore.dll` пересобран (0184D673), в аудите старый хэш 35BE3203; смоук со старой DLL. | `build.ps1` + чистый смоук, обновить хэши/цитаты.
- nit | `tests/GlobalWar.Tests/GiantAsteroidRulesTests.cs:56,98` | `Assert.True(46*14>=500)` - тавтология; `ModRules_RegisterGiantShipAndAllDoodads` не привязывает 8 файлов к блоку `Doodads`. | убрать тавтологию; одним Singleline-regex от `AddTo = "<doodads/doodads.rules>/Doodads"` до `]` проверить все 8 ссылок.
- nit | `AsteroidFieldLayout.cs:18,296`, `AsteroidFieldLayoutTests.cs:412` | устаревшие тексты «inside the field plus margin», «reserved for stages 7.6/8.1, not materialized», имя теста `…GiantWeighsFourSlots…` при ассерте 8. | поправить.

## Что проверено без находок

- Артефакты: `D:\Temp\gw73_build2.log` (531/531, 0 ошибок), `gw73_smoke_final.txt`/`gw73_smoke_traverse2.txt` (30/0, `giant rules ok=8`, `adopt tagged=0 stale=77`, `giant spawned ... boundingRadius=461 spawnRadius=792`, `asteroid-field 162.7/73.3`, `field-traverse 164.2/74.8`), `gw_sim_50h_024.json` (`stateHash=f25168f0ecb7b5a2`, `invariants=false`, avg 0.1208/p99 0.2988), отсутствие `DEVGIANT`/`DevGiantProbe` в DLL, `mod.rules` diff - только два `AddMany`, 30 целей не тронуты, `AGENTS.md` = 60 строк.
- `mod/ships/giant_asteroid` + `doodad_giant_*` сверены с ваниль `doodad_asteroid_*_xxl`/`asteroid.rules`/`GeneratedShipDoodadRules.SpawnShip` (`SpawnRadius` не масштабируется, `Icon`/`DescriptionKey` optional).

## Прочитано

`AsteroidFieldLayout.cs`, `WorldGenerator.cs`, `AsteroidFieldLod.cs`, `WorldSpawner.cs`, `GlobalWarModeManager.cs`, `GlobalWarState.cs`, `StrategyInitializer.cs`, `WorldMath.cs`, `mod.rules`, `giant_asteroid.rules`, 8 `doodad_giant_*.rules`, все изменённые тесты, docs/roadmap/breakdown/audit/plan/requirements, ваниль `Data/doodads/asteroids/*`, `cosmoteer.rules`, декомпил `DoodadRules`/`GeneratedShipDoodadRules`/`ShipGenerator`/`ShipSpawner`/`DoodadsToolbox`/`ImageListItem`, логи `gw73_*` и `gw_sim_50h_024.json`.

## Не проверено

Реальный прогон тестов/сборки, FPS/физика в игре, повторный QuickSave/Load (`adopt tagged=N stale=0`) - на момент раунда 1 только заявлены в плане/аудите (проверены после правок: `gw73_smoke_reload.txt`, `adopt tagged=73 stale=0`).
