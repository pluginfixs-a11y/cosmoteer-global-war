# 013-06: iceman — мир, геометрия, видимость, LOD (27.12.2026)

Модель: `opencode-go/iceman-contributor-free`, read-only. Волна 2 (непроверенные и критичные сектора).

## Находки (по убыванию)

- [major] `WorldGenerator.cs:959-970` — валидация туннелей не ловит `NaN/Inf` в `A/B`: `Length`/`DistanceTo` дают `NaN`, сравнения `NaN<min`, `NaN>max`, `NaN>1f` ложны, поэтому повреждённый сейв проходит `Validate`. Риск: сломанный hit-test/рендер/маршрут на загрузке. Фикс: проверять `FitsInside(t.A,0f,R)` и `FitsInside(t.B,0f,R)` (или `IsFinite`) для обоих концов.
- [major] `WorldGenerator.cs:1032-1090` — сектора не валидируются на конечность `CenterX/CenterY` и соответствие `HexToWorldCenter(Q,R,HexRadiusMetersFor(R))`. Риск: рассинхрон видимости/выбора (видимость считает по сохранённым центрам, `HexSectors.UpdatePlayerVisibilityCore:346-365`; поиск по `Q/R`). Фикс: отклонять `NaN/Inf` и центр вне epsilon от `HexToWorldCenter`.
- [major] `World/AsteroidFieldLod.cs:49,103-122,470-478` + `GlobalWarModeManager.cs:342` — LOD singleton кеширует раскладки по `field.Id` и держит `_active/_initialized/_settledLogged` без привязки к миру/seed. При загрузке другого сейва с теми же id (другой seed/радиус) подхватятся чужие layout/состояние → неверный adopt/spawn/дубли/пропуски. Фикс: ключ кеша `(seed,fieldId)` и сброс состояния при смене `state.Seed`/`state.WorldRadiusMeters`/новой симуляции.
- [minor] `WorldGenerator.cs:869-939,985-1014` — `Validate` не требует `Id > 0` для тел/полей/точек/туннелей. Отрицательный/0 id ломает round-trip LOD-тегов (`AsteroidFieldLayout.TryParseTag` отвергает `f<=0`) и даёт расхождение соли MP-fallback (`WorldSpawner.cs:153` каст `(ulong)field.Id` vs `(ulong)(uint)` в layout). Фикс: `id > 0` + явная проверка.
- [minor] `WorldGenerator.cs:959-970` — туннели не проверяются на тип концов (generator ставит только Hub/Station). Повреждённый сейв может связать deposit/base и нарушить инварианты карты/логики. Фикс: `a.Kind is Hub|Station` и то же для `b`.
- [minor] `HexSectors.cs:395-399`, `Radar/WorldRadarSources.cs:116-128` — `UpdatePlayerVisibilityCore` вызывает `IsCovered` на каждый Unknown-сектор; `IsCovered` каждый раз пересобирает список радаров. Лишняя O(S*R) работа в тике. Фикс: один раз построить источники/покрытие на апдейт.

## Геометрия/видимость (проверено)

- `CubeRound` стандартный (`HexSectors.cs:107-129`), на `NaN` деградирует — прикрыто только валидацией точек.
- `HexRadiusMetersFor` для 100k/300k/425k/500k/600k/1M/1.5M/2M/4M даёт 10k/30k/42.5k/50k/60k/100k/150k/200k/400k, нуля/NaN при валидном радиусе нет.
- `UpdatePlayerVisibility` multi-anchor корректно собирает видимость до мутации, пустой список якорей не падает в `(0,0)`.
- `FindSector` скрывает Unknown — ок; линейный скан, N<=300.
- Миграция/повреждённый сейв: `DeserializeJson` бросает на пустом/невалидном JSON, миграции v2/v3 оборачивают в `InvalidDataException`, `GlobalWarState.Validate` собирает ошибки мира (блокировка зависит от вызывающего кода — не проверено).

## Дешёвые улучшения

- [quickwin, ~20 строк] в `Validate` добавить `IsFinite` для `CenterX/CenterY` + проверку совпадения с `HexToWorldCenter`.
- [quickwin, ~15 строк] в `Validate` проверять `FitsInside(t.A/B,0f,R)`.
- [quickwin, ~25 строк] в `AsteroidFieldLod` хранить `(_seed,_radius)` и при несовпадении чистить `_layouts/_active/_initialized/_settledLogged/_lastTickSeconds`.
- [perf, ~30-50 строк] в `UpdatePlayerVisibilityCore` один раз кэшировать radar sources.
- [quickwin, ~15 строк] в `Validate` требовать `id > 0` для всех world-entity id.
