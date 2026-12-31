# Этап 7 «Живой мир у игрока и перф-гейт (G2)»: итог 7.1-7.8

Закрыт 31.12.2026. Основание: `docs/plans/roadmap.md:168-185`, `docs/plans/roadmap.md:185` (DoD этапа), разбивка `specs/019-stage7/breakdown.md`, решение владельца 31.12.2026 по G2 (sustained-критерий, Q143 A/B/D не применяются).

| подэтап | итерация | итог | аудит |
|---|---|---|---|
| 7.1 лимиты и тестовый корабль 2000+ деталей (`globalwar.heavy_grid` 2220 деталей, Huge 1000x1000) | 019 | закрыт 30.12.2026, 461 тест, `docs/Tech_Grid.md` | `7.1-grid/audit.md` |
| 7.2 жар солнца, оружие x4 и falloff, лучи, визуал | 020 | закрыт 30.12.2026, 514 тестов, `PATCHES applied=30`, `docs/Tech_Combat.md` | `7.2-combat/audit.md` |
| 7.3 giant-рудные астероиды 500+ тайлов | 021 | закрыт 30.12.2026, 531 тест, `docs/Tech_World.md` | `7.3-giant-asteroids/audit.md` |
| 7.4 физические станции и пиратские базы | 022 | закрыт 30.12.2026, 552 теста, `docs/Tech_Sim.md` §17 | `7.4-stations/audit.md` |
| 7.5 ИИ флотов, реальный бой, Q113 + багфикс 7.5.1 | 023 | закрыт 31.12.2026, 591 тест, `docs/Tech_Combat.md` §7.5 | `7.5-fleets/audit.md` |
| 7.6 Observer и переходы зон 30/35 км + багфикс 7.6-prewave | 024 | закрыт 31.12.2026, 617 тестов, схема v5, `docs/Tech_Sim.md` §19 | `7.6-observer/audit.md` |
| 7.7 G2 (normal/heavy/stasis100/battle15/25/50/observer), бюджеты, багфиксы 7.6-tests и 7.7-prep | 025 | закрыт 31.12.2026, 632 теста, G2 по sustained-решению владельца (`docs/Tech_Perf.md` §7.4-7.5) | `7.7-g2/audit.md` |
| 7.8 MVP 10v10, разгон x5/x10 в бою, негативные сценарии, удаление хука | 026 | закрыт 31.12.2026, 635 тестов, 50 ч `39921e73e217bc60` | `7.8-mvp/audit.md` |

## Проверки DoD этапа (`roadmap.md:185`)

- Таблица FPS 15/25/50 с числами по методике `Tech_Perf.md`: `docs/Tech_Perf.md` §7.4 (3 повтора x 7 сцен) + §7.6 (MVP 10v10); формальный `fpsMin>=30` не выполнен на battle50/observer/heavy из-за одиночных фоновых всплесков, владелец 31.12.2026 принял sustained-критерий (`fpsAvg`/`fpsP5`), Q143 A/B/D не применялись.
- Бой идёт сам: `mvp10v10` - 2 повтора сида 123456789, `RealBattleResolved` на тиках 211/216, победитель `winner=0`, урон обеих сторон (dmgA 1.000/1.000, dmgB 0.445/0.397), потери обеих сторон (4/10 и 3/10), без ручных команд.
- Материализация без дублей (одиночка): `dup=0`, `extra=0`, `STRAT adopt tagged=83 stale=0` (штатный сейв), `tagged=20 stale=0` при QuickSave/Load в середине боя; кооп - этап 13.
- MVP 10v10 пройден и записан: `specs/019-stage7/7.8-mvp/audit.md`, `docs/Tech_Combat.md` §7.8; сверх-разгон x5/x10 с отключением щитов/оружия в Charging/Active/Recovery; срыв уроном; ИИ Q113 (`BOOST ai start` вне 30 км -> `BOOST ai cancel reason=combat`); негативы: повтор сида, зона 35 км (demat+автобой), QuickSave/Load.
- Финал: хук сцен `G2Scenario`/`gw-scene.json` удалён после приёмки 7.8; финальный смоук `D:\Temp\gw78_final_smoke.log`: `SCENE` 0 строк, `PATCHES applied=30 failed=0`, `BOOT ok`, `adopt tagged=83 stale=0`, в DLL `DEV77`/`SCENE`/`gw-scene` = 0; `build.ps1` 635/635 + 3 гейта; 50 ч `39921e73e217bc60`; установка `install-mod.ps1`, коммит/push `origin/main`.

## Багханты этапа

- `bughunt-7.1-7.2`, `bughunt-7.1-7.3`, `bughunt-7.3-regression` (7.2/7.3), `bughunt-7.5`, `bughunt-7.5-prewave`, `bughunt-7.6-prewave`, `bughunt-7.6-tests` (62 находки: 47 fixed / 12 deferred / 3 false), `bughunt-7.7-prep` (34 находки: 34 fixed `hy4-flash` + финальный reviewer 5 fixed), 7.8: 2 iceman-отчёта (0 blocker, 2 major, 5 minor - все исправлены или учтены).
- Отложенные находки 7.6-tests (12 minor) - `bughunt-7.6-tests/audit.md`; `CombatPatches` без xUnit-стенда (deferred major).

## Что осталось за рамками этапа 7

Этап 8 (экономика, станции, верфи, конвои, туннели, О-6/О-14), mother-ship (11), UI фракций/новостей (12), полный кооп (13), релиз (14), MP 2 ПК на текущих 30 патчах (G1 проверен на 14 патчах 25.12.2026).
