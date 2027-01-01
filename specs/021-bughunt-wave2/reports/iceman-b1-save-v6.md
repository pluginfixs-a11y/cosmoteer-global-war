# Bughunt 036 — iceman-b1 — save v6 / migrations / validation / determinism

Область: `src/CosmoteerGlobalWar/GlobalWarState.cs` (Save/Load/Validate/Migrate/Normalize), `src/CosmoteerGlobalWar/GlobalWarModeManager.cs` (save/load путь), `src/GlobalWar.Core/Strategy/StrategyHash.cs`, `StrategyProtocol.cs`, `StrategyInitializer.cs`, `StrategyRecords.cs`, `Company/CompanyTypes.cs`, тесты `GlobalWarStateTests.cs`.
Проверено: чтение кода + `rg`/Select-String по ключевым путям. Тесты/сборка не запускались (read-only аудит).

## Находки

[major] [src/CosmoteerGlobalWar/GlobalWarState.cs:1789-1808] — v6-сейв 8.1–8.3 (до 8.4, схема та же v6) без поля `strategy.company` на загрузке не бэкфиллится: после десериализации вызываются только `NormalizeEconomyV6` и `NormalizeWrecksV6`/tunnel backfill, а `NormalizeStage8` выполняется только в миграции v5->v6 (1296-1428). STJ даёт дефолт `Company = new CompanyState()` (`StrategyRecords.cs:281`, `CompanyTypes.cs:8`, `Money=0`). `ValidateState` запрещает non-Main деньги (180-185), но Main с `Company.Money==0` пропускает.
→ Сценарий: игрок Main грузит валидный v6-сейв эпохи 8.1–8.3 в 8.4+; загрузка проходит, но кошелёк компании молча обнуляется (потеря прогресса). Observer/DevShow не затронуты (0 и так валиден).
→ Минимальный фикс: при чтении v6 (без миграции) детектировать отсутствие `company` в JSON (`root.strategy.company`) и после десериализации восстановить `new CompanyState { Money = isMain ? tuning.CompanyStartMoney : 0 }` (аналогично 1296-1299), не трогая существующий company. Для уже сломанного Main-сейва нужен явный ручной/однократный backfill по признаку «company отсутствовал».
→ Риск фикса: можно ошибочно выдать деньги уже обнулённому Main-сейву, где company был, но Money стал 0 легально; поэтому якориться на отсутствие поля в JSON, а не на `Money==0`.
→ Проверка: код (факт) | гипотеза о наличии таких сейвов в дикой природе.

[major] [src/CosmoteerGlobalWar/GlobalWarState.cs:1773-1790] — T12-нормализация для legacy DevShow/до-v4 обнуляет только `Profile.Money`, но не `Strategy.Company.Money`; при этом `ValidateState` требует `strategy.company.money == 0` для любого non-Main (180-185).
→ Сценарий: DevShow v6 (или legacy) сейв, где `company.money != 0` (старое сохранение/ручная правка), но профиль уже нормализован/нулевой — загрузка падает `InvalidDataException("...strategy.company.money must be 0...")`, сейв не открыть.
→ Минимальный фикс: в том же условии (`playMode != Main && (version < 4 || playMode == DevShow)`) обнулить и `state.Strategy.Company.Money` (независимо от `Profile`), не трогая Observer v4+ с ненулевым company (он должен остаться reject как сейчас).
→ Риск фикса: низкий, симметрия с уже существующей нормализацией профиля; важно не расширить на Observer v4+.
→ Проверка: код (факт).

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:760-845, 1691-1705] — `ValidateWrecks` делает ранний `return` при `Wrecks == null` (760-765), пропуская проверки `NextWreckId` и консервации wreck-счётчиков (836-845). `Serialize` доверяет `ValidateState` (1691-1705), поэтому состояние с `Wrecks=null`, плохим `NextWreckId`/счётчиками может быть сериализовано; при загрузке `NormalizeWrecksV6` восстановит список/NextWreckId, но не чинит консервацию, и `ValidateState` уже отклонит сейв.
→ Сценарий: вручную собранное/повреждённое in-memory состояние с null wrecks проходит Serialize, но полученный сейв не грузится (самоповреждающий round-trip).
→ Минимальный фикс: при `Wrecks == null` не выходить молча, а валидировать хотя бы `NextWreckId>0` и консистентность счётчиков для «нет активных wrecks», либо считать null недопустимым для текущей v6.
→ Риск фикса: может ужесточить приём старых/нестандартных состояний; безопаснее совместить с нормализацией в Serialize/CloneForSave.
→ Проверка: код (факт), reachability через обычный CreateNew/Deserialize низкая (Deserialize всегда нормализует wrecks на 1792-1795) — гипотеза для реального удара.

[minor] [src/CosmoteerGlobalWar/GlobalWarState.cs:836-844] — `NormalizeWrecksV6` при `maxId == int.MaxValue` ставит `NextWreckId = int.MaxValue` (836-839), но `ValidateWrecks` затем отвергает `NextWreckId <= maxId` (841-843). Граница int.MaxValue не нормализуется в валидное состояние.
→ Сценарий: искусственный/повреждённый сейв с wreck id = int.MaxValue не чинится нормализацией и не проходит валидацию.
→ Минимальный фикс: отдельная ветка для насыщения id-пространства (явный reject с понятной ошибкой) или безопасный сдвиг/перепаковка id (дороже).
→ Риск фикса: низкий по вероятности, но любая перепаковка id затронет ссылки/детерминизм.
→ Проверка: код (факт), крайний случай.

## Не найдено / не подтверждено
- `StrategyHash.Compute` детерминирован (канонический JSON + FNV-1a по UTF-8, sorted dict для cargo/reputation/stats) — явных нестабильных сортировок в этом пути не увидел.
- `Migrate v1->v5` выглядят линейно и покрыты `GlobalWarStateTests` (v1..v6 round-trip/миграции есть).
- `GlobalWarModeManager` save/load: WriteTo берёт `EnsureSaveJson()`, PrepareStrategySaveCache fail-closed + `InvalidateSaveCache` — явной потери предыдущего снимка не видно.
- Не проверял: реальные 8.1–8.3 сейв-файлы на диске, фактический STJ-поведение на всех целевых платформах, рантайм StrategyRuntime/CloneForSave вне чтения.