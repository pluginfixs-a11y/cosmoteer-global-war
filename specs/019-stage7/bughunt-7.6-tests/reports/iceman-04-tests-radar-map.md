# Bughunt 7.6 — tests radar/map (iceman-04)

Scope: `tests/GlobalWar.Tests/RadarTests.cs`, `Radar017Tests.cs`, `MapHitTestTests.cs`, `MapSelectionInfoTests.cs`, `MapViewTests.cs`, `MapOrderTests.cs`, `MapLabelLayoutTests.cs`.
Source checked: `src/GlobalWar.Core/Radar/{RadarSystem,RadarGeometry,RadarView,RadarTuning,RadarTypes}.cs`, `src/GlobalWar.Core/World/{MapOrder,MapLabelLayout,MapHitTest,MapSelectionInfo,MapDescription,MapCamera}.cs`.

## Findings

- [major] 04-1 `tests/GlobalWar.Tests/RadarTests.cs:159` — `Environment_NebulaCapsAtEitherObserverOrTarget` заявляет «cap at either observer or target», но проверяет только target-in-nebula.
  Что не так -> что пропустит: предикат тумана задан как `p => p.X > 7000f` (наблюдатель в (0,0) вне тумана, цели внутри), кейса «наблюдатель в тумане, цель снаружи» нет. Регрессия, где кап не применяется по стороне наблюдателя, пройдёт тест.
  Минимальный фикс: добавить второй прогон/сценарий с `inNebula: p => MathF.Abs(p.X) < 1000f` (observer в тумане) и целью вне тумана; ожидать тот же 5km cap.
  Проверка: код (`RadarSystem.cs:378-415,608-703` использует `sourceInNebula || nebula[i]` и `bestInNebula`).

- [minor] 04-2 `tests/GlobalWar.Tests/MapSelectionInfoTests.cs:184` — `Point_HasNoLegacyRadarSentence` дублирует инвариант из `Point_Visible_MatchesModelWithoutOldRadarSentence`.
  Что не так -> что пропустит: `Point_Visible_MatchesModelWithoutOldRadarSentence` (line 139-157) уже утверждает `Description.SecondKey == ""` (line 155). Новый тест отличается только видом точки (Deposit vs RadarTower), но `SecondKey` не зависит от вида; отдельной ветки не покрывает.
  Минимальный фикс: удалить тест или слить в существующий параметризованный кейс по видам точек, если реально нужна матрица видов.
  Проверка: код/чтение (`MapSelectionInfo.BuildPointInfo`/`MapDescriptions` не ветвят SecondKey по Kind).

- [nit] 04-3 `tests/GlobalWar.Tests/RadarTests.cs:125-134` — избыточные слабые ассерты в `SignalStrength_SmallShip_AndHugeConvoy_MatchOwnerExamples`.
  Что не так -> что пропустит: `>= 20_000f` (line 126) тавтологичен после точного `== 45_000f * 0.57f` (line 125) на том же выражении. `>= 50_000f` (line 134) слабее фактического 50400, но точного assert на самом `DetectionRange` там нет (проверены только компоненты 131-133) — помечено WEAK reviewer'ом.
  Минимальный фикс: убрать line 126; line 134 заменить на точный `Assert.Equal(31_500f * 1.6f, RadarGeometry.DetectionRange(sphere2, huge, sp, false, t), 1)`.
  Проверка: код/арифметика (`RadarGeometry.DetectionRange` + `RadarTuning` defaults); reviewer: WEAK (вторая часть).

- [nit] 04-4 `tests/GlobalWar.Tests/RadarTests.cs:882-890` — `View_BeamCrossed_HandlesWrap` смешивает две разные ответственности.
  Что не так -> что пропустит: имя про wrap BeamCrossed, но строки 888-889 проверяют `SweepDegreesAt` (позитивные значения). Смешение скрывает отсутствие отдельного позитивного теста SweepDegreesAt и затрудняет локализацию падения.
  Минимальный фикс: вынести 2 ассерта SweepDegreesAt в отдельный тест `SweepDegreesAt_MapsTimeToDegrees` (или аналог).
  Проверка: код/чтение.

- [nit] 04-5 `tests/GlobalWar.Tests/RadarTests.cs:593-618` — `Step_ZeroDt_DoesNotAdvanceOrCreateContacts` содержит неотносящийся ассерт.
  Что не так -> что пропустит: line 606 проверяет `RadarSystem.SweepDegreesAt(0.0, sys.Tuning) == 0f` — это статическое свойство SweepDegreesAt, не поведение Step/zero-dt. Не ломает тест, но размывает намерение.
  Минимальный фикс: убрать line 606 или перенести в тест SweepDegreesAt.
  Проверка: код/чтение.

## Reviewer
- Вложенный `reviewer` (`opencode-go/iceman-contributor-free`, ses_d348aee91ffedY4rtJe02b1PnC) сверил находки с исходником: 04-1 CONFIRMED, 04-2 CONFIRMED, 04-3 WEAK (вторая часть: нет exact assert на том же DetectionRange), 04-4 CONFIRMED. Расхождение по 04-3 отражено в тексте находки.

## Итог
Major: 1, Minor: 1, Nit: 3, Quickwin: 0. Пустых/всегда-истинных тестов без проверяемого SUT не найдено; слабые места в основном дубли/смешение ответственности.
