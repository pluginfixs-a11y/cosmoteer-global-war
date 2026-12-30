# Goldfish плана 7.3, повторная проверка (04, hy4-flash, 30.12.2026)

Все blocker/major из `goldfish-plan-01/02/03` закрыты: 792/892 и `maxOffset=min(0.08R,R-892)`, containment giant, синтаксис mod-правил (`DoodadRules.cs:37-38` `Icon` optional, `OTFile.cs:93` резолвит `<cosmoteer.rules>` в корень, `DescriptionKey` сверены с `Data/strings/en.rules:2027-2062`), зазор баз через центр поля + containment, `GiantFitsField` вместо недостижимого негативного `Validate`, шаг 0 с v4-сейвом, Observer-камера вместо корабля, порядок `settled` -> `field-traverse`, префлайт до `AdoptExisting`, откат через payload, строки финального отчёта.

## Осталось
- minor | plan.md:85 | `field-traverse` в Observer измеряет скорость дебанденного якоря (`AsteroidFieldLod.cs:204-218,225-226`): шаги камеры < `ObserverDebandMeters=1000` м за тик 0.25 с не двигают `_observerAnchor`, `speed=0`, проба не стартует и `fpsMin>=30` в traverse остаётся невымеренным | задать в хуке шаг >1000 м за тик (или отключать deband в хуке) и требовать строку `WORLD perf label=field-traverse`.
- minor | plan.md:42 | «граница 892/893» противоречит `>=892` и строке 62 (892 вмещает, 891 нет): 893 тоже вмещает, возможен неверный ассерт `GiantFitsField` | заменить на «892/891».
- nit | plan.md:64 | `RadiusMeters=1000` названо «v2 на 100k», но v2 на 100k = 200..400 м (plan.md:22), а 1000 м = 0.010R нового поля | убрать пометку «v2 на 100k».

Не проверено: сборка, тесты и смоук не запускались (ревью плана, read-only); реальный `WorldBoundingRadius` и FPS подтверждаются только в `.test-run` (шаг 7).
