# Regression bughunt 7.2 combat (iceman-02)

Scope: `CombatPatches.cs`, `CombatRuntime.cs`, `CombatRules.cs`, `CombatRulesTests.cs`, `HeavyGridBlueprintTests.cs`, `docs/Tech_Combat.md` (+ `specs/019-stage7/bughunt-7.1-7.2/{plan,audit}.md`). Проверено по исходнику и декомпилю `D:\Temp\decomp\cosmoteer` (`Cosmoteer.Bullets/Bullet.cs`, `Cosmoteer.Simulation.Doodads/PlanetDoodad.cs`, `Cosmoteer.Ships.Parts.Sensors/SensorManager.cs`).

## Находки

1. [minor] [src/CosmoteerGlobalWar/CombatRuntime.cs:52-69,100-111] — снапшот `MaxRange` снимается в ctor-postfix до восстановления баффов save-ctor'а (save ctor: `new Bullet(..., buffs:null, isNew:false)` через 4-арг ctor, затем добавляет `Buffs` после возврата; `Bullet.cs:253-270`). Для загруженной из сейва whitelisted-пули, у которой `Range` зависит от баффа, в `OriginBox.MaxRange` попадает range без баффа, а ветка fallback (живой `GetValue`) недостижима из-за наличия entry → неверный falloff. Сценарий: сейв в середине боя с баффнутой railgun/laser-пулей, после загрузки дистанционный урон считается по заниженному/завышенному maxRange. Минимальный фикс: вычислять/кешировать `MaxRange` лениво при первом `BulletFalloff` (если `box.MaxRange<=0` — пересчитать и сохранить), origin хранить как сейчас. Риск: одна лишняя проверка на первый хит/кадр. Проверка: трасса кода (декомпиль + runtime); гипотеза о реальном buff-зависимом Range для whitelisted ID — не подтверждена данными.

2. [quickwin] [src/CosmoteerGlobalWar/CombatRuntime.cs:71-84] — `BulletDistance` не вызывается (`Select-String BulletDistance` в `src/` находит только определение) и дублирует fallback-логику. Минимальный фикс: удалить метод. Риск: нулевой. Проверка: поиск по исходнику.

## Проверено, проблем не подтверждено

- Sun cleanup (`ApplyGwSunHeat` + хвостовой проход по `_shipEffects`): только обнуление `Intensity/Points` без `End/PlayContinuous`; модификации словаря нет, только значений — безопасно для `ConditionalWeakTable` (итерация как в ванили `PlanetDoodad.cs:580`). Покрытие: корабли вне `queryRadius+WorldBoundingRadius`/не в симе гаснут; обработанные в текущем тике сбрасываются до raycast и накапливают заново.
- Fail-closed: `SunFixedUpdatePrefix` возвращает `false` только после подтверждённого GW (`isGw=true`), иначе `true`; `SunDraw/Minimap` в GW на исключении/нет правил `false`; `SunRenderCirclePostfix` в GW catch выставляет 30 км. Семантика Harmony prefix сохранена.
- `BulletCtorPostfix`: whitelist-gate, `Location/EffectScale` уже выставлены к концу 4-арг ctor (`Bullet.cs:198,208`); save ctor (`Bullet.cs:253`) идёт через этот же ctor.
- `Lazy<HashSet<ID<BulletRules>>>` с `ExecutionAndPublication`; без `ToString()` на хит/кадр. `ConditionalWeakTable` не итерируется.
- `SensorSightRadiusPostfix`: глобальный x4 без mode-gate — соответствует docs/правилам x4 global; побочки задокументированы.
- Тесты: regex с `\b` ловят неверные числа (напр. `7600` не матчится), блоки берутся по `OverrideIn`; `BulletFalloffIds.Count==15`, beam-overclock исключены, `BeamRangeT(NaN)==1` покрыт.
- Docs (`Tech_Combat.md`) согласованы с кодом по global sight, fail-closed, cleanup, MaxRange snapshot.

## Отложено/не повторялось

Не повторяю отложенное из `specs/019-stage7/bughunt-7.1-7.2/audit.md`: вложенный `DoEffect`/RMW Intensity (f^N), хорда homing railgun, сброс falloff после load, FPS у солнца, `PartHealthChangedPrefix` без gate, filler `heavy_grid`, отсутствие не-GW/вход-выход прогона в игре.

