# 8.7 - игровые улики (.test-run)

Дата: 01.01.2027. Сборка `build\mod` на момент снятия улик: `GlobalWar.dll` 477696 Б `F0E1CC3F...`, `A_GlobalWarCore.dll` 440832 Б `6FF526EF...`. После ворот (фиксы ревью/багханта) финальная сборка: `GlobalWar.dll` 478208 Б `903D7DF7...`, `A_GlobalWarCore.dll` 440832 Б `BCD77ACC...`; на ней пройдены смоук `gw87_final_smoke.log`, 760/760 тестов и 50 ч `gw_sim_50h_087c` (сценарий и G2-замер на финальной сборке не перезапускались: dev-хук удалён, изменённые фиксами пути покрыты тестами; см. `audit.md`).
Стенд: `scripts\prepare-test-profile.ps1` (копия `build\mod` в `.test-run\save\Mods\globalwar`), канонический сейв `Quick-Save 2026-12-31_03-08-02.savedgame` (Observer, схема v5 -> v6), запуск через Steam `--rootsavepath .test-run\save --rootcachepath .test-run\cache --no-audio`.
Временный dev-хук `AnchorScenario` (`gw87.json`, `mode=scenario|perf`) использовался для сценария и G2-замера и удалён до финальной сборки (`AnchorScenario`/`gw87`/`ANCHOR scenario`/`station_death` в обеих DLL = 0).

## 1. Сценарий якоря/станции/обломков (Observer, x1)

Лог: `D:\Temp\gw87_scenario.log` (копия `evidence/gw87_scenario.log`), скриншоты `D:\Temp\gw87_scenario_anchored.png`, `gw87_scenario_wreck.png`, `gw87_scenario_final.png` (копии в `evidence/`).

Ключевые строки лога (сокращённо):

```
PATCHES applied=32 failed=0
STRAT adopt tagged=83 stale=0
STRAT station adopt tagged=3 stale=0 live=3/16
MODE START loaded=True mode=Observer seed=141296857001809201 schemaVersion=6
ANCHOR spawn ship=E257A0E7 d=45000 part=ok toggle=False
ANCHOR drift reason=off d0=45000 d1=44990 delta=10 shifted=True
ANCHOR toggle on battery=1.00
ANCHOR active=1 anchored=0
ANCHOR active=0 anchored=1
ANCHOR anchored d=44990 battery=1.00
ANCHOR hold d=44990 drift=0 battery=0.98 held=True
ANCHOR push d=44990 drift=0 restored=True
ANCHOR toggle off
ANCHOR drift reason=off-after-hold d0=44990 d1=44980 shifted=True
ANCHOR re-anchored d=44980
ANCHOR part destroyed
ANCHOR drift reason=destroyed d0=44980 d1=44971 shifted=True
ANCHOR station record added id=20216 d=2300
STRAT station materialize record=S20216 kind=Station faction=0 blueprint=Med Imperium Trade Station hp=1.000 radius=58 ms=8.5 loadMs=154
ANCHOR station materialized id=20216 ok=True hull=True
ANCHOR station killed id=20216
WRECK station physical record=S20216 wreck=93 tick=125
STRAT station destroyed record=S20216 tick=125 wreck=93
ANCHOR station destroyed id=20216 wrecks=1 created=94
WRECK cleanup count=10 removed=1 core=1 age=0 cap=0 activeCore=1
STRAT station materialize record=S20216 kind=Station faction=0 blueprint=Med Imperium Trade Station hp=1.000 radius=58 ms=5.7 loadMs=167
ANCHOR station rebuilt id=20216 alive=True materialized=True defense=2.50 wrecksSalvaged=102 wrecksExpired=0 wrecksDiscarded=0
ANCHOR scenario done
```

Что подтверждено:
- деталь `globalwar.station_anchor` в чертеже `globalwar.anchor_station` (Model-L + якорь) стартует выключенной (`toggle=False`, `PowerToggle Default=0`);
- гравитация солнца (ядро `SolarGravityRules`, в моде `AnchorManager`) тянет корабль без якоря к солнцу: 45000 -> 44990 м за 10 с (`delta=10`). В игре на лёгкий корпус действует собственное торможение/сопротивление, поэтому смещение ~1 м/с, а не 0.5*1.5*100 м; направление к солнцу подтверждено;
- включение якоря при полной батарее: `Activating` -> `Anchored` за ~3 с; удержание 10 с `drift=0`, батарея 1.00 -> 0.98 (расход 4/с = 2% от 2000);
- толчок 300 м/с: возврат к точке (`drift=0, restored=True`);
- выключение тумблера: удержание снято, снос к солнцу 44990 -> 44980 (`shifted=True`);
- повторное включение -> `Anchored`, разрушение детали (`part destroyed`): удержание снято, снос 44980 -> 44971 (`shifted=True`), флаг `EverHadAnchor` держит гравитацию;
- станция с S-тегом: запись `S20216` материализована `StationLod` (Med Imperium Trade Station), убита уроном -> `STRAT station destroyed ... wreck=93` + физический junk с тегом `globalwar.wreck.93` (`WRECK station physical`); Core создал `WreckRecord` (`wrecks=1`), через задержку 4 тика обломок переработан (`wrecksSalvaged` вырос), `WreckRuntime` снял привязанный junk (`WRECK cleanup ... core=1`, причина core-gone); через 8 тиков (dev-тюнинг сценария) станция восстановлена `StationBuilt` (`alive=True, defense=2.50`), `StationLod` материализовал её заново (`STRAT station materialize`).

