# Goldfish drift-check 2 (truth/honesty), итерация 018

Дата: 29.12.2026. База: рабочее дерево vs `51de376`, `specs/018-final-bughunt/`.

## Находки

- minor | `docs/Tech_Radar.md:132`, `docs/Tech_War.md:9`, `specs/018-final-bughunt/audit.md:45`, `specs/018-final-bughunt/plan.md:54` — «222 ключа / 220 уникальных имён» не совпадает с исходниками: в каждом из `mod/strings/ru.rules` и `en.rules` 223 присваивания и 221 уникальное имя (включая `__Name`/`__DebugOnly`; без мета-ключей 221/219), `StringsParityTests.cs:29` парсит именно 223; ошибка на 1 ушла в актуальные числа из 017. Фикс: заменить на 223/221 (или 221/219 без мета-ключей), зафиксировав один способ счёта.
- minor | `docs/Tech_Radar.md:152`, `specs/018-final-bughunt/audit.md:22` — ссылка `RadarRuntime.cs:749` для `IsObserverOwn=false` бита: фактически строка `754` (ещё `1460`, `1497`), а на `:749` стоит `e.Mode = RadarMode.Sphere;`. Фикс: `:754`.

## Сверено с исходниками

- Цитата владельца дословна в `plan.md:7` и `audit.md:3`; в `docs/plans/roadmap.md:378` и `AGENTS.md:18` даны точные фрагменты.
- 457 тестов согласны с исходником: 377 `[Fact]` + 80 `[InlineData]` = 457, `Skip=` нет; `PATCHES applied=18 failed=0` в коде/доках без рассинхрона.
- 50 ч числа в `audit.md:41`, `docs/Tech_Sim.md:172`, `docs/Tech_War.md:143`, `docs/Tech_Perf.md:69`, `roadmap.md:372,377`, `AGENTS.md:18` совпадают с `D:\Temp\gw_sim_50h_018.json` (`stateHash=404964cf66003765`, `sectorCaptures=137`, `stationBuilt=69`, `stationDestroyed=69`, `stationCaptured=392`, `capitulationTick=46653`, `events=1511`, `news=512`, `battles=446`, avg 0.1510 / p99 0.9807).
- `AGENTS.md`: 60 строк, diff vs `51de376` = 3 изменённые строки, новых строк нет, не раздуто. Устаревшие `421/421`, `Radar* (283)`, `stateHash=2741607726d7038b`, `191/191` помечены историей (016/017/026.12) или убраны; `214/212` как актуальное не найдено; `RadarRuntime.cs:631` осталось только в исторических specs/017.
- `roadmap.md:378` совпадает с `specs/016-stage1-6-hardening/scorecard.md:25,30,52`: этап 6 = 84 > 80, общий итог 84, этап 2 = 76, G1 на 18 патчах - ручная проверка.
- Аудит честен: `D:\Temp\longrun\gw018-smoke.log` подтверждает отказ от смоука (`Start-Process steam`, EXITCODE=1); бэкап `settings.rules.bak-globalwar-20261229-152352` и оба SHA256 установленных DLL совпадают с `audit.md:44` (помечено «до ревью-правок»); все 5 исправленных замечаний reviewer найдены в коде (`SimHarness/Program.cs:37,58,76,85`, `RadarRuntime.cs:405`, `RadarTuning.cs:176-194`, `GlobalWarState.cs:503`, `StrategyRuntime.cs:718,1885`).

## Не проверено

`dotnet test` и `build.ps1` не запускались (пишут в рабочее дерево); переустановка после ревью-правок и раздел «Итог» ожидаются от главного агента.
