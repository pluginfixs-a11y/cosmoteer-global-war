# Goldfish drift-check 01 (после кода), 30.12.2026

База: `db11c0c` + рабочее дерево (33 файла, +572/-168) + неотслеженная папка `bughunt-7.1-7.2/`. Сборку/тесты/игру не запускал (задание); сверка по исходнику, `git diff` и логам `D:\Temp`.
Итог: blocker/major 0; по `[x]` §1-§5 код/доки/тесты в основном на месте, отложенное 7 пунктов перечислено с причинами в `audit.md:30-38`, `plan.md:73`, `Tech_Combat.md:102-103,125-127`; `AGENTS.md` = 60 строк (<=60).

## Находки (minor)

- minor | `plan.md:19` vs `tests/GlobalWar.Tests/StrategyTests.cs:86-127` | Пункт 2 требует тест `GlobalWarStateRules.CreateNew(100k)` + `ValidateState` на нескольких сидах; реально есть только 24 сида `StrategyInitializer.Create`, `CreateNew`+`ValidateState` нет (пробел отмечен в `reviewer-bugfix-01.md:14`, но `[x]` §1 и `audit.md:27` его не отражают) | добавить тест либо пометить пункт частично выполненным в `[x]`/`audit.md`.
- minor | `plan.md:59`, `audit.md:27` vs `tests/GlobalWar.Tests/WorldGeneratorTests.cs:441` | Требуется legacy-тест `Validate` с точками И флотами/конвоями внутри 30 км; `Validate_AcceptsLegacyWorldWithHotPoint` проверяет только горячую точку мира, горячие флоты/конвои стратегии не покрыты (`reviewer-bugfix-01.md:14`) | дописать проверку `ValidateState` с `<30 км` флотом/конвоем или явно отметить неполное покрытие.
- minor | `plan.md:22` vs `src/CosmoteerGlobalWar/Strategy/StrategyAdapter.cs:274-301`, `audit.md:18` | План задаёт 4 итерации и финальную проверку «вне жара и в пределах maxR, иначе лог/попытка ещё»; код делает 6 итераций и финальный `EnsureOutsideSunHeat` без проверки/лога при выходе за `maxR` | привести план/аудит к 6 итерациям и добавить финальную проверку (или снять требование с обоснованием `heatSafeRadius << 0.9R`).
- minor | `plan.md:15` vs `docs/Tech_Combat.md:7,20,104` | План требует в `Tech_Combat.md` зафиксировать «жар и раскладку»; документ описывает только круг 30 км, fail-closed и очистку эффекта, а `SunSafeRadiusMeters=41 км`/HomeSpawn/точки/поля/станции/конвои/heat-push есть лишь в `docs/Tech_World.md:19` | добавить строку со ссылкой на `SunSafeRadiusMeters` и `Tech_World.md` в `Tech_Combat.md`.
- minor | `docs/Tech_Combat.md:118,132,133` vs `audit.md:47-52` | Проверки/воспроизведение ссылаются на предфинальные артефакты `gw_sim_50h_021.json` и `gw72_bugfix_smoke_legacy.txt` (18:01, до правок ревью/регрессии), тогда как финальные доказательства в аудите - `gw_sim_50h_022.json` и `gw72_bugfix_smoke2.txt` (18:19); финальный смоук в доке не отражён | обновить пути в `Tech_Combat.md` до `022`/`smoke2` (значения хэша и 30/0 совпадают).

## Проверено по источникам и логам

- `[x]` §1-§4: `SunSafeRadiusMeters`/HomeSpawn/PlacePoint/PlaceAsteroidFields (`WorldGenerator.cs:78,143,419,534`), `HasStationClearance`/`TrySampleBasePosition`/homeConvoy (`StrategyInitializer.cs:250,417,443-482`), `Crew=-1`+`<-1` (`StrategyRecords.cs:85`, `GlobalWarState.cs:404`), `BeamRangeT(NaN)=1`, логи, sight x4 без гейта, очистка `_shipEffects`, fail-closed, `Lazy<ID>`/`MaxRange`, скрипты, `.gitignore`, `COSMOTEER_GAME`, тесты и доки - присутствуют.
- Доказательства: `gw72_bugfix_build2.log` (`0` ошибок, 512/512, smoke ok), `gw_sim_50h_022.json` (`f25168f0ecb7b5a2`, `invariants=False`, `negative/nan/outside=False`), `gw72_bugfix_smoke2.txt`/`_game.txt` (`PATCHES applied=30 failed=0`, `STRAT blueprints ok=44 missing=0`, ошибок 0, dev-следов 0), SHA256 DLL/`mod.rules` совпали с `build\mod` и установленным профилем, `AGENTS.md` = 60 строк.
- Отложенное (7 пунктов, `audit.md:32-38`) перечислено с причинами; `requirements.md:20` (7.3) - будущая задача, не часть этого багфикса, в плане оговорена.

## Чего нет в тестах

- `CreateNew(100k)`+`ValidateState`, legacy-hot флоты/конвои, юниты на `CreateShip`/sun-патчи, не-GW живой прогон и вход/выход за 30 км (последние два отложены с причиной).
