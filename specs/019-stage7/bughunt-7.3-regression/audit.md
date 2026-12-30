# Аудит регрессионного багханта 7.3 + критичные участки (30.12.2026)

База: `365d4bb` (7.4 + багфикс 7.1-7.3). 4 агента на `opencode-go/iceman-contributor-free`: `reports/iceman-01-giant-7.3.md`, `iceman-02-stations-7.4.md`, `iceman-03-hotpaths.md`, `iceman-04-patches-world.md`; сводка - `reports/INDEX.md`. План: `plan.md` (Goldfish: 5 minor, все учтены до кода; drift-check - все R01-R09, R11-R13 сделаны, R10 отклонён). Цель: повторный малый багхант 7.3 и критичных участков после 7.4, проверка и починка реальных находок.

## Что починено

- **R01-R05 station-LOD** (`src/CosmoteerGlobalWar/Strategy/StationLod.cs`):
  - `MarkStationDestroyedSafe` (`:848-876`): при ошибке `MarkStationDestroyedByShip` или `world==null` fail-closed ставит `Health=0`, `DestroyedAtTick=max(1,tick)` и пишет `LogOnce`; успешный путь/события/статистика не меняются. Применён в `AdoptExisting` junk (`:140`) и dead (`:155`), `SyncLive` внешний `Health<=0` (`:241`), гибель/исчезновение корабля (`:267`, mark до `Unbind`), нулевой HP (`:299`).
  - `SyncLive`: non-finite `record.Health` (NaN/Inf) нормализуется в `1f` с выравниванием `binding.LastHealth` (`:278-284`), чтобы не сработала ветка «record wins» и живой корабль не лечился до полного HP; затем ship-wins подтягивает реальное HP. В `AdoptExisting` non-finite HP нормализуется до проверки `valid` (`:146-149`), внешний `Health<=0 && DestroyedAtTick==0` помечается погибшим (`:155`).
  - Устранены сценарии: ошибка mark после unbind/strip -> живая запись + дубль станции от планировщика; нулевой HP -> зомби-запись; adopt junk -> тот же дубль; NaN HP -> залипание.
- **R06 radar** (`src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:236-240`): `OnGameStarting` (фактический reset-путь; метода `Reset()` в классе нет) осушает `ConcurrentQueue<Ship> _invalidations` до сброса кэшей, stale `Ship` refs не живут до следующего `Update`.
- **R07 strategy** (`src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2640,2708,2713`): `CollectBytesRecords` переиспользует `_collectPendingKeysScratch` вместо `new HashSet<long>()` каждый prune-pass; `BuildPendingKeySet` делает `Clear()`.
- **R08 combat patches** (`src/CosmoteerGlobalWar/CombatPatches.cs:274-279`): `finally` в `DoSunRaycast` сбрасывает `_rayShip`, `_rayLocalStart`, `_rayLocalEnd` (ThreadStatic не остаётся грязным).
- **R09 boost log** (`src/CosmoteerGlobalWar/BoostManager.cs:850-855`): убран дублирующий явный human-лог отмены заряда уроном; переход `Charging->Recovery` логирует `SyncPhase/OnTransition`. Потеря `part=` в этой строке - принятый риск (ship id и переход остаются).
- **R11 giant adopt** (`src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:814-911`): `AdoptExisting` пропускает `null`/disposed/`Rules==null`/не-asteroid/без тегов; обработка одного корабля в try/catch; `hasOurTag`/`alreadyAdopted` объявлены до try, в catch помеченный корабль всё равно попадает в `tagged`/`keep` (cleanup), плюс `LogOnce` - дубль слота не остаётся при исключении после разбора тега.
- **R12 MP fallback** (`src/CosmoteerGlobalWar/World/WorldSpawner.cs:172-186`): проверяются `Rules != null && Rules.IsAsteroid`, `versionTag` и `ourTag` (как SP `SpawnRock`), при ошибке - rollback.
- **R13 comment** (`src/GlobalWar.Core/Strategy/StrategyInitializer.cs:276-277`): «near their field (inside on large radii; small 100k fields are smaller than minDist)» вместо неверного «inside».
- **R10 отклонён**: ранний выход до crew-kill при `RaycastsPerDiameterPerSecond<=0`/`EffectsRadiusFactor==null` не дефект - ванилла `D:\Temp\decomp\cosmoteer\Cosmoteer.Simulation.Doodads\PlanetDoodad.cs:621-629` возвращается там же до crew-kill; текущие правила солнца имеют оба параметра.
- **Reviewer minor** (`AsteroidFieldLod.cs:816-909`): в catch `AdoptExisting` помеченный (`hasOurTag`) корабль добавляется в `tagged` (и `keep` при `alreadyAdopted`) + `LogOnce`; иначе исключение после разбора тега оставляло дубль слота вне cleanup.
- **AGENTS.md:47**: правило ревью/багханта приведено к новым глобальным правилам (1 Goldfish/`hy4-flash`, код-ревью `hy4-flash`, багхант на бесплатных iceman/beam, hy4 - перепроверка/ZDR).

## Ворота

