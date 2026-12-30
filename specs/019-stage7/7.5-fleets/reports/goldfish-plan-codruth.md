# Goldfish плана 7.5: правда о коде (hy4-flash, проход 1)

- major | шаг 7 / `tests/GlobalWar.Tests/Iteration015Tests.cs:368-375` | тест требует `PairKeyFor(Station,7,Fleet,1)` -> исключение и `TryParsePairKey("S7:F1")==false`; план делал `S` валидным | включить `Iteration015Tests` в шаг 7 и обновить ассерты.
- minor | шаг 4 | `GameApp.Rules.ShipAIs["Normal"]` не компилируется (`ID<ShipAIRules>` не из строки) | `new ID<ShipAIRules>("Normal")` / `TryGetValue`.
- minor | шаг 4 | `Ship.AI` setter не вызывает `Dispose()` старого AI | явно `oldAi?.Dispose()`.

API декомпила и репозитория сверены; новых Harmony-патчей не требуется.
