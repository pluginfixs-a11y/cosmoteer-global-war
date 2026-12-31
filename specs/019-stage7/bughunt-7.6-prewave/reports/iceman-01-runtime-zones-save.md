# Bughunt 7.6 prewave: runtime zones/materialization/save (iceman-01)

База: `b696ce8` (`git show b696ce8:<path>`). Область: `StrategyRuntime.cs`, `WorldAnchors.cs`, `GlobalWarModeManager.cs` (зоны/якоря/материализация/демат/сейв/adopt/prune). Незакоммиченные 7.6-правки игнорировались. Сверка с `specs/019-stage7/bughunt-7.5/audit.md` и `reports/INDEX.md`: дубли 01-*/07-*/12-3 не повторял.

## Находки

[major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1756] — CommitMaterializeJob: dead/junk spawned-корабль (ветка 1756-1768, условие 1750) удаляется из симуляции и пропускается через `continue` без `NotifyShipLost`; запись остаётся в `currentUnitShips` (проверка 1734) не-bound и не-pinned, а job завершается «успехом» (1796-1827). → Сценарий: корабль спавнится в multi-frame job, к коммиту он disposed/junk/не в симе; запись не попадает в `_shipsByRecordId`/bindings, SyncRegistry её не ловит, повторной materialize не будет как dead-mapping (маппинга нет), стратегический ship-count завышен тихо. → Минимальный фикс: в ветке 1756 уведомить `StrategySim.NotifyShipLost` (позиция ship с fallback на record), пометить record не-pinned, не считать ship успешным bind; для junk-in-sim решить отдельно (StripOurTags/keep vs dispose) по контракту wreck. → Риск фикса: возможен дубль lost, если смерть уже обработана другим путём; ветка 1734 (record уже удалён из unit) — отдельный случай, там lost обычно уже был. → Проверка: код; preflight делает NotifyShipLost для dead mapping (1540-1551), commit-ветка 1756-1768 — нет. Reviewer: WEAK/частично — `failed/commandTargets` всё же очищаются в конце (1796-1797); утверждение про обязательный StripOurTags для свежезаспавненного wreck не подтверждено.

[major] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1835] — FlushJobs дематериализует `_dematJob` без try/catch, тогда как mat-цикл ниже ловит исключение, откатывает и вызывает `HandleMaterializeFailure` (1850-1878). → Сценарий: неожиданный throw из `AdvanceDematerializeJob`/`CommitDematerializeJob` на save/Bind оставляет `_dematJob` установленным; `PrepareSaveAsync` прерывается до клона/сериализации (save abort через `GlobalWarModeManager.PrepareStrategySaveCache`), `Bind` получает исключение до ResetRuntimeState. → Минимальный фикс: try/catch вокруг demat-цикла с логом, `_dematJob = null`, backoff/cleanup по ключу; не коммитить частичный демат. → Риск фикса: при частично закодированном демате безопаснее только снять job и оставить живые корабли как есть. → Проверка: код (асимметрия 1835-1841 vs 1850-1878). Reviewer: CONFIRMED.

[minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:1682] — очистка битых StateBytes при decode-failure не бампает `_liveRevision` (`HandleMaterializeFailure` 1682-1689 и `AddPlannerRecord` 1323-1326). → Сценарий: StateBytes обнулены, но hash/save cache, завязанный на `_liveRevision` (T67 в `PruneStateBytes` 2860-2862), может остаться stale до следующей мутации. → Минимальный фикс: при фактической очистке байтов инкрементировать `_liveRevision` (или возвращать changed из Clear*). → Риск фикса: лишний пересчёт кэша. → Проверка: код. Reviewer: CONFIRMED.

[minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2062] — `CommitDematerializeJob` вызывается без защиты; при throw внутри коммита (`CaptureSummary` 2089 и др.) `_dematJob` не обнуляется (обнуление только 2063). → Сценарий: проблемный корабль при демате роняет проход, job остаётся в `_dematJob`, блокируя дальнейшую дематериализацию/flush до ResetRuntimeState. → Минимальный фикс: try/catch вокруг commit в `AdvanceDematerializeJob`: лог, backoff, `_dematJob = null`; не удалять уже не закоммиченные live ships. → Риск фикса: повтор encode после частичного провала; нужен guard по уже снятым mapping/bytes. → Проверка: код. Reviewer: CONFIRMED.

[minor] [src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:695] — `_observerAnchorDeband` обновляется только внутри `Observer && _anchors.Count == 1` (695-706), не сбрасывается при ложном условии; init/reset только 156/139. → Сценарий: Observer -> не-Observer/другой anchor-count -> Observer: stale deband может «приклеить» якорь к старой точке на один проход планировщика. → Минимальный фикс: сбрасывать `_observerAnchorDeband = null`, когда условие дебаунса не активно. → Риск фикса: лишний один пересчёт при возврате в Observer. → Проверка: код. Reviewer: CONFIRMED.

## Не подтверждено / не в объёме

- Зоны 30/35 км/бюджет 200: константы/планировщик в Core (`MaterializationPlanner`), в моде только прокидывание anchors и busy/pending.
- BuildPendingKeySet отклоняет leading-zero (2981) — рядом с закрытым 12-3; отдельным багом не считаю (гипотеза только при неканоническом ключе мимо Core).
- StationLod станции — вне трёх файлов.

## Самопроверка

Reviewer `opencode-go/iceman-contributor-free` (session ses_d3644fc21ffe3Ahp1wgsgLqDAx) подтвердил 2-5, для 1 отметил расхождения (failed/commandTargets очищаются в 1796-1797; StripOurTags для свежего wreck не подтверждён) — учтено в тексте finding 1.
