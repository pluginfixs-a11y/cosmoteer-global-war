# Bughunt 7.5 prewave: сводка отчётов

База: `6a4b4be`. Модель: `opencode-go/iceman-contributor-free` (бесплатная, только чтение кода; отчёты пишутся в `reports/`). Аудит и приговор по каждой находке: `../audit.md`.

| Отчёт | Область | blocker | major | minor | quickwin | nit |
|---|---|---|---|---|---|---|
| `iceman-01-strategic-ai.md` | `StrategicAI`, приказы, `StrategySim` | 0 | 1 | 3 | 0 | 0 |
| `iceman-02-war-territory.md` | война, территория, капитуляция | 0 | 1 | 1 | 0 | 0 |
| `iceman-03-real-battle-siege.md` | реальный бой/осада станции | 0 | 2 | 1 | 0 | 0 |
| `iceman-04-boost-q113.md` | Q113 разгон, AI-бой | 0 | 3 | 2 | 1 | 0 |
| `iceman-05-save-validation.md` | сейв v4, валидация, миграции | 0 | 1 | 3 | 1 | 0 |
| `iceman-06-world-init.md` | мир, инициализация, якоря | 0 | 3 | 3 | 0 | 0 |
| `iceman-07-map-radar-gui.md` | карта войны и радар GUI | 0 | 1 | 2 | 0 | 0 |
| `iceman-08-radar-core-strings.md` | радар Core, строки, доки | 0 | 0 | 4 | 0 | 0 |

Всего по 8 отчётам: 0 blocker, 12 major, 19 minor, 2 quickwin, 0 nit (36 строк, из них 2 дубля: iceman-01/02 home-станция, iceman-01/03 `ResolveRealBattle`). Итог triage - в `../audit.md`.
