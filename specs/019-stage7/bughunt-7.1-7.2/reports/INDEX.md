# Багхант 7.1/7.2 (30.12.2026, база db11c0c): сводка 12 отчётов

12 багхантеров: 6 `iceman-contributor-free` (iceman-01…06) + 6 `hy4-flash` (hy4-01…06), самопроверка вложенным `reviewer` на той же модели. Код не менялся.

| ID | модель | область | файл | severity (по отчёту) | суть | проверка | решение |
|---|---|---|---|---|---|---|---|
| 01 | iceman | 7.1 лимиты/чертёж | `iceman-01-limits.md` | 0/0/4/1 | стена 2M и speed без GW-гейта; MaxBorders только base_ship; лог `defaultWorldRadius`; Crew default 0 | подтверждено (код; reviewer 5/5) | wall/speed - принятый дизайн + док; MaxBorders - док; лог и Crew default - чиним |
| 02 | iceman | 7.2 Core/rules | `iceman-02-combat-core.md` | 0/1/3/2 | sight x4 только в GW при глобальных rules x4; BeamRangeT(NaN); range на хит вместо спавна; origin для всех пуль; тесты дублей/15 ID | подтверждено (reviewer 6/6) | sight глобально; NaN/range snapshot/origin - чиним; тесты - чиним |
| 03 | iceman | 7.2 Harmony-патчи | `iceman-03-combat-patches.md` | 0/1/0/1 | sight x4 только GW (дубль 02); маркер `[1,1%]` (дубль отложенного 7.2) | подтверждено (reviewer снял 2 ложных, оставил 2) | sight - чиним; маркер - уже отложено в 7.2 |
| 04 | iceman | скрипты/упаковка | `iceman-04-scripts-packaging.md` | 0/2/3/1 | install не чистит target; whitelist 5 имён vs build `mod/*`; build не проверяет payload и smoke до копии; машинные дефолты; gitignore pycache | подтверждено (reviewer 6/6) | все чиним (дефолты - portable) |
| 05 | iceman | стратегия/мир/сейв | `iceman-05-strategy-world-save.md` | 0/1/3/0 | giant hardcode/ore (шов 7.3); heavy_grid вне каталога (уже отмечено, намеренно); clamp после overlap; StateBytes = символы | подтверждено (reviewer 4/4) | giant - в 7.3; каталог - отклонено (намеренно); clamp/StateBytes - чиним/док |
| 06 | iceman | буст/радар/MP/доки | `iceman-06-boost-radar-mp-docs.md` | 0/1/3/1 | sight x4 только GW (дубль 02); fog-of-war side effect; AGENTS:99 «18 целей»; PartHealthChanged -> RadarRuntime без gate; док обзора | подтверждено (reviewer поправил F3) | sight - чиним; док - чиним; AGENTS:99 - ложно (в файле 60 строк, истор. записи); radar hook - отложено (безопасно) |
| 07 | hy4 | 7.1 heavy_grid | `hy4-01-heavy-grid.md` | 0/0/3/1 | filler structure непроходим (ремонт/экипаж внутри core); нет теста MaxBorders; док лжёт про коридоры; «и др.» | подтверждено (reviewer; артефакт/SHA/валидность чисты) | док + тест; переделку filler откладываем (тестовый корабль) |
| 08 | hy4 | жар солнца | `hy4-02-sun-heat.md` | 0/2/1/1 | Intensия эффекта не гаснет после выхода из 30 км; старт/точки/флоты в зоне жара; FPS 10v10 снят в 85 км от солнца; исключение -> return true (ваниль 1875 м) | подтверждено (reviewer 4/4) | все чиним (FPS - документируем) |
| 09 | hy4 | пули/лучи/визуал | `hy4-03-bullets-beams-visual.md` | 0/0/5/1 | ToString под локом на каждый хит; побочки sight (миникарта/Comms/хеш); вложенный DoEffect f^2; RMW Intensity; хорда homing railgun | подтверждено (reviewer, 4 + уточнение) | ToString кэш - чиним; sight - док; f^2/RMW/хорда - отложено с доком (ваниль не затронута) |
| 10 | hy4 | mod.rules vs ваниль | `hy4-04-rules-overrides.md` | 0/0/1/0 (+1 quickwin дубль 07) | тесты подстрокой (`760` vs `7600`) без якорей; нет теста MaxBorders | подтверждено (reviewer) | чиним тесты (regex, дубль-ID) |
| 11 | hy4 | режимы/сейв/MP/мир | `hy4-05-mode-save-mp.md` | 0/2/0/1 | SampleBasePosition падает на 100k (57/200 сидов); точки/флоты в зоне жара; лог DEV SHOW устарел | подтверждено (reviewer, 2 major + 1 quickwin) | все чиним |
| 12 | hy4 | тесты/доки 7.1-7.2 | `hy4-06-tests-docs.md` | 0/0/3/1 | 7.1 audit 494/494 (факт 461); Tech_Base «оружие 6»; breakdown 7.1 `[ ]` без статуса; 7.2 transpiler вместо prefix | подтверждено (reviewer) | все чиним |

