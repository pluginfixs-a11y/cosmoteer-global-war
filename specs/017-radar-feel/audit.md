# Итерация 017 «Радар глазами игрока»: аудит реализации (29.12.2026)

Запрос владельца 29.12.2026 12:10: нереалистичный радар, позиции врагов неверные, линии до врагов только в захвате, неопределённые объекты - некликабельный показ на границе как СПО. Владелец 12:40: «твои рекомендации мне нравятся. начинай делать.»; 12:45: «пусть при Locking линия будет мигать».

Документы: `requirements.md` (требования и уточнение 12:45), `plan.md` (раунд 3; Goldfish плана 2 раунда по 3 линзы: `reports/goldfish-plan-1-*.md`, `goldfish-plan-2-*.md`), `reports/INDEX.md` (багхант: 6 отчётов, R01-R19; ложная находка `BindStrategy` - вызов есть в `GlobalWarModeManager.cs:59,103`, не реализуем).

## Что сделано

- Core (`src/GlobalWar.Core/Radar/`): `RadarTypes.cs` (`IsAbstract`, `SweepDegrees`/`LastStepTime` public get), `RadarTuning.cs` (7 новых полей + валидация), `RadarView.cs` (`DisplayRangeMeters`, `IsEdgeOnly`, `IsClickable`, `CanLock`, `TryGetLock`), `RadarSystem.cs` (снимок только `Tracked`; `BearingOnly` - пеленг+шум, без дальности/скорости/снимка; классификация `Progress >= TrackSeconds + ClassifySeconds`; `ResetClassificationAndSnapshot` при деградации; шум `m/relief/клампы`; сходимость `alpha`; ближняя зона/заморозка без фильтра; первый снимок в момент перехода в `Tracked`, без двойного снимка на шаге с пересечением луча; NaN-время/скорость цели не портят снимок и фильтр; миграция снимка на корабль только для `Tracked`, `BearingOnly`-миграция без снимка; кламп локов; `IsAbstract` не лочится).
- Мод: `RadarRuntime.cs` (пин наблюдателя по `SelectedShips`, сброс при смене, `ToggleLock`/хоткей `Y`, лог `RADAR lock ... action=locking|locked|released|rejected`, `UpdateLockLog`, `ApplyConfigIfChanged` + `ResetStepState`, far heading/velocity, снятие выбора с не-кликабельного), `RadarGui.cs` (дуга 10° на границе вместо точки для `BearingOnly`, в оверлее для Cone/Hemisphere зажата в сектор, дуга не вне экрана; `Tracked` - точка/клик/карточка, `Tracked !Classified` - белая без кнопки захвата; линия/кольцо только при локе, `Locking` мигает 2 Гц, `Locked` сплошная, кнопка `LockAction`/`UnlockAction` (высота 20, ширина по тексту, только при активном радаре с блоками) в карточке, лимит строк 6, луч/сектор гладко по времени в той же системе курса, что контакты, `DisplayRangeMeters` для круга/сектора/подписей/fallback), `BoostConfig.cs`/`ModEntry.cs`/`GlobalWarSettingsGui.cs` (`Radar.LockHotkey`, дефолт `Y`, валидация, поле настроек, локализованная ошибка), строки ru/en (8 новых ключей в одинаковом порядке).
- Тесты: `Radar017Tests.cs` (21 тест), обновлены `RadarTests.cs` и `Iteration016Tests.cs` (рефлексия `Snapshot` заменена публичным `Step` с NaN/Infinity).

## Гейты

