# 8.5 (итерация 031): отчёты

| файл | кто / что | статус | итог |
|---|---|---|---|
| `iceman-01-money-reputation.md` | багхант старых швов (`iceman-contributor-free`): репутация/цены Q75/деньги компании 8.1-8.4 | готов | 0 blocker, 3 major (M-01 M-02 M-03), 4 minor (M-04..M-07), 2 nit (M-08 M-09); fix: M-01..M-07 |
| `iceman-02-boost-q118.md` | багхант старых швов (`iceman-contributor-free`): буст 7.1/Q113 и конвои/Q118 | готов | 0 blocker, 6 major (Q118-01..06), 3 minor (Q118-07..09); fix: Q118-01,03,05,06 + план шаг 5 (02); дизайн: 04,07,08,09 |
| `iceman-03-schema-v6.md` | багхант старых швов (`iceman-contributor-free`): схема v6, миграция/валидация/клон/хэш/SimHarness | готов | 0 blocker, 6 major (S1 S3-S8 клон/валидация/mirror), 5 minor (S2 S9-S12), 3 nit (S13 S14); fix по плану |
| `goldfish-plan-r2.md` | Goldfish плана, раунд 2 (`opencode-go/hy4-flash`) | готов | no blocker/major; 1 minor (Build мёртвой станции), 1 nit (отсутствие двух файлов линз) - учтено |
| `goldfish-drift.md` | Goldfish drift-check после кода (`opencode-go/hy4-flash#high`) | готов | no blocker/major; 3 minor + 2 nit (документационный дрейф INDEX/requirements/README) - исправлено |
| `reviewer-8.5.md` | `reviewer` (`opencode-go/hy4-flash`), код 8.5 | готов | 0 blocker/major; 2 minor (Deposit/Hub приоритет типа; BuyGood оплата `taken`), 2 nit (NormalizeStage8 late<mid; дробная цена = cost/paid) - все 4 исправлены |
| `iceman-04-post-market.md` | багхант после кода (`iceman-contributor-free`): рынок/команды/авто-игрок | готов | 0 blocker/major; 3 minor: dead-station reason - по спеке (G8) принято; zero-revenue sell - фикс `_liveRevision`; buy-then-fail assemble - принято (состояние цело) |
| `iceman-05-post-convoy-schema.md` | багхант после кода (`iceman-contributor-free`): Q118/схема v6 | готов | 0 blocker; 1 major (B1 ValidateCompany инвариант владения частями) - фикс; 1 minor (B2 RerouteOnDanger сброс TripStartTick) - фикс |

Примечание: отчёты двух линз плана (`goldfish-plan-correctness`, `goldfish-plan-integration`) в `reports/` не сохранялись (находки F1..F10, G1..G8 оттриажены по `audit.md` и перепроверены в `goldfish-plan-r2.md`).
