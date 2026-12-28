# Goldfish drift-check 2 (правдивость утверждений и чисел)

Модель: `opencode-go/hy4-flash`, свежий контекст, read-only. HEAD `5ea3d43`.

## Находки

- major `specs/016-stage1-6-hardening/audit.md:54` (+ `AGENTS.md:17`, `specs/012-stage6/audit.md:56`, `requirements.md:66`, `plan.md:119`): «Оценка этапов 1-6 - `scorecard.md` (4 независимых reviewer deepseek)» - файла нет в HEAD `5ea3d43` и во всей истории git (гейт качества §4.10 не выполнен). Фикс: реально провести 4 reviewer и создать `scorecard.md`.
- minor `docs/Tech_Mode.md:130`, `docs/Tech_War.md:141`, `docs/Tech_Sim.md:173`: «нормализация только legacy (v<4)» противоречит `GlobalWarState.cs:970-976` (v4 DevShow money тоже обнуляется; v4 Observer строгий). Фикс: «legacy v<4 и v4 DevShow; v4 Observer отклоняется».
- minor `README.md:13`: «новости на карте ещё не добавлены» ложно - `WarMapGui.cs:1458-1473` показывает 4 последние сводки событий, и `README.md:16` сам упоминает новости. Фикс: «Флоты и конвои на карте ещё не добавлены; инспектор показывает 4 последние сводки».
- minor `specs/016-stage1-6-hardening/plan.md:94,101`: устаревшие «210/210» при факте 213/213. Фикс: заменить на 213/213.
- minor `docs/Tech_Mode.md:124`: раздел «Актуальное на 27.12.2026 (007d)» утверждает, что `AllowMPInput` действует только в GW; в коде `BoostPatches.cs:218-234` (T05) разрешает Career/Creative/GW. Фикс: пометить §12 историей и дописать изменение T05.
- nit `AGENTS.md:17`: `GuiRoot.Reactored` - несуществующее свойство; реально `GuiRoot<LayoutBox>.Reacted` (`RadarGui.cs:262`, `Tech_Radar.md:137`).

## Прочитано и проверено

`specs/016-stage1-6-hardening/{audit,game-evidence,plan,requirements}.md`, `reports/{deepseek-review-1..4,goldfish-plan-1..3,goldfish-plan-repass-1..2,INDEX}.md`, `AGENTS.md`, `README.md`, `docs/{Tech_*,plans/roadmap}.md`, `mod/{mod.rules,strings/*}`, исходники Core/мода и 3 тестовых файла, `D:\Temp\gw_sim_{50h_016,50h_016_base,records_016,stage7_016}.json`, `.test-run` лог и хеши `build\mod`.

Числа 416 (336 `[Fact]` + 80 `[InlineData]`), 213/213, `2741607726d7038b`, `bd6f248d064281ea`, `c5fe5b5417b35c1d`, 330240/253952 и SHA256 совпали. Честность «не проверено» корректна, приёмки не выдуманы: этап 6 без отдельной приёмки, G1 на 14 патчах. `build.ps1`/`dotnet test` не запускал (пишут в дерево).
