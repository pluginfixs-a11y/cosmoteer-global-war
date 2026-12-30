# Goldfish plan review 04 (recheck) — `plan.md`, база `db11c0c`

Проверены только blocker/major из goldfish-plan-01/02/03 по 10 пунктам запроса. Источник: `plan.md`, три отчёта рыбок, `CombatPatches.cs`, `StrategyAdapter.cs`, `WorldGenerator.cs`, `GlobalWarState.cs`, `StrategyRuntimeRules.cs`, `scripts/install-mod.ps1`, `scripts/prepare-test-profile.ps1`, `iceman-04`. Сборку/тесты/игру не запускал.

Итог: 10/10 закрыты, новых противоречий нет.
1. Crew -1 / валидатор: `plan.md:26` ослабляет `GlobalWarState.cs:404` до `< -1`, фиксирует `-1` в `ApplySummaryFallback`/`RoundtripMatches`, тест.
2. Жар без EndContinuous/PlayContinuous: `plan.md:39` явно запрещает вызовы, только `Intensity=0` + `Points.Clear()`.
3. Sun-push в цикле `CreateShip`: `plan.md:22` 4 итерации heat-push → overlap → clamp + финальная проверка вне жара.
4. Sight x4 глобально: `plan.md:35-36` снимает GW-гейт, документирует побочные эффекты, `plan.md:69` не-GW смоук.
5. Уникальные quickwin: `plan.md:29` (`Limits.cs:51`), `plan.md:30` (`GlobalWarModeManager.cs:184`).
6. Формула PlacePoint/полей: `plan.md:11` `min + NextFloat(0, max(0, maxDist - min))`, проверка `min < maxDist` на 100k..4M.
7. Fail-closed солнца: `plan.md:40` `isGw` только после подтверждения режима, `return isGw ? false : true`, catch `SunRenderCirclePostfix` ставит круг 30 км.
8. Скрипты: `plan.md:49-50` проверка источника до очистки, параметризованный список сохраняемых, автодетект ровно 1 профиля с `settings.rules` иначе throw.
9. Lazy HashSet: `plan.md:43` `Lazy<HashSet<ID<BulletRules>>>` с `ExecutionAndPublication`.
10. legacy-hot / не-GW смоук: `plan.md:59` тест `Validate` старого v4-мира, `plan.md:69` не-GW смоук и точечный `.test-run` выхода из жара.

nit | `plan.md:40` | в catch `SunRenderCirclePostfix` задано `Circle(originLoc, 30000)` литералом вместо `CombatRules.SunHeatMaxRangeMeters`, как в остальных местах патча | при смене константы жара круг в исключении разойдётся с расчётным | заменить `30000` на `CombatRules.SunHeatMaxRangeMeters`.
