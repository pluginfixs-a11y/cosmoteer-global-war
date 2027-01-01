# 8.8: отчёты ворот (Goldfish, reviewer)

| файл | роль | итог | что сделано |
|---|---|---|---|
| `goldfish-plan.md` | Goldfish плана 8.8 (r1) | 1 major, 3 minor | учтено в `plan.md` / `game-evidence.md` |
| `goldfish-plan-r2.md` | Goldfish плана 8.8 (r2) | 0 blocker/major, 2 minor | учтено |
| `bughunt-stage8/reports/INDEX.md` | волна 8 багхант-отчётов (iceman x5, beam x3) | 0 blocker, 8 major (1 ложная), 28 minor/quickwin | триаж в `bughunt-stage8/fix-plan.md` |
| `bughunt-stage8/reports/goldfish-fix-plan.md` | Goldfish плана фиксов до кода | 2 major, 2 minor | учтено: F2 no-op `ResetStates`, F10 консервация `WrecksDiscarded`, отложенные `PriceTable.Build` командного слоя, D1 вынесен из списка фиксов |
| `reviewer-fixes.md` | reviewer `hy4-flash` по фиксам P1-P7/F1-F11 | 0 blocker, 0 major, 1 minor | minor починен: guard `NextConvoyOrderId` внутри цикла по фракциям + тест (769/769) |
| `goldfish-drift-fixes.md` | Goldfish drift-check фиксов | 0 blocker, 0 major, 2 minor, 1 nit | nit починен (`grace.Pair ?? ""`, буквальная эквивалентность); minor 1 (тест F5) - ветка `taken < requested` в `TryOrderConvoys` недостижима из-за допуска `CoversCost` `1e-4`, F5 проверен ревью и 769 тестами; minor 2 (D1) - строка `fix-plan.md` поправлена, итоговые числа обновлены в доках на финальном шаге |

После minor-фикса reviewer: `build.ps1` зелёный (769/769), 50 ч `gw50h_039` и сценарий 8.8 переповторены, dev-хук удалён, финальный смоук - `../audit.md` §4-5.