- `pwsh -File scripts\build.ps1`: **442/442 тестов**, `SimHarness smoke ok: --quick --determinism, --stage7-loop --hours 0.1 --determinism`, `Build ready: D:\work\cosmoteer-global-war\build\mod`.
- `SimHarness` 50 ч (`--hours 50 --seed 123456789 --radius 425000 --determinism`, отчёт `D:\Temp\gw_sim_50h_017.json`): `DETERMINISM ok hash1=2741607726d7038b hash2=2741607726d7038b`, `negative=0 nan=0 outside=0 invariants=0`, `battles=459 stationBuilt=60 stationDestroyed=60 stationCaptured=404 sectorCaptures=137 capitulations=1 capitulationTick=54907 winner=0`, avg 0.1146 / p99 0.3625 мс. Хэш совпадает с 016 (`2741607726d7038b`): радар не влияет на стратегический слой.
- Смоук `.test-run` с временным dev-хуком (1 тестовый контакт `dev:e1` в 20 км по носу, хук удалён до финальной сборки; 13:33-13:38, сборка до правок ревью-раунда 2; скриншоты `D:\Temp\gw017_lock_a..f.png`, лог `.test-run`):
  - `Tracked !Classified` (`gw017_lock_a.png`): белое кольцо-точка на оверлее и белая точка на панели с подписью `19 км`; карточка `Неизвестный контакт / Дистанция 19 км / Скорость 0 м/с / Фракция Неизвестно / Статус Сопровождение`, без класса/имени и без кнопки захвата. Лог: `state=BearingOnly revealed=0` → `state=Tracked identity=Unknown range=19.2km revealed=1` (дальность в момент перехода, не 0) → `identity=Enemy range=19km`.
  - Захват `Y` (`gw017_lock_c.png`, `lock_d.png`): `RADAR lock key=dev:e1 action=locking reason=locking`; карточка `Dev1 / Дистанция 19 км / Фракция Враг / Класс Корабль (100) / Захват: Идёт 18%` (затем `35%`), кнопка `Снять захват`; линия от корабля к цели тусклая/мигающая (разная яркость на c и d), кольцо прогресса вокруг точки.
  - `Locked` (`gw017_lock_e.png`, лог `RADAR lock key=dev:e1 action=locked reason=progress` через ~7 с после захвата): линия сплошная яркая, кольцо захвата полное, карточка `Захват: Захвачен`.
  - Снятие (`gw017_lock_f.png`, лог `RADAR lock key=dev:e1 action=released reason=released`): линии нет, кольца нет, строка захвата исчезла, кнопка `Взять в захват`. Ошибок `Exception/ERROR/ error/FAIL` в сессии - 0.
- Чистый финальный смоук без хука на итоговой сборке (14:06-14:09, `.test-run`, скриншоты не снимались): `PATCHES applied=18 failed=0`, `BOOT ok`, `MODE loaded schemaVersion=4`, `WORLD loaded ships=113 sectors=151`, `RADAR gui installed panel=(-184,-366,174,174) overlay=fill`, `RADAR init observer=player:0 best=ship:126EE4F3 name="Enforcer" blocks=2 range=45km mode=Cone entities=598`, `RADAR tick ms avg=34.1 ... n=1 contacts=0`; ошибок 0, упоминаний `dev:e` - 0. Контакты: 16 строк `Tracked` (`identity=Unknown`, range 27.9 км и др. - первый снимок сразу на переходе), 7 `Enemy`, 2 `Wreck BearingOnly`; 2495 строк сессии, `Exception/ERROR/ error/FAIL` - 0.
- Установка в профиль владельца (игра закрыта, `install-mod.ps1`): бэкап `settings.rules.bak-globalwar-20261229-141002`; `GlobalWar.dll` 338432 Б SHA256 `F32FDBE32D251770AF61F0B75DB464313A4C83FF5CD7CBF27F92BAB09699CFD3`; `A_GlobalWarCore.dll` 259072 Б SHA256 `39C254E7DE489ED558C7450BFBCDFC5BEB9FE6752D63010C76162B38101CD753`; совпадение с `build\mod` - True.

## Что в игре НЕ проверено (ручная приёмка владельца)

- Клик мышью по кнопке `Взять в захват`/`Снять захват` в карточке (захват в смоуке проверен хоткеем `Y`, кнопка видна и её хит-тест в коде; клик не выполнялся).
- Пассив `Shift+O` (скрытие луча/захват в пассиве), смена выбранного корабля (пин наблюдателя) и деградация трека в живом прогоне - покрыты Core-тестами и кодом, в смоуке не воспроизводились.
- 1280x720/EN, кооп/MP, 300k/600k - как в 016, не перепроверялись.

## Вне 017 (осознанно отложено)

- R19: `RwrState.Locked` у врага по таймеру облучения без намерения ИИ и без влияния на точность/наведение - этап 7.
- Станции/вышки как свои источники контактов (сейчас `IsObserverOwn=false`, источников не дают) - этап 7+.
- Runtime/GUI-клей (`RadarRuntime`/`RadarGui`) не входит в xUnit (нет тестового рантайма Halfling): пин наблюдателя, сброс при смене, хит-тест кнопки/дуги, смена курса/луча - проверено смоуком, ревью и чтением кода; чистые хелперы `ShouldResetObserver`/`IsSelectedKeyValid` не выносились.

