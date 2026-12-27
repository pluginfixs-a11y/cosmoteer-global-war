# Отчёты багхантеров итерации 015 (27.12.2026)

Волна новых багхантеров по диффу 015 (6 `opencode-go/hy4-flash` + 6 `opencode-go/iceman-contributor-free`); все read-only, правили только свои отчёты.

- h1-runtime-save.md — runtime/материализация/сейв: 1 major (job держал живые списки Ships и мог закоммитить потерянную запись/съехавшие индексы), 2 minor, 1 nit — major и minor починены (снимок списков в job, проверка записи при commit, текущее время сима для boost-снимка, lock вокруг `_saveTask`/`_cachedStateJson`).
- h2-core-battle-ai.md — Core бой/ИИ: 3 major (RealBattleTracker вайп/атрибуция, MoveTowardPinned допуск станции), 1 medium, 2 minor — major/medium починены.
- h3-world-lod.md — мир/LOD: 1 major (giant вытеснялся обычными), 2 medium, 3 low — major починен (giant первым проходом), medium/low в отчёт.
- h4-radar.md — радар/СПО: blocker/major нет, 3 minor — инвалидация при ремонте починена.
- h5-warmap.md — карта войны: 2 major (`_cacheValid`/`_dynamicCacheValid` до успешной сборки), 3 minor, 1 nit — major и minor по `DisposeCache`/inspector починены.
- h6-boost-config.md — буст/конфиг: 2 major (AI-буст под уроном вне пары; выключение флага не отменяло текущие), 3 minor — major починены флагом `AiStarted`.
- i1-core-determinism.md — Core детерминизм: 1 major (порядок Sync/вайп) — починен в runtime (Sync каждый кадр, wiped-ключи в materializedKeys).
- i2-save-codec.md — сейв-кодек: 1 major (`Difficulty` в ключе кэша hash) — починен; 1 minor.
- i3-tests.md — тесты: 2 major (`--stage7-loop` метрики/perfSmoke), 3 minor — major починены (реальный планировщик, счётчики, один корабль за тик, perfSmoke=0, порядок строки SIM1000).
- i4-gui-strings.md — GUI/строки: 3 minor — `_labelsDirty` и атомарная первая запись конфига починены.
- i5-perf.md — перф: 3 medium, 3 low — `LiveRevision` только при движении починен; остальное в отчёт/следующую итерацию.
- i6-regression-docs.md — регрессия/доки: 2 medium (гейты/коммит) + low — гейты закрыты (ревью, drift-check, отчёты, коммит), тесты с именами есть в `Iteration015Tests`.

Ревью deepseek-v4.1-flash (3 модуля): 1 blocker (`SyncRegistry` выходил до `_battles.Sync` без погибших; материализованные ключи исключали умирающего юнита — вайп терялся), majors (`PrepareBoostSnapshotsForSave` не обходил корабль игрока; бюджет MaterializeJob от старта job; giant-LOD; кэш-флаги карты) — все починены до коммита; minors/nit в отчётах (`audit.md`).
Goldfish drift-check (2 ревьюера на `hy4-flash`): major `--stage7-loop` метрики и demat-бюджет 6 мс — починены (`DematerializeJob`, план/счётчики, один корабль за тик); minors по докам/тестам — balance-комментарии, пустой Territory-тест, сброс `_hashCacheValid`, `Bind` flush, дедбенд Observer — починены; остальные minors в отчёт.
