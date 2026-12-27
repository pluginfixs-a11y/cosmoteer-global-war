# 011 (007e): аудит и итог итерации (27.12.2026)

## Основание

- Отзыв владельца 27.12.2026 14:15:44 (дословно - `requirements.md`): стационарная цель стоит; на 0.5 км нет помех; близкий зум - точки врагов остаются, движущаяся линия убирается; СПО прозрачнее; быстрая инфа без «скорость:», только значения, < 10 м/с не писать; контакты ближе 0.75 км скрывать; СПО дальше от корабля для дальнего источника без точных дистанций; запустить пару iceman-багхантеров.
- Указание 14:16/14:35: Goldfish («рыбки») - `opencode-go/hy4-flash` (в каталоге «Hy4.1 flash»), ревью кода - `opencode-go/deepseek-v4.1-flash`, iceman - `opencode-go/iceman-contributor-free`; `beam-contributor` в кд не использовать.

## Исследование

- iceman 1 (radar GUI) и iceman 2 (radar Core): отчёты перенесены в `reports/README.md`; подтвердили шум без дистанции и +5 м/с, ре-ролл стационарного снимка, fade-гейты оверлея/луча, `RwrMinAlpha` 0.75, `SpeedLine`, отсутствие фильтра 0.75 км, фиксированный радиус RWR, потолок `TrackProgress`, мёртвое `NoisePhase`.
- iceman 3 («СПО от мёртвых/несуществующих врагов»): `reports/iceman-rwr-dead-enemies.md`; подтверждено, что мёртвый/исчезнувший источник RWR не даёт; взяты правки: потолок `TrackProgress`, пропуск пустых `Fleet`/`Convoy`, подавление far-записи при живой ship-сущности с тем же `RecordKey`; `station:`/`point:`/wreck - дизайн, не менялись.
- Goldfish раунд 1 (3 линзы на `opencode-go/deepseek-v4.1-flash`, до уточнения модели): найдены major - скачок стационарного снимка через старый Prev-путь, нормировка радиуса СПО на `BestRangeMeters` (у кабины 5 км всё в 1), заглушка §3.7; minor - BearingOnly в фильтре, RWR у корабля vs fade, миникарта/дуга, NaN `FovFade`, миграция `ConfigVersion`, `bad9`, `SimHarness --quick` vs 50 ч. Все внесены в план.
- Goldfish раунд 2 (2 линзы на `opencode-go/hy4-flash`): blocker нет; major только по уже поправленной §3.7 и формулировке `SimHarness`; minor/nit - `Prev* = (frozen, 0, 0, time)` (без отката в 0.8 с), первый стационарный снимок с шумом и честными ошибками, `RwrArcFullRangeMeters = 60 км`, `r2 = min(radius, ...)` на миникарте, `FovFade` NaN/Inf, `TickInput` без `fade`, `frac <= 0.75` удалить целиком, `ConfigVersion` в `LoadOrCreate`/`Save`/`Clone`/`ValidateAll`, обновить `Tech_Radar.md:19`. Учтены.
- Код-ревью `reviewer` на `opencode-go/deepseek-v4.1-flash` - см. «Ревью кода» ниже.

## Реализация (файлы)

