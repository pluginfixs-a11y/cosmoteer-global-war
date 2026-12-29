# Goldfish план 017, раунд 2 - правда о коде

Модель: `opencode-go/hy4-flash`, свежий `reviewer`, read-only. План: раунд 2 после первого прохода.

- major | `plan.md:29` | «контакты от станций 35 км / вышек 50 км» - ложь: `RadarRuntime.cs:631` ставит статике `IsObserverOwn=false`, Core её пропускает (`RadarSystem.cs:385`), `RadarTests.cs:553` фиксирует отсутствие контактов; вне круга - только другие свои корабли | формулировка исправлена (внесено).
- major | `plan.md:54` | `SweepDegrees`/`LastStepTime` `public get, private set` сломает тесты (`RadarTests.cs:607-608` присваивают свойства; `InternalsVisibleTo` не даёт доступ к private set) | заменено на `public get; internal set;` (внесено).
- minor | `plan.md:25,27` | `ClassifyProgress` в тестах не упоминается; убрать из текста | исправлено.
- minor | `plan.md:54` | `EstimateRecordVelocity` использует `dt > 0.001f` | guard заменён на `time > prev.Time && float.IsFinite(time)`, параметр убран (внесено).
- minor | `plan.md:54` | миграция с `Prev* = старый снимок` держит контакт у старого центра 0.8 с (`RadarView.cs:73-76`, u=0 -> ox) | `Prev* = newTarget.Position/Velocity/time`, как при первом снимке (внесено).
- minor | `plan.md:69-70` | не запланирован ключ `GlobalWar/SettingsRadarLockHotkeyInvalidFmt` | добавлен (внесено).
- minor | `plan.md:72` | устарели строки `Tech_Radar.md:19` и `:37`, строка `:36` актуальна | исправлено (внесено).
- minor | `plan.md:89` | не все потребители `BestRangeMeters`: `:949`, `:1323` | добавлены в Ш4/Ш6 (внесено).

Все major и minor внесены в план.