- Сборка: `pwsh -File scripts\build.ps1` (`D:\Temp\gw_r2_build2.log`, финальная после reviewer minor) - 0 ошибок, **552/552** тестов, `SimHarness smoke ok: --quick --determinism, --stage7-loop --hours 0.1 --determinism`; `build\mod` без pdb/deps; `DEVSTATION` в DLL нет.
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_031.json`/`.log`): `stateHash=e912d90cd260c1f3`, `DETERMINISM ok hash1=hash2=e912d90cd260c1f3`, `invariants=0`, `negative=0 nan=0 outside=0`, `battles=459 stationBuilt=471 stationDestroyed=495 stationCaptured=192 sectorCaptures=86 resettles=17 capitulationTick=36000 winner=0 fronts=11`, tickAvg 0.0947 / p99 0.2502 / max 24.10 мс.
- Финальная сборка: `GlobalWar.dll` 382976 Б SHA256 `D55E1A8905C776FCB6655FCF5F7D8DA8A9F6F6BE7F152AAD9AE5984009241DB7`; `A_GlobalWarCore.dll` 274432 Б SHA256 `3608BA16F305601DE939AF13F89ED1E19ECFFE76B824868449EC452D6D502245`; `mod.rules` 11551 Б `AC6C065D9A66E93CF76828F1A8A0233643E5C7504E27963A493B5970773DD747`.
- Смоук `.test-run` финальной сборки (`D:\Temp\gw_r2_smoke2.txt`, 109 строк): `PATCHES applied=30 failed=0`, `BOOT ok`, `STRAT station blueprints ok=16 missing=0 ai=1/1`, `STRAT adopt tagged=13 stale=0`, `WORLD asteroids adopt tagged=0 stale=77`, `giant spawned rule=globalwar.giant_copper boundingRadius=461 spawnRadius=792`, `station materialize S20048 ... hp=1.000 radius=39 ms=8.6 loadMs=133` (`commit slow 8.6 > 8.0`), `S20080 ... ms=4.6 loadMs=123`, `startup 164.6/72.3 frameMsAvg=6.07 frameMsMax=13.83`, строк `TELEMETRY`/`BOOST ai`/ошибок/исключений 0.
- Профиль владельца: `install-mod.ps1` выполнен (бэкап `settings.rules.bak-globalwar-20261230-221356`), SHA256 `GlobalWar.dll`/`A_GlobalWarCore.dll`/`mod.rules` в `Mods\globalwar` совпали с `build\mod`, лишних pdb/deps нет.

## Ревью и Goldfish

- Goldfish плана (`hy4-flash`): 5 minor - R05 `binding.LastHealth` (учтено: выравнивается, иначе ветка record-wins лечила бы корабль), рантайм-проверка exception/NaN (отмечено как не проверенное в рантайме), untracked `.opencode/goals/` (коммит только исходников и спеки), отсутствие `audit.md` (создан), потеря `part=` в R09 (принятый риск). Повтор не гонялся (minor).
- Goldfish drift-check (`hy4-flash`): R01-R09, R11-R13 сделаны; R10 отклонён; отклонения: `OnGameStarting` вместо несуществующего `Reset()`, mark до `Unbind` (на Core-состояние не влияет), `AGENTS.md:47` вне R-списка; заглушек/TODO нет.
- `reviewer` (`hy4-flash`): 0 blocker/major, 1 minor - catch в `AdoptExisting` не регистрировал помеченный корабль в cleanup; починено (см. выше), повтор не гонялся (minor).

## Не проверено в рантайме

- R01/R02/R04 (исключение `MarkStationDestroyedByShip` и `world==null`) и R05 (NaN/Inf `record.Health`) - проверены кодом и ревью, в смоуке без dev-хука не воспроизводятся; тесты мода game-free не покрывают `StationLodRuntime`.
- R06 осушение очереди, R07 scratch, R08 сброс ThreadStatic, R11 битый корабль в adopt, R12 редкий drop version tag в MP - проверены кодом/ревью; смоук покрывает штатные adopt/materialize/demat/giant spawn.
- Новых тестов не добавлено (552/552 - база); поведение мода проверяется смоуком `.test-run`.

## Отложено / вне объёма

- Ранее отложенное из `7.4-stations/audit.md` и `bughunt-7.1-7.3/audit.md`: destroyed rocks в сейве (v5/7.5/8), MP LOD/старые unversioned камни (13), перф-рефакторы 7.7 (static-кэш карты, InNebula, GUI-батчи радара, TickContacts/RebuildCache/AdoptExisting-индекс, SettingsGui JSON, BoostGui params, RunPass scratch, Thruster.Force/ClampCoverage), `HasStationTag` ToString alloc, adopt сверх бюджета, `Ship.Load` на пуле потоков.
- Реальная осада/урон станций - 7.5; экономика - этап 8; MP-синхронизация - этап 13.

## Сборка/профиль/коммит

- `install-mod.ps1` (30.12.2026 22:13): бэкап `settings.rules.bak-globalwar-20261230-221356`; SHA256 в `Mods\globalwar` совпали с `build\mod` (D55E1A89…/3608BA16…/AC6C065D…); лишних pdb/deps нет.
- Git: коммит `3effc53` (поверх `365d4bb`), push `main -> origin` (`pluginfixs-a11y/cosmoteer-global-war`); `.opencode/goals/` не коммитился (untracked).
