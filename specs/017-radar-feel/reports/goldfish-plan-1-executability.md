# Goldfish план 017, раунд 1 - исполнимость

Модель: `opencode-go/hy4-flash`, свежий `reviewer`, read-only. План: `specs/017-radar-feel/plan.md` (черновик 1).

## Находки (9 major, 3 minor)

- major | `plan.md:37` (Ш2) + `RadarView.cs:48-78` | фильтр не задаёт измерение для `SnapshotVelocityX/Y`, `prevEst` при первом снимке и смысл `Prev*`; «полярные от оценки (или …)» оставляет выбор | зафиксировать: `meas` = шумная точка, `est = prevEst + alpha*(meas-prevEst)`, `Prev*` = прошлый снимок, скорость тем же `alpha`, полярные из `est`; убрать «или».
- major | `plan.md:32,37` + `RadarTuning.cs:15-17, RadarSystem.cs:631` | `m = clamp(1/clamp(clarity,0.5,1),1,1.3)` насыщается на 1.3 при clarity<0.77 (полусфера и сфера одинаково), `NoiseClarityFloor` мёртв, потолок ±15% ≠ «±10%×множитель» | задать `m` из режима/точности явно, согласовать потолки.
- major | `plan.md:13-25,36,49` + `RadarSystem.cs:493,504,510,770` | тайминги неполны: деградация `<4 с`; классификация на 12 с делает лок доступным с 12 с -> `Locking->Locked` 12->18 с (не 10->16); распад `ClassifyProgress` по старому множителю | привести шкалу 2/4/8/12/12+LockStartDelay/LockSeconds/LockDecay.
- major | `plan.md:40` (Ш5) + `RadarRuntime.cs:814-836` | пин меняется только при гибели, при >1 своих кораблях переключить нельзя; `CycleMode`/`TogglePassive` «правят BestShipKey» при неизменном пине | задать триггер перепина, хоткеи - к закреплённому ключу.
- major | `plan.md:38,42-44` + `RadarGui.cs:578,896,949,1311` | `DisplayRangeMeters` не подключён к `TryGetContactPos`, `displayRange`, `radiusUi`, порогам подписей | перечислить всех потребителей `BestRangeMeters`.
- major | `plan.md:42-43` (Ш6) + `RadarGui.cs:907,911,976-979,1298-1335` | геометрия засечки и offscreen не определены (панель ship-relative vs оверлей world; что если круг вне вида; кликабельны ли offscreen-шевроны) | задать длину/толщину/альфу дуги, offscreen-политику, hit-test только `IsClickable`.
- major | `plan.md:47` (Ш6) + `RadarGui.cs:56,310-320,1340-1429` | кнопка лока нереализуема как написано: в `CardModel` нет rect, `TickInput` на `cardRect` возвращает `false`, `runtime.ToggleLock` не существует | `ButtonRect` в `CardModel`, hit-test до `return false`, `return true` при клике, метод `RadarRuntime.ToggleLock`.
- major | `plan.md:47-48` + `BoostConfig.cs:238-248`, `GlobalWarSettingsGui.cs:75-85,205-217`, `ModEntry.cs:101-107` | плюмбинг `LockHotkey` неполон (валидация, GUI настроек, boot-проверка, локализованные ошибки, строки `Settings*`) | перечислить Tuning, `Validate()`, SettingsGui, ModEntry, `EnsureInputs`/`HandleHotkeys`, ru/en `SettingsRadarLockHotkey*`.
- major | `plan.md:51` (Ш9) | гейты неполны: нет правила закрытия before-code Goldfish, чисел раундов deepseek, места drift-check; смоук не проверяет R09, деградацию, R14, fade/миникарту | дописать последовательность и пункты смоука.
- minor | `plan.md:18,24,42` + `RadarGui.cs:961-987` | «полупрозрачная/мигающая» линия `Locking` без альфы/частоты; не сказано про снятие кольца выбора при деградации | задать константы, очистку selection.
- minor | `plan.md:36,38` + `RadarSystem.cs:562,571` | при деградации не определены `BearingDegrees/RangeMeters`; «RangeMeters не пишутся» ≠ сброс | задать источник пеленга и `RangeMeters=0`.
- minor | `plan.md:44` + `RadarSystem.cs:336,348` | «луч через `SweepDegreesFor`» противоречив: Core хранит `observer.SweepDegrees` | рисовать сохранённый `observer.SweepDegrees`.
- minor | `plan.md:49` (Ш7) | нет тестов на `IsAbstract` в `SyncContactTarget`, `ResetStepState` в `ApplyConfigIfChanged`, offscreen hit-test, деградацию выбранного | добавить сценарии.

## Итог

Все major и minor внесены в план (раунд 2): формулы фильтра, множитель шума, тайминги, пин по `Sim.PlayerInput.SelectedShips`, потребители `DisplayRangeMeters`, геометрия дуги/offscreen, `CardModel.ButtonRect`+`ToggleLock`, плюмбинг хоткея, гейты, тесты.
