# Goldfish план 017, раунд 2 - полнота

Модель: `opencode-go/hy4-flash`, свежий `reviewer`, read-only. План: раунд 2 после первого прохода.

- major | `plan.md:48-49` (Ш2) | `speedFactor` вычисляется, но `vel`/`SpeedMetersPerSecond` брали точную скорость: шум скорости ±25% и `SnapshotSpeedError` исчезают | фильтровать к `measVel = target.Velocity * speedFactor` и сохранять `SnapshotSpeedError` (внесено).
- major | `plan.md:56` (Ш5) | `active` первым критерием пина: `Shift+O` перекидывает пин на активный корабль (повтор R09) | приоритет текущему пину среди выбранных, `active` убран из критериев пина (внесено).
- major | `plan.md:67` (Ш6) | кнопка «Захват» не исключала `IsAbstract`/`Wreck`: дальние Fleet/Convoy получали кнопку, которую `TryTogglePlayerLock` отвергнет | `RadarView.CanLock(c)` с `!IsAbstract && Kind != Wreck` (внесено).
- minor | `GlobalWarSettingsGui.cs:205-217` | нет `SettingsRadarLockHotkeyInvalidFmt` и удаления английской ошибки | ключ ru/en + `errors.RemoveAll(...)` (внесено).
- minor | `plan.md:25` (Ш1) | `ResetClassificationAndSnapshot` не обнуляет `SnapshotBearingErrorDeg`/`SnapshotRangeErrorMeters`/`SnapshotSpeedError` | добавлено.
- minor | `plan.md:29` | «контакты от станций/вышек» расходятся с кодом (`IsObserverOwn=false`) | формулировка исправлена: только другие свои корабли, станции/вышки - этап 7+.

Все major и minor внесены в план.
