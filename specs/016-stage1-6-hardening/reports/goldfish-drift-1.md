# Goldfish drift-check 1 (полнота и исполнимость плана)

Модель: `opencode-go/hy4-flash`, свежий контекст, read-only. HEAD `5ea3d43`, дифф `075a85c..5ea3d43`.

## Находки

- major `specs/016-stage1-6-hardening/plan.md:119`, `requirements.md:66`: гейт 10 не исполнен - `scorecard.md` отсутствует, 4 независимых reviewer по срезам A-D и вердикты этапов 1-6 не записаны, при этом `audit.md:54` и `AGENTS.md:17` ссылаются на несуществующий файл. Фикс: прогнать 4 свежих deepseek-reviewer и заполнить `scorecard.md`.
- major `plan.md:117`: гейт 7 требует 2 свежих hy4-flash drift-check reviewer; в `reports/` нет ни одного отчёта drift-check. Фикс: провести второй drift-check и сохранить оба отчёта.
- minor `audit.md:46`: «`.specify/` нет, spec-kit не ставился» ложно - `.specify/` отслеживается git с коммита `358e45e` (29 файлов). Фикс: «spec-kit уже был, в 016 не использовался».
- minor `audit.md:3,37,39`: «Итог/сборка 1821874» при HEAD `5ea3d43`; последний коммит менял только доки/аудит, DLL те же. Фикс: указать `5ea3d43` финальным HEAD.
- minor `AGENTS.md:17`: опечатка `GuiRoot.Reactored` (реально `GuiRoot<LayoutBox>.Reacted`, `RadarGui.cs:257`) и ссылка на отсутствующий `scorecard.md`.
- minor `plan.md:109`, `audit.md:25-27`: чек 0 «отдельный коммит после каждого батча A/B/C» не соблюдён - A+B одним коммитом `cc4efbf`, C разбит на `8551305`/`623affa`.
- minor `plan.md:116`: отдельного deepseek-ревью батча C нет (`deepseek-review-1..4` покрывают A/B и фиксы).

## Прочитано

`plan.md` §2-6, `requirements.md`, `reports/INDEX.md` (T01-T82), `audit.md`, `game-evidence.md`, `git diff/log 075a85c..5ea3d43`, затронутые `src/`, `tests/`, `scripts/build.ps1`, `docs/Tech_*.md`, `AGENTS.md` (60 строк), JSON 50ч/1000/stage7, `.test-run` лог, декомпил GameGui/GuiRoot/GameModeManager/GameSaveHandler.

Расхождений по «Чиним» в коде нет; отложенные 11 пунктов и этап 7 не начинались; цифры 416, 213/213, `2741607726d7038b`, PATCHES 18 сходятся с артефактами. Сборку/тесты и `memory_store` не запускал (не проверено).
