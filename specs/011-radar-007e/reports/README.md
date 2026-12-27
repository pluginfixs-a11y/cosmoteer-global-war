# iceman-багхант 007e (27.12.2026 14:15-14:22)

Два агента на `opencode-go/iceman-contributor-free` запущены по просьбе владельца (14:15). Роль read-only, поэтому файлы они не писали - ответы перенесены основной сессией дословно (с сокращением форматирования).

## iceman-radar-gui.md

Топ находки (факты):
- [noise/accuracy] `RadarSystem.Snapshot` (`RadarSystem.cs:357-411`) applies bearing/range/speed noise on every beam crossing (6s) with no distance gate and no stationary case: `bearingErr/rangeFactor/speedFactor` always from `Noise01` (`367-376`), speed gets `+ (n3*2-1)*5f` even when `trueSpeed==0` (`373`), noisy world point stored each snapshot (`379-403`) while dead-reckon velocity is true target velocity (`400-401`) => stationary target (station/tower/stopped ship, vel 0) jumps to a new noisy point every 6s; `RadarView.ContactWorldPosition` blends to it (`RadarView.cs:48-73`). 0.5 km has no special zero-error rule.
- [close-zoom dots vs sweep] `RadarGui.DrawOverlay` returns fully when `fade<=0.001f` (`RadarGui.cs:804-807`), so contacts/FOV/RWR-overlay vanish at close zoom; hit-test also returns on fade gate (`268-271`). Sweep is drawn only in `DrawFov` (`998-1028`) gated by `radarActive` (`1015-1018`), not by zoom. Contact alpha is multiplied by fade (`874`), coupling dot visibility to zoom. Minimap RWR is drawn before fade return (`796-798`) so it stays.
- [RWR transparency] `RadarTuning.RwrMinAlpha` default 0.75 and validated `[0.75,1]` (`RadarTuning.cs:70,127`); `DrawRwrAround` clamps `minAlpha` to 0.75-1 (`RadarGui.cs:1127`) and draws at `minAlpha*blink*fade` (`1138-1143`). Minimap call passes fade=1f (`1117`).
- [labels speed prefix/<10] Overlay labels always build `speedLine.Replace("{0}", FormatSpeed(...))` (`RadarGui.cs:868,955-963`) using `GlobalWar/Radar/SpeedLine` (`mod/strings/ru.rules:206`, `en.rules:206` = "скорость: {0}"/"speed: {0}"); no <10 m/s hide. Card always adds Speed row (`RadarGui.cs:1258`). `RadarView.FormatSpeed` has no threshold (`RadarView.cs:84-88`).
- [hide <0.75km] No own-ship distance filter in `FillVisibleContacts` (`RadarGui.cs:368-374`), panel draw (`505-551`), overlay draw/hit-test (`823-831,287-306`), or `TryGetContactPos` (`1192-1230`).
- [RWR arc radius by emitter distance] `DrawRwrAround` uses fixed `radius = radiusOverride>0 ? radiusOverride : 78f` for all bursts and draws arcs at `radius`/`radius+6f` (`RadarGui.cs:1123-1144`); burst has bearing/state only, no range field used.
- [other weak spots] `CameraToOwnShipDistance` returns 0 on exception (`RadarGui.cs:1457-1473`) => overlay treated as "centered on own ship" and may hide; `UpdateFarRecords` zeroes velocity on paused/zero-dt sample (`RadarRuntime.cs:906-915`); static/stationary noise also affects panel distance labels (`RadarGui.cs:529-549` uses snapshot range).

## iceman-radar-core.md

Топ находки (факты):
1. `RadarSystem.Snapshot` (L358-404): шум = `BearingErrorDegrees/clarity` и `RangeErrorFraction/SpeedErrorFraction/clarity` без фактора дистанции; + плоский `±5 m/s` (L373, L376). Каждое пересечение луча (раз ~6 с) перезаписывает `SnapshotWorldX/Y` шумной точкой (L380-403), blend 0.8 с (L67-71 в `RadarView.ContactWorldPosition`) уводит маркер => стационар/близкая цель «плавает». DR использует истинную `target.Velocity` (L400-401), так что дрейф не от скорости, а от ре-ролла снимка.
2. Формула фикса (Core): ввести `distFactor = smoothstep(0, 500m, trueRange)` (или clamp `(d-500)/(full-500)`), умножать на него bearing/range/скоростной шум и плоские ±5; при `trueSpeed < 1 m/s` (или очень малом) не ре-роллить позицию/обнулять speed noise, фиксировать velocity=0 — тогда 0.5 км = 0 ошибка и статика стоит.
3. RWR модель: `RadarRwrBurst` (RadarTypes.cs L124-129) хранит только SourceKey/Bearing/State/Progress — дистанции нет, поэтому GUI не может «отодвигать дугу» по дальности. `UpdateRwr` знает `dist` (RadarSystem.cs L527) но не сохраняет. `TrackProgress` растёт без потолка при облучении (L539), Progress в бурсте может быть >1 (L574).
4. Пробелы/риски: нет фильтра «скрыть контакт <0.75 км» (IsVisibleOnPanel L20-23 только Detected/Revealed/!IsAlly); speed всегда форматируется/рисуется (RadarView.FormatSpeed L84-88; GUI рисует speed line без порога). Нет тестов на close-range-zero-error, stationary-no-drift, RWR distance field. `NoisePhase` (RadarTypes.cs L101) — мёртвое поле.
5. Отчёт (целевой путь запроса): `specs\011-radar-007e\reports\iceman-radar-core.md` (не создан из-за read-only).

## Что взято в план

- Оба отчёта подтверждают §2.1-2.5 плана (шум без дистанции/стационарной цели, fade-гейты оверлея и луча, RwrMinAlpha/фикс радиус, префикс «скорость:» и порог 10 м/с, фильтр 0.75 км, `RadarRwrBurst` без дистанции).
- Из «прочего» в план/реализацию: потолок `TrackProgress` и clamp `Progress` бурста в [0,1] (1-2 строки), `NoisePhase` удалить (мёртвое поле), проверить `UpdateFarRecords` при паузе (dt=0).
- `CameraToOwnShipDistance` fallback 0 больше не критичен: контакты в оверлее перестают зависеть от fade; RWR оверлея по-прежнему по OverlayFade (при близком зуме на своём корабле скрыт), RWR-миникарта рисуется всегда отдельно.