Оговорка: камера канонического Observer-сейва далеко от заспавненного корабля (80 км), поэтому на скриншотах виден только интерфейс (верхняя панель x1 без «ПАУЗА», портрет `anchor_station` внизу слева, метка на радаре) и лог; сам корпус в кадр не попадал.

## 2. G2 sustained: массовая гибель станций (3 повтора)

Методика (план 8.7 §1.6): 16 кораблей `Small Imperium Trade Station` с ИИ `DefensePlatform` на кольце R=4 км вокруг (120 км, 0) от солнца; окно 30 с `WorldPerfProbe.BeginLong(..., 30.0, 120)`; база - 16 живых станций; опыт - 3 цикла по 9 с реального времени: убить все 16 уроном, заспавнить 16 новых; очистка `WreckRuntime` (кап 12/возраст 7200 с). Real-time циклы введены потому, что при гибели станций время симуляции замедляется; проба меряет реальное время.

Логи: `D:\Temp\gw87_perf1.log`, `gw87_perf2.log`, `gw87_perf3.log`; скриншоты `D:\Temp\gw87_perf{1,2,3}_final.png`.

| повтор | окно | fpsAvg | fpsMin | fpsP5 | frameMsAvg | frameMsP95 | frameMsMax | frames | ships |
|---|---|---|---|---|---|---|---|---|---|
| 1 | `station_death_base` | 40.8 | 5.1 | 22.1 | 24.54 | 45.26 | 195.64 | 1223 | 110 |
| 1 | `station_death` | 6.7 | 0.8 | 2.3 | 149.28 | 425.83 | 1267.31 | 202 | 114 |
| 2 | `station_death_base` | 41.1 | 5.1 | 22.0 | 24.31 | 45.41 | 194.41 | 1235 | 110 |
| 2 | `station_death` | 6.4 | 0.8 | 2.3 | 155.77 | 431.73 | 1220.27 | 193 | 116 |
| 3 | `station_death_base` | 41.9 | 5.1 | 22.6 | 23.88 | 44.24 | 196.04 | 1257 | 110 |
| 3 | `station_death` | 6.9 | 0.8 | 2.4 | 145.80 | 413.72 | 1189.06 | 207 | 115 |

Честная интерпретация:
- **База 40.8-41.9 fps / p5 22.0-22.6 уже ниже порога sustained (60/30)**: это состояние канонического Observer-сейва на x1 без единого корабля 8.7 (96 кораблей, 225 флотов/74 конвоя, тик стратегии 10-40 мс раз в секунду; авто-проба `startup` в сценарии дала те же 40.8/20.7). То есть порог 60/30 не проходит фон, а не добавленные объекты (16 станций на базе почти не меняют fps: 40.8 против 40.8).
- **Окно массовой гибели 6.4-6.9 fps / p5 2.3-2.4**: 3 волны по 16 станций, каждая гибель порождает 26-40 junk-кусков (в логах `WRECK cleanup count=41..73`), физика и эффекты взрывов роняют кадры; `WreckRuntime` за 1 с срезает junk до 12 (`removed=15..61`, `cap=...`), но шторм взрывов 48 станций за 30 с держит окно в 6-7 fps. `suspends=2` в каждом окне (пауза/подвисание ОС).
- Сравнение с 8.6b G2 (`docs/Tech_Perf.md` §7.7): сцены 7.7 сбрасывали мир в нейтральное состояние (`G2Scenario`), поэтому давали 76-164 fps; здесь замер на живом каноническом Observer-сейве и в предельном шторме, которого в обычной игре нет (48 станций за 30 с). Числа зафиксированы как есть; регрессия 8.7 по сравнению с базой - падение в шторме, вне шторма база не изменилась (40.8-41.9).
- После окна тестовые корабли удаляются, fps возвращается к базовым; `WreckRuntime` держит физические обломки <= 12 (в сценарии `activeCore` 41-62 обломков Core при 12 физических junk).

## 3. Финальный смоук и установка

- `D:\Temp\gw87_final_smoke.log` / `.png`: `PATCHES applied=32 failed=0`, `BOOT ok`, `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `STRAT adopt tagged=83 stale=0`, `RADAR reset loaded=true`, ошибок нет; строки dev-хуков в `GlobalWar.dll` и `A_GlobalWarCore.dll` = 0.
- `scripts\install-mod.ps1`: установлено в профиль владельца `76561199240971302`, бэкап `settings.rules.bak-globalwar-20270101-105717` (после фиксов ворот; ранее `...-103745` до фиксов).
- 50 ч `SimHarness` (`D:\Temp\gw_sim_50h_087c.json`, `D:\Temp\longrun\gw50h_087c.log`; до фиксов `gw_sim_50h_087.json` - тот же хэш и счётчики): `invariants=0 negative=0 nan=0 outside=0`, `DETERMINISM ok hash=f1d21f89b235d2f0`, `stationBuilt=1045 stationDestroyed=1104 stationsRebuilt=1045`, `wrecks created=3536 salvaged=2577 expired=79 discarded=873 active=7`, `tickAvgMs=0.3533 tickP99Ms=0.7963 per1000AvgMs=0.5528 per1000P99Ms=1.2462`.
