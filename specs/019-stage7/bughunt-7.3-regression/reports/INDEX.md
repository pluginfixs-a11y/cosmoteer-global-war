# INDEX: регрессионный багхант 7.3 + критичные участки (30.12.2026)

База: `365d4bb`. 4 агента на `opencode-go/iceman-contributor-free` (бесплатная). Отчёты в этом каталоге.

| ID | модель | область | severity | суть | path:line | проверка | решение |
|---|---|---|---|---|---|---|---|
| R01 | iceman-02 | 7.4 station-LOD | major | mark-destroy после unbind/strip проглатывает ошибку -> запись жива, возможен дубль | `src/CosmoteerGlobalWar/Strategy/StationLod.cs:251-270` | подтверждено кодом | починено helper'ом |
| R02 | iceman-02 | 7.4 station-LOD | major | нулевой HP: mark-destroy без catch после unbind -> зомби | `StationLod.cs:290-295` | подтверждено кодом | починено helper'ом |
| R03 | iceman-02 | 7.4 station-LOD | minor | внешний `Health<=0 && DestroyedAtTick==0`: despawn без пометки гибели | `StationLod.cs:236-241` | подтверждено кодом | починено helper'ом |
| R04 | iceman-02 | 7.4 station-LOD | minor | adopt junk: ошибка mark проглатывается, тег снимается | `StationLod.cs:139-150` | подтверждено кодом | починено helper'ом |
| R05 | iceman-02 | 7.4 station-LOD | minor | NaN `record.Health` не лечится | `StationLod.cs:278-289` | подтверждено кодом | починено: нормализация + LastHealth |
| R06 | iceman-03 | hot paths | minor | `Reset()` не осушает `_invalidations` | `src/CosmoteerGlobalWar/Radar/RadarRuntime.cs:42,189-197,480-520` | подтверждено кодом | починено |
| R07 | iceman-03 | hot paths | quickwin | `CollectBytesRecords` аллоцирует HashSet каждый prune | `src/CosmoteerGlobalWar/Strategy/StrategyRuntime.cs:2638-2642` | подтверждено кодом | починено: scratch |
| R08 | iceman-04 | patches | minor | ThreadStatic `_rayLocalStart/_rayLocalEnd` не сбрасываются в finally | `src/CosmoteerGlobalWar/CombatPatches.cs:274-276` | подтверждено кодом | починено |
| R09 | iceman-04 | boost | nit | двойной human-лог отмены заряда уроном | `src/CosmoteerGlobalWar/BoostManager.cs:850-856` | подтверждено кодом | починено: явный лог убран |
| R10 | iceman-04 | patches | hypothesis | crew-kill после early return при отключённых raycast | `CombatPatches.cs:139-146` | отклонено: ванилла `PlanetDoodad.cs:621-629` возвращается там же | не дефект |
| R11 | iceman-01 | 7.3 giant | minor | `AdoptExisting` без guard на `Rules`/`WorldCenter` | `src/CosmoteerGlobalWar/World/AsteroidFieldLod.cs:816` | подтверждено кодом | починено: guard + try/catch + cleanup в catch |
| R12 | iceman-01 | 7.3 giant | minor | MP fallback не проверяет version tag/`IsAsteroid` | `src/CosmoteerGlobalWar/World/WorldSpawner.cs:182` | подтверждено кодом | починено |
| R13 | iceman-01 | 7.3 giant | nit | комментарий «inside field» неверен для малых полей | `src/GlobalWar.Core/Strategy/StrategyInitializer.cs:276` | подтверждено кодом | починено: комментарий |

Итого: 13 находок (подтверждено 12, отклонено 1); blocker 0, major 2, minor 7, quickwin 1, nit 2, hypothesis 1. Все подтверждённые починены (R01-R09, R11-R13); R10 отклонён (ванилла возвращается там же). Плюс 1 minor финального `reviewer` (cleanup в catch `AdoptExisting`) починен. План: `../plan.md`, аудит: `../audit.md`.