- `src/GlobalWar.Core/Radar/RadarTuning.cs` - `CloseRangeNoiseFreeMeters=2000`, `FullNoiseRangeMeters=12000`, `StationarySpeedThresholdMps=1`, `RwrMinAlpha=0.45` + диапазон `[0.2, 1]` (`IsFinite`), `RwrArcFullRangeMeters=60000`, `RwrMergeRangeMeters=2000`, `HideContactRangeMeters=750`, `SpeedLabelMinMps=10`, валидация.
- `src/GlobalWar.Core/Radar/RadarTypes.cs` - `RadarRwrBurst.SourceRangeMeters`; удалено `RadarContact.NoisePhase`.
- `src/GlobalWar.Core/Radar/RadarSystem.cs` - `Snapshot`: smoothstep-шум по дистанции, без ±5 м/с, стационарная ветка (заморозка `frozen = SnapshotWorld + SnapshotVelocity * clamp(age, 0, 6)`, `Prev=(frozen,0,0,time)`, `SnapshotVelocity=target.Velocity`, `Bearing/Range` от `frozen`, ошибки 0), `SyncSnapshotLabels`; `UpdateRwr`: потолок `TrackProgress`, `Progress` в `[0,1]`, `SourceRangeMeters=dist`, слияние бурстов по `RwrMergeRangeMeters`.
- `src/GlobalWar.Core/Radar/RadarView.cs` - `FovFade` (NaN/Inf/0 -> 0, знаменатель >= 1), `RwrArcFactor` (0.35..1, NaN/0 -> 0.35), `IsHiddenNearContact`, `ShowSpeedLabel`.
- `src/CosmoteerGlobalWar/Radar/RadarGui.cs` - `FillVisibleContacts(observer, list, ownWorld, tuning, time)` с фильтром < 0.75 км (по мировой точке, `d2 <= 1e-4` -> 0, BearingOnly без снимка не скрывается); `DrawOverlay` без раннего выхода `fade`, контакты/подписи/карточка без множителя `fade`, FOV/луч по `fovFade > 0.01`, RWR в оверлее по `fade`, подписи без `SpeedLine` и без строки скорости < 10 м/с (`labelH` 1 или 2 строки); `TickInput` без fade-гейтов; `DrawRwrAround(gfx, center, observer, tuning, time, float fade, float radiusOverride, float bearingOffsetDeg)`: `minAlpha` `[0.2,1]`, `scale = 0.35 + 0.53 * clamp((factor - 0.35) / 0.65, 0, 1)`, `r = max(min(3, radius), radius * scale)`, вторая дуга `r2 = min(radius, r + max(2, radius * 0.12))` (всегда внутри радиуса), `!(alpha > 0.01f)`; вызовы: оверлей `(time, fade, 0f, 0f)`, миникарта `(time, 1f, radius, -rotation)`.
- `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs` - `UpdateFarRecords` пропускает пустые `Fleet`/`Convoy`; far-записи добавляются после цикла кораблей и пропускаются, если живая ship-сущность имеет тот же `RecordKey` (`_liveRecordKeys`, чистится в `Reset`/на тике).
- `src/CosmoteerGlobalWar/BoostConfig.cs` - `GlobalWarConfig.ConfigVersion` (дефолт 0), `CurrentConfigVersion = 1`; `Load` при версии 0: 0.75 -> 0.45, `[0, 0.2)` -> 0.2, версия 1 в память; старый безусловный кламп удалён; `Save`/`LoadOrCreate` пишут 1; `ValidateAll` - версия в `[0, 1]`.
- `mod/strings/ru.rules`, `en.rules` - `SpeedLine` удалён (189/189 ключей).
- `tests/GlobalWar.Tests/RadarTests.cs`, `GlobalWarConfigTests.cs` - +7 тестов и обновлённый `Tuning_DefaultsValid_InvalidRejected` (279/279).

## Сборка и проверки

- `scripts\build.ps1`: 283/283 тестов (после ревью и отскока развёртки; до них было 279/279), `PATCHES applied=18 failed=0`, без временных хуков.
- `SimHarness --quick --determinism`: `DETERMINISM ok hash1=320a3045e3d3ea4d`.
- `SimHarness --hours 50 --seed 123456789 --radius 425000 --determinism`: `events=798`, `stateHash=387e7873a8049023`, `DETERMINISM ok hash1=387e7873a8049023 hash2=387e7873a8049023` (совпал с 007d - Core-радар на стратегию не влияет).
- Игра `.test-run`: `specs/011-radar-007e/game-evidence.md`; `PATCHES applied=18 failed=0`, `BOOT ok`, ошибок нет; профиль владельца обновлён `install-mod.ps1`, хэши DLL совпадают.

## Найдено и исправлено в ходе проверки

- При переходе сигнатуры `DrawRwrAround` вызов миникарты остался в старом порядке аргументов (`radius, 1f` вместо `1f, radius`) - дуги на миникарте рисовались радиусом 1 px. Найдено самопроверкой по диффу, исправлено, пересобрано, перепроверено в игре (`D:\Temp\m2_minimap.png`, `m2_ship.png`).

## Требование 15:04:28: развёртка конуса от стенок

