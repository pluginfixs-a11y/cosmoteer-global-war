# 8.7 (итерация 034): сводка отчётов багханта и ворот (01.01.2027)

| ID | модель | область | severity | суть | path:line | проверка | решение |
|---|---|---|---|---|---|---|---|
| iceman-01-1 | iceman-contributor-free | станции 7.4/8.2/save | major | `CaptureStationByShip` + `RealBattleTracker` → оба `StationCaptured` и `RealBattleResolved captured` | StrategySim.cs:1838 | контракт 7.5 (`Stage75Tests:365-406`), не дубль | принято, не меняем (audit.md) |
| iceman-01-2 | iceman-contributor-free | StationLod | major | `IOException` загрузки → `"blueprint missing"` permanent, переживает rebuild | StationLod.cs:700-705,775-789 | подтверждено по коду | чиним (план 1.8) |
| iceman-01-3 | iceman-contributor-free | save | major | `PrepareSaveAsync` без `SyncLive` может сохранить живую станцию, чей корабль уже мёртв | StrategyRuntime.cs:752-763 | подтверждено по коду | чиним (план 1.8) |
| iceman-01-4 | iceman-contributor-free | StrategySim | minor | `CaptureStationByShip` не ставит `NextBattleTick` | StrategySim.cs:1920-1952 | подтверждено по коду | чиним (план 1.8) |
| iceman-01-5 | iceman-contributor-free | StationLod | minor | stale demat-ветка не чистит `_dematFailureCounts` | StationLod.cs:794-805 | подтверждено по коду | чиним (план 1.8) |
| iceman-01-6 | iceman-contributor-free | StationLod | minor | permanent failure не очищается при уничтожении станции | StationLod.cs:484 | подтверждено по коду | чиним вместе с iceman-01-2 |
| iceman-02-1 | iceman-contributor-free | CombatPatches | major | 750 м kill-loop без guard/try-catch роняет весь GW sun heat на тик | CombatPatches.cs:125-150 | подтверждено по коду | чиним (план 1.8) |
| iceman-02-2 | iceman-contributor-free | TunnelManager | major | станции/якорь не исключены из tunnel drag/align | TunnelManager.cs:346-465,214-263 | подтверждено по коду (шов 8.7) | чиним (план 1.8) |
| iceman-02-3 | iceman-contributor-free | BoostManager | major | `IsEligible` пускает станцию/якорь в boost | BoostManager.cs:179-214 | подтверждено по коду (шов 8.7) | чиним (план 1.8) |
| iceman-02-4 | iceman-contributor-free | CombatPatches | minor | kill-loop не пропускает астероиды (как raycast) | CombatPatches.cs:125-150,181 | подтверждено по коду | не меняем (ванильный kill), пометка в docs |
| iceman-02-5 | iceman-contributor-free | TunnelManager | minor | `GetValue` state/cache для всех кораблей каждый тик | TunnelManager.cs:386-399 | подтверждено по коду | чиним quickwin (план 1.8) |
| iceman-03-1 | iceman-contributor-free | StrategySim | major | no-endpoints дроп trade-конвоя не пишет salvage/lost кораблей в экономику | StrategySim.cs:552-569 | подтверждено по коду | чиним (план 1.8) |
| iceman-03-2 | iceman-contributor-free | StrategySim | major | mining-конвой залипает навсегда при мёртвой/чужой/отсутствующей home или поле | StrategySim.cs:887-905 | подтверждено по коду | чиним (план 1.8) |
| iceman-03-3 | iceman-contributor-free | StationLod | minor | `SyncLive` удаляет junk-обломок станции при уже destroyed записи | StationLod.cs:292-301 | подтверждено по коду | чиним (план 1.8) |

Итог багханта 8.7-prep: 3 отчёта (`iceman-01`, `iceman-02`, `iceman-03`), находок 14: major 8 (1 принят как контракт 7.5, 7 чиним), minor 6 (4 чиним, 1 quickwin, 1 не меняем с пометкой). Самопроверка: iceman-01 - ручная сверка, iceman-02 - ручная сверка, iceman-03 - вложенный reviewer на той же модели подтвердил 3/3.

## Ворота после кода (01.01.2027)

| отчёт | модель | итог | находки | решение |
|---|---|---|---|---|
| `reviewer-8.7.md` | `opencode-go/hy4-flash` | 0 blocker / 0 major | 6 minor, 2 nit | minor 1-7 исправлены (откат времени `LastNow`, NaN-батарея, guard `gm.State?.World`, `AdoptExisting` + тег обломка, тест перемешанного порядка + контракт `NotifyShipsLost`, `WreckRuntime` лог 5 с/счётчики по факту удаления, `WrecksCreated++` в `AddWreck`); nit 1 (LOD-спрайты) отложен, nit 2 (`CloneTuning` туннели) оставлен как пре-фикс |
| `goldfish-drift.md` | `opencode-go/hy4-flash` | план 1.1-1.8 закрыт; 1 major, 4 minor, 2 nit | major: G2 sustained 6.4-6.9 fps / p5 2.3-2.4 (база 40.8-41.9 / 22.0-22.6) ниже 60/30 | major не закрыт формально: числа честные, причина - фон сейва (~41 fps) + шторм 48 станций/30 с; вынесено владельцу (`audit.md` §3-4); minor 1-4 исправлены, nit 1-2 приняты |
| `iceman-contributor-free-01-core-anchor-wrecks.md` | `iceman-contributor-free` | 2 major, 2 minor | major: mining-конвой `Unloading` при смене дома выгружал руду удалённо; `NormalizeStage8` при lifetime < 600 оставлял delay >= lifetime -> `ValidateTuning` браковал. minor: переполнение `NextWreckId == int.MaxValue`; `WrecksCreated++` при null-обломке/локальной экономике | major 2 исправлены + clamp нормализации; minor 2 исправлены (`AddWreck` guard `maxId == int.MaxValue`, счётчик внутри `AddWreck` только при создании) |
| `iceman-contributor-free-02-mod-anchor.md` | `iceman-contributor-free` | 1 major, 2 minor | major: `WreckRuntime` мог удалить привязанный junk по age/cap, пока Core-обломок жив (desync). minor: `EverHadAnchor` терялся после load у корабля с разрушенной деталью; `DrainAccumulator` переживал сброс | исправлены: живые привязанные обломки защищены от age/cap, скан детали для `EverHadAnchor` идёт и по разрушенной детали, `DrainAccumulator` сбрасывается в Off; спор «якорь на обычном корабле» - по плану (anchor-capable), не меняем |
| `iceman-contributor-free-03-seams.md` | `iceman-contributor-free` | 2 major, 1 minor | major: `AdoptExisting` (junk с S-тегом) не вешал `globalwar.wreck.<id>`; quickwin `TunnelManager` мог оставить stale active cache при исключении. minor: `SimHarness` не проверял позицию обломка (0.9R) | исправлены: `LinkStationWreckTag` в `AdoptExisting` + инициализация `Tags`; early-return проверяет stale cache; `ValidateEconomy` получил `maxR`/`outside` и проверяет позицию |

Итог ворот после кода: blocker 0; major 6 (5 починено и покрыто тестами/кодом, 1 открыт - G2 sustained, вынесен владельцу); minor/nit: исправлено 15, отложено 2 (LOD-спрайты, `CloneTuning` туннели принят). Тесты после фиксов 760/760, `build.ps1` зелёный, 50 ч перегнан (`gw_sim_50h_087b`), финальный смоук `gw87_final_smoke.log` (32/0), `install-mod.ps1` (бэкап `settings.rules.bak-globalwar-20270101-105717`).