Итого по отчётам: blocker 0, major 8 строк (уникальных 5: sight x4 GW/general, жар-эффект, солнце-раскладка, SampleBasePosition 100k, install-mod clean+whitelist), minor/quickwin ~35 строк (часть дублей/ложных/отложенных). Детали триажа и правок - `../audit.md`.

## Статус после фиксов (30.12.2026)

- 01 iceman: лог `currentWorldRadius` - починено; Crew default -1 + валидатор `< -1` - починено; стена 2M/speed - не баг (дизайн, док); MaxBorders - не баг (док); `RoundtripMatches` для crew<0 - починено (регрессионный прогон, `regression-iceman-01-world-strategy.md`).
- 02 iceman: sight глобально - починено; `BeamRangeT(NaN)` - починено; снимок `MaxRange` на спавне - починено; origin только whitelist - починено; тесты (regex/дубли/15 ID) - починено.
- 03 iceman: sight - починено (дубль 02); маркер `[1,1%]` - уже отложено в 7.2 (`7.2-combat/audit.md`).
- 04 iceman: install clean/preserve, payload без dev-мусора, проверка до очистки, `build.ps1` payload до smoke, portable профиль, `.gitignore` - починено; самокопия `-ModSource`/`-ModPath` = target - починено после регрессионного прогона (`regression-hy4-01-scripts-docs.md`).
- 05 iceman: clamp после overlap - починено; StateBytes-док - починено; giant hardcode/ore - перенесено в 7.3; heavy_grid вне каталога - не баг (намеренно).
- 06 iceman: sight - починено; док обзора - починено; AGENTS:99 - ложно (история); radar hook - отложено (безопасно, `../audit.md`).
- 07 hy4: док + тест MaxBorders - починено; переделка filler - отложено (тестовый корабль летает/сохраняется).
- 08 hy4: очистка эффекта жара вне 30 км - починено; солнце-безопасная раскладка - починено; fail-closed жар - починено; FPS у солнца - не мерился, отложено/задокументировано.
- 09 hy4: кэш `ID<BulletRules>` - починено; побочки sight - задокументировано; вложенный DoEffect/RMW/хорда - отложено с причиной (ваниль не затронута).
- 10 hy4: тесты regex/дубль-ID/MaxBorders - починено.
- 11 hy4: fallback `SampleBasePosition` (9 колец + перебор полей до 8 баз) - починено; точки/флоты/конвои вне 30 км - починено; лог DEV SHOW - починено.
- 12 hy4: доки 7.1 audit/Tech_Base/breakdown/7.2 статус - починено.

Повторный точечный багхант (3 агента, `regression-*.md`): 0 blocker/major; 8 minor (7 scripts/docs + 1 roundtrip crew) - все починены в этой же итерации.