- Владелец: «при работе конуса линия должна отбиваться от стенок - идти влево, вправо, лево, право.. как радары у истребителей».
- `RadarSystem`: `SweepPhaseDegrees`/`SweepOffsetDegrees` (треугольная волна -half..+half, 60°/с: конус 1.5 с до стенки / цикл 3 с, полусфера 3 с / 6 с), `SweepDegreesFor` (сектор - `heading + offset`, сфера - 360° как раньше), `SectorBeamCrossed` (пересечение с учётом отскока в шаге); `Step` для Cone/Hemisphere использует `SectorBeamCrossed` (снимки обновляются на каждом проходе, ~1.5-3 с). `RadarGui.DrawFov` и `DrawPanel` рисуют луч/палку по `SweepOffsetDegrees` для секторных режимов (сфера - по кругу).
- Тесты: `Sweep_ConeAndHemisphereBounceBetweenWalls_SphereRotates`, `Step_ConeBounce_RefreshesSnapshotsTwicePerCycle`; обновлены `Step_TimeRewind_DoesNotRevealOrAdvance` (Sphere) и `Contact_BearingToTracked_ScalesWithClarity_RevealsAfterBeam` (пересечение 2.25 с).
- Игра (`D:\Temp\bounce_00..11.png`): панельная палка развёртки в конусе качается от стенки к стенке в пределах ±45° от носа (измеренные смещения по кадрам: +10, -23, -38, -7, +24, +41, +8, -21, -38, -7, +24, +37°; цикл ~3 с).

## Ревью кода (`opencode-go/deepseek-v4.1-flash`, read-only)

Blocker нет; 1 major, 2 minor, 3 nit:
- major (починено): стационарная ветка `Snapshot` замораживала точку с дальней помехой навсегда, даже когда свой корабль подошёл на 0.5 км (`noiseScale=0`). Фикс: `if (stationary && c.HasSnapshotPosition && noiseScale > 0f)` - на близкой дистанции падает в точную ветку (нулевые ошибки, точная мировая точка, плавный blend через Prev). Тест `Snapshot_StationaryTarget_ApproachedToCloseRange_BecomesExact` (дальний первый снимок с шумом -> 20 с заморозки -> подход на 0.5 км -> точно 15000/500 м, ошибки 0).
- minor #3 (починено): на миникарте две дуги СПО схлопывались в одну при `r == radius`, на оверлее `r2` выходил за радиус. Фикс: фактор 0.35..1 отображается в 0.35..0.88 базового радиуса, `r2 = min(radius, r + max(2, radius*0.12))`.
- nit #5 (починено): `BuildRecordInfo` получил null-guard `Ships == null`, мёртвые тернарники `Ships.Count > 0` в `UpdateFarRecords` убраны (после guard по `Count == 0`).
- minor #2 (отложено осознанно): СПО вокруг корабля в оверлее скрыто при близком зуме на своём корабле (`OverlayFade=0`) - это ответ владельца 26.12 23:50 «рядом с кораблём его быть не должно»; точки контактов при этом видны, СПО на миникарте рисуется всегда.
- nit #4 (принято): порог 10 м/с применяется к показанной (зашумлённой) скорости - строка соответствует значению в карточке; мигание возможно на границе из-за шума модели.
- nit #6 (принято): миграция `ConfigVersion` в `Load` только в памяти, на диск версия 1 пишется при следующем `Save`/`LoadOrCreate`; при каждом запуске легаси-файла миграция детерминирована.
- Доп. тесты по ревью: `Snapshot_MidRange_NoiseScaledBySmoothstep` (7 км - половина шума), `ConfigVersion_MigratesLegacyRwrMinAlpha_Once` (нет секции Radar -> 0.45/версия 1; легаси `> 1` отклоняется).
- Goldfish drift-check (`opencode-go/hy4-flash`, 665fc85..03ba969): функционального дрейфа нет; 2 minor и 2 nit по формулировкам доков (формула радиуса дуг, RWR оверлея vs fade, гейт подписей, дефолт Radar без секции) - исправлены в доках. После ревью: 283/283 тестов, `PATCHES applied=18 failed=0`, `SimHarness --quick --determinism` ok (`stateHash=320a3045e3d3ea4d`); финальная сборка установлена в профиль владельца (хэши DLL совпадают), смоук в `.test-run` (15:11-15:14, загрузка сейва, ошибок нет) + отскок развёртки проверен.

## Отложено (007f+)

- Лок игрока в UI/оружии, свои станции как контакты, ложные контакты, звуки/настройки Radar, ИИ/автобой по радарам, кооп, частичная материализация Large, реальный бой, Observer money в игре, `STRAT roundtrip` в живом сейве (в этом прогоне наблюдался), 1280x720/EN, MP, 300k/600k.
- Помехи по скорости/пеленгу как отдельные подсказки в UI, шум по типам целей, `UpdateFarRecords` при паузе, `CameraToOwnShipDistance` fallback 0 (не критичны после 007e).
- Не проверено в игре: контакт < 0.75 км вплотную, стационарный контакт на 0.5-1.5 км, остановка движущейся цели, разница радиусов дуг для 25/26/28 км (Core-тесты + код).
