# 007d: игровые улики (27.12.2026, `.test-run`, RU 1920x1080 Dpi125)

Сборка: `scripts\build.ps1` 272/272, `PATCHES applied=18 failed=0`. Временных хуков нет (`RadarDevHooks`/`radar-dev` в дереве отсутствуют).

Смоук финальной сборки 272/272 после раунда 2 (27.12.2026 13:42-13:44, `.test-run`, Dpi125): `BOOT ok`, загрузка сейва `пц007в` - `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1715283 ms=14.94`, `MODE START loaded=True mode=Main ...`, `RADAR init ... name="Enforcer" blocks=2 range=45km mode=Cone entities=598`, `WORLD perf label=startup fpsAvg=93.9 fpsMin=37.3`; ошибок нет. Примечание: `prepare-test-profile.ps1` при запущенной игре не может перезаписать DLL (Access denied) и оставляет профиль неполным (`mod.rules` без `ships` -> диалог «Ошибка при загрузке модификации»); перед копированием игру закрывать.

Запуск: прямой `Start-Process Cosmoteer.exe --rootsavepath ... --no-audio` из elevated-шелла выходит с кодом 0 и не пишет лог (SteamAPI `RestartAppIfNecessary`); рабочий путь - `steam://run/799600//--rootsavepath%20...%20--rootcachepath%20...%20--no-audio`, в Steam появляется диалог «Запустить игру с пользовательскими параметрами» -> «Продолжить» (клик 1066,666).

## 1. Загрузка старого сейва (007c-эпоха, Auto-Save 02:43)

- Первая попытка с новой валидацией: `STATE load error: InvalidDataException: Invalid state: strategy ship 101518 stateBytesVersion set without stateBytes; ... 101519, 101520, 101521, 101523` - **блокер найден в игре**: материализованные/прореженные записи в старых сейвах законно имеют `StateBytesVersion=2` при `StateBytes=null`. Исправлено: `GlobalWarState.ValidateStrategy` проверяет пару version/bytes только при непустых bytes; `StrategyRuntime.ClearBytes`/`NormalizeLiveRecord`/материализация/адопция сбрасывают версию в 0.
- После исправления сейв загрузился: `STRAT adopt tagged=105 stale=0`, `STRAT materialize record=F197 ships=1 restored=0 player=200 ms=21.5`, `RADAR init observer=player:0 best=ship:126EE4F3 name="Enforcer" blocks=2 range=45km mode=Cone entities=598`, `MODE START loaded=True mode=Main ...`, ошибок нет.

## 2. Пассивный радар (требование 12:20)

- Клик по кнопке панели «Активен»: лог `RADAR passive ship=ship:126EE4F3 on=1`; панель: кнопка «Радар выкл», луч развёртки исчез, круг заметно бледнее (`D:\Temp\p1_panel_passive.png`).
- При отдалении камеры (пассив): в оверлее виден только бледный сектор FOV, вращающегося луча нет (`D:\Temp\p2_overlay_passive.png`).
- Активный режим (клик ещё раз, `RADAR passive ... on=0`): в панели и оверлее снова один луч развёртки, сектор ярче (`D:\Temp\p3_overlay_active.png`). Контакты/СПО/подписи не менялись.

## 3. Карта войны

- Открыта кнопкой на верхней панели: `WORLD map opened radius=425000`, `WORLD map camera fit radius=425000 w=1164 h=794` (`D:\Temp\m2_map.png`).
- Выбор тела: `WORLD map select kind=Body id=23 q=-2 r=-2 visibility=Hidden ...`; снятие выбором сектора: `WORLD map select kind=Sector id=0 q=-1 r=4 visibility=Explored ...`; ни одного `WORLD map slow` на selection/clear (пересобираются только метки, мир не пересобирается).
- ПКМ-заказ: `WORLD map order ships=1 target=Free x=-36398 y=-101700 allow=true pathMs=46.5 avoided=false nodes=21`, `WORLD map slow phase=order ms=48.6 batches=11 labels=13` (внутри - pathfinder игры 46.5 мс, один раз на заказ); на карте маркер цели, линия маршрута от Enforcer и подпись «Цель 168.4 км» (`D:\Temp\m3_order.png`).
- Первый кадр открытия: `WORLD map slow phase=dynamic ms=111.5 batches=11 labels=13` (разово, dynamic-слой).

## 4. Сохранение и загрузка

- «Сохранить игру» из Esc-меню: файл `пц007в.savedgame` 1 839 146 Б; `STRAT cache bytes=1715283 ms=16.51`.
- Загрузка сохранения: `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1715283 ms=6.68`, `MODE START loaded=True mode=Main ...`, `RADAR init ... entities=598`; ошибок `Exception`/`ERROR`/`STRAT ... error`/`RADAR ... error`/`BLOCKER` в логе за 13:16-13:24 нет.
- `STRAT roundtrip ok` в этом прогоне не наблюдался: единственная материализованная запись `F197` шла из чертежа (`restored=0`), записей с `StateBytes`, требовавших восстановления, рядом не оказалось.

## 5. Тик радара

- `RADAR tick ms avg=1.905 p99=16.215 max=18.646 n=300 contacts=6 rwr=4 entities=598` (живой сейв, 32 с игры). В 007c с 4 тестовыми Enforcer было avg=2.429 p99=21.458. Цель avg<=0.5 / p99<=2 мс не достигнута (как в 007b/007c).

## 6. Смоук финальной сборки 272/272 (13:42-13:44, после раунда 2 ревью)

- `scripts\prepare-test-profile.ps1` пересобран при закрытой игре (первый запуск после правок раунда 2 упал на загрузке `Unable to find final target '<ships/super_engine/super_engine.rules>/Part'`: профиль был повреждён, потому что `prepare-test-profile.ps1` запускался при работающей игре и не смог перезаписать занятые DLL).
- Запуск финальной сборки: `BOOT ok: all required patches applied`, `PATCHES applied=18 failed=0`; загрузка сейва: `STRAT adopt tagged=106 stale=0`, `STRAT cache bytes=1715283 ms=14.94`, `MODE START loaded=True mode=Main ...`, `RADAR init observer=player:0 best=ship:126EE4F3 name="Enforcer" blocks=2 range=45km mode=Cone entities=598`; ошибок `STATE load error`/`Exception`/`ERROR`/`failed` в логе за 13:42-13:44 нет.

## Не проверено в игре

- Observer-сейв и новая игра Observer: `money=0` в `MODE START ... profile=... money=0` (в `.test-run` нет Observer-сейва; только код/ревью `ForceObserverEconomy` в `FinishInitNewGame` и `OnGameStarting`).
- Живая дистанция подписи/карточки оверлея (`LiveContactRange`) и клик по offscreen-шеврону: код/ревью, без отдельного скриншота.
- `STRAT adopt` с дублями/битыми связками, demat-backoff, частичная материализация: только Core-тесты/ревью.
- 1280x720 Dpi100/150 и EN, QuickSave/Load (F5 в игре не сработал, сохранял через меню), туман/шторм, MP, 300k/600k.
