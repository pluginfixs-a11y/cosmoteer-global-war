# Goldfish plan review 01 (COMPLETENESS) — `specs/019-stage7/bughunt-7.1-7.2/plan.md`
База `db11c0c` (dirty только `specs/019-stage7/bughunt-7.1-7.2/`). Прочитано: `plan.md`, `requirements.md`, `INDEX.md`, 12 отчётов; выборочно исходники (`CombatRules.cs`, `WorldGenerator.cs`, `StrategyInitializer.cs`, `Limits.cs`, `GlobalWarModeManager.cs`, `build.ps1`).
Итог: 0 blocker и все 5 уникальных major (sight x4 глобально, утечка эффекта жара, солнце-безопасная раскладка, `SampleBasePosition` 100k, install clean+payload) покрыты; 2 дешёвых quickwin из «чиним» потеряны.

## Находки
minor | `specs/019-stage7/bughunt-7.1-7.2/plan.md:25-28` | `INDEX.md:7` помечает `iceman-01` #4 (quickwin `src/CosmoteerGlobalWar/Limits.cs:51`: метка `defaultWorldRadius=` печатает текущий `WorldRadius`, а не дефолт) как «чиним», но в плане пункта нет: 1-строчная правка не попадёт в реализацию и аудит | добавить в §4: переименовать метку в `currentWorldRadius=`.
minor | `specs/019-stage7/bughunt-7.1-7.2/plan.md:21-23` | `INDEX.md:17` помечает `hy4-05` #3 (quickwin `src/CosmoteerGlobalWar/GlobalWarModeManager.cs:184`: устаревший лог «DEV SHOW (skeleton): world/fleets in stages 4-7/12c») как «все чиним», но планом не предусмотрено ни правки, ни проверки | добавить в §1: заменить строку лога на фактический статус режимов 4-6/7.1-7.2.

## Триаж: сверка отказов/отложений (ложных не найдено)
- `INDEX.md:12` «AGENTS:99 ложно» подтверждено: `AGENTS.md` <=60 строк, «18 патчей» только в исторических записях итерации 018.
- `plan.md:27` `BeamRangeT(NaN) -> 1f` корректен: `CombatRules.cs:63-87` — `t=1` даёт `LerpFullToOnePercent(1)=0.01` (минимум), то есть безопасная сторона.
- Отложенные с причиной: `iceman-03` #2 / маркер `[1,1%]` и `iceman-06` #4 / `PartHealthChangedPrefix` (§7, `INDEX.md:9,12`), `hy4-02` #3 / FPS у солнца (§13, допущено самим отчётом), `hy4-03` #3/#4/#5, `iceman-05` #1 giant -> 7.3 (§16), `iceman-01` #1/#2/#3 и `iceman-05` #2 -> доки (§13).

## Чего нет в тестах по плану
- Пакетные скрипты (§8-10): нет автоматической проверки чистки `Mods\globalwar`, копирования всех top-level элементов и наличия `mod.rules`/`strings`/`ships` после `build.ps1`; регрессия ловится только ручным смоуком §14.
- Harmony-слой (§5-7): очистка `effects._shipEffects`, fail-closed `return false`, снятие GW-gate у `SensorSightRadius`, кэш `HashSet<ID>` не покрыты ни xUnit, ни явной проверкой лога смоука.

Проверки запускал: только чтение/сверка с исходником (`git status/log`, `Select-String`); тесты, сборку и игру не запускал (read-only ревью плана).
