# Goldfish drift-check 7.3 (после реализации, hy4-flash, 30.12.2026)

## Дрейф план/требования ↔ рабочее дерево

- minor | `docs/Tech_World.md:176` | Утверждает как факт «дальше QuickSave/Load - `adopt tagged=N stale=0`», хотя `audit.md:27,43` прямо говорят, что повторный QuickSave/Load на 7.3 не прогонялся; измерен только первый re-LOD (`adopt tagged=0 stale=77`). | Пометить в `Tech_World.md` как ожидаемое/непроверенное (или прогнать повторный смоук).
- nit | `src/GlobalWar.Core/World/AsteroidFieldLayout.cs:501-502` | XML-комментарий класса `AsteroidLodRules` всё ещё гласит «a giant megaroid takes 4», при том что `GiantSlotWeight = 8` (`:508`) и giant в 7.3 - рудный астероид, а не `megaroid_l`. | Поправить комментарий: 7.3 giant ore asteroid, 8 слотов.

## Сверка с журналами/артефактами (расхождений нет)

- `build\mod\GlobalWar.dll` `F3978BAA...9C9D6` (364032 Б), `A_GlobalWarCore.dll` `35BE3203...77B91F` (266240 Б), `mod.rules` `AC6C065D...DD747` (11551 Б) совпали с `audit.md:32`; 3 хэша и `doodads/giants` (8), `ships/giant_asteroid` в профиле владельца совпали (`audit.md:34`), бэкап `settings.rules.bak-globalwar-20261230-190736` на месте.
- `gw73_build2.log`: 0 ошибок, 531/531, `SimHarness smoke ok`; `gw_sim_50h_024.json`: `stateHash=f25168f0ecb7b5a2`, `invariants/negative/nan/outside=false`, tick 0.1208/0.2988; `gw73_smoke_final.txt`/`_game.txt`, `gw73_smoke_traverse2.txt`: 30/0, `giant rules ok=8`, `adopt stale=77`, `giant spawned ... boundingRadius=461/792`, `asteroid-field 162.7/73.3`, `field-traverse 164.2/74.8`, `DEVGIANT` в DLL/смоуке/исходниках нет; `gw73_old_rocks.savedgame` 891634 Б.
- DoD: 500+ протяжённость (ShipScale 14, 644..1134 тайла моделью, boundingRadius 461 -> ~922 тайла), 100% руда (8 правил `AsteroidDepositsStage`), 1 giant/поле, containment/`GiantFitsField` 892, префлайт fail-closed до адопции, `AdoptTolerance=10` + `MatchesSavedRock`, FPS >= 30, `AGENTS.md` 60 строк, отложенное с причинами в `audit.md:36-44` - подтверждено кодом/тестами/логами.

## Чего нет и что не проверено

- Нет отчёта `reviewer` в `reports/`; `audit.md:48` всё ещё заполнитель «Заполняется после reviewer...».
- Не проверены (задекларировано в `audit.md:36-44`): повторный QuickSave/Load после re-LOD, живое столкновение корабля с giant, ручной майнинг (этап 8), MP (этап 13), визуал/FPS на других сидах и разрешениях. Сборку/тесты/игру не запускал (read-only drift-check).