## Ревью (2 раунда, `reviewer` на `opencode-go/deepseek-v4.1-flash`; свежий ревьюер на раунд 2)

Раунд 1:
- major `RadarSystem.cs` `Snapshot`: NaN/Inf скорости или позиции цели отравляли снимок и `prevEst` навсегда - санитизация `tvx/tvy/tpx/tpy`, проверка конечности предыдущего снимка перед фильтром, фолбэк на измерение; тест `Snapshot_NonFiniteVelocity_DoesNotPoisonLaterSnapshots`.
- minor: двойной снимок на шаге промоушена с пересечением луча - пропуск в ветке пересечения + тест `Step_TrackPromotionSameStepAsCrossing_SingleSnapshot`; миграция `BearingOnly` без снимка - исправлено + тест `Step_Migration_BearingOnly_KeepsNoSnapshot`; кнопка захвата на кабине/в пассиве - `canLockNow` с `BestActive && BestRadarBlocks > 0`; расхождение курса луча и контактов на панели + 10 Гц шаг луча - единый курс и гладкий луч по времени (`SweepDegreesFor`/offset, как в Core); старый раздел 007b в `Tech_Radar.md` помечен историческим.

Раунд 2 (после правок; все находки закрыты, 442/442):
- major: миграция `fleet/convoy -> ship` и ветка `BearingOnly` писали NaN позиции/скорости без санитизации, заморозка/фильтр не проверяли конечность прошлого снимка и `Prev*` мог остаться NaN - санитизация в миграции (фолбэк на прошлый конечный снимок/позицию наблюдателя), заморозка только при конечном прошлом, при загрязнённом прошлом `Prev*=new`, в `BearingOnly` NaN-пеленг не пишется; тест `Step_Migration_NonFiniteTarget_SanitizesSnapshot`.
- minor: `SectorBeamCrossed` пропускал `+Infinity` (`span >= period`) - теперь только конечные времена + тест `SectorBeamCrossed_RejectsNonFiniteTimes`; признак «снимок уже был на этом шаге» - `_snapshotThisStep` вместо сравнения float-времени; оверлейный FOV/луч - от живого курса (`LiveOwnHeadingRadians`), как панель; клик по карточке/кнопке проверяется до кнопок панели; лог освобождения закрыт для снятия блоком/распада/потери цели (`action=released reason=lost`) и смены наблюдателя (`reason=observer`), `Locking -> Locked` после частичного распада логируется снова (`_lockStates`); затухающий неосвещённый контакт не может начать захват (`RadarContact.Illuminated`, `CanLock`, `TryTogglePlayerLock` -> `reason=not_lit`, тест `Step_DecayingContact_NotLockable`); старое `SpeedErrorFraction` учитывается, если `MaxSpeedErrorFraction` дефолтный (`SpeedNoiseFraction`, тест `Snapshot_LegacySpeedErrorFraction_IsHonored`); формулировка про луч в `Tech_Radar.md` исправлена.
- Не проверено в игре после раунда 2: клик мышью по кнопке карточки (проверен хоткей `Y`; `MeasureText`/`Font.Default` в `TickInput` использовались и до 017), повторный визуальный прогон lock-сценария после мелких правок (Core покрыт тестами, финальный чистый смоук без ошибок).

## Goldfish drift-check (2 рыбки, `opencode-go/hy4-flash`; план и закрытые находки)

- Принятые R01-R18 в коде есть, R19 и ложная `BindStrategy` не реализованы; отступления по плану/владельцу: `Tracked && !Classified` кликабелен, при `Locking` линия мигает.
- Исправлено: миграция `BearingOnly` не ставит снимок (см. выше); тест на NaN-ветку `Snapshot` (промоушен с NaN-временем); дуга `BearingOnly` в оверлее для Cone/Hemisphere зажата в сектор; лог `action=locked` (`UpdateLockLog`); кнопка захвата высота 20, ширина по тексту; число тестов в доках.
- Принятое расхождение (в плане и аудите): runtime-тесты `ResetStepState`/смены `BestShipKey` и чистые хелперы подавления дуги/шеврона не выносились, GUI-клей проверяется смоуком; добавлен тест `View_LabelsUseDisplayRange` для порога подписей от `DisplayRangeMeters`.
