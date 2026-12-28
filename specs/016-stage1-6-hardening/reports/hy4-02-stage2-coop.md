# hy4-02: багхант этапа 2 (кооп/MP, G1), итерация 016 (28.12.2026)

Read-only, исходники HEAD `075a85c` + декомпил `D:\Temp\decomp\cosmoteer`. Самопроверка: 1 вложенный reviewer (read-only, абсолютные пути + выводы), подтвердил F1/F2/F3/F6/F7, опроверг nullable payload из сети и практический риск от disconnected-ввода, добавил живое применение конфига в MP.

## F1. blocker — регрессия G1: разгон в Career/Creative (SP и MP) полностью мёртв
`src/CosmoteerGlobalWar/BoostPatches.cs:228-234`, `BoostGui.cs:62,197-220`, `BoostNetwork.cs:74-87`, коммит `b0adaa6` (007d).
Сценарий: в Career/Creative нажать K или кнопку разгона → `MPBoostInput` не проходит `AllowMPInput` (postfix требует `GlobalWarGameModeManager`), `HandleToggle` не вызывается ни локально, ни на пирах; G1 проходил 25.12.2026 в Career/Creative на 14 патчах с глобальным `AllowMPInput`.
Риск: принятый транспорт этапа 2 сломан на текущей сборке; в SP Career/Creative разгон не включается вообще (`BaseSPManager.cs:87`); входа в MP для `GlobalWarGameModeManager` нет (`MPGameModeConfig` отсутствует, `docs/Tech_Mode.md:23` → этап 13).
Фикс: вернуть `AllowMPInput` для `MPBoostInput` в Career/Creative (оставив GW-only `MPStrategyInputV1`/`MPNewShipInput`) либо ограничить установку кнопки `BoostGui` одним `GlobalWarGameModeManager` и явно перевести G1-проверку на этап 13. Риск: первый вариант отменяет решение 007d «не вмешиваться в ванильные режимы», второй признаёт регрессию G1; выбор меняет принятое поведение → не решать молча.

## F2. major — нет защиты от расхождения локального конфига в MP (детерминизм буста)
`ModEntry.cs:24,46-75,90`, `GlobalWarSettingsGui.cs:237-242`, `GlobalWarModeManager.cs:465`, `BoostNetwork.cs:15-27,85-86`, `BoostManager.cs:117-134,793-807`.
Сценарий: два клиента с разным `globalwar.json` (`Boost.*`, `Limits.*`) или живая смена настроек одним игроком через вкладку настроек в MP → `MPBoostInput` несёт только ID кораблей, множитель drag/recovery считается из локального `Cfg`, `GetCurrentGameSettingsTab` и `ApplyLiveConfig` MP-гарда не имеют.
Риск: тихая дивергенция физики и desync; `IntegrityHash` конфиг не покрывает; G1 требует отсутствия desync на 2 ПК.
Фикс: запретить живое применение `Boost`/`Limits` в MP (`ApplyDraft` read-only) и включить hash boost-тюнинга в `GWBoostV1` с reject при несовпадении. Риск: смена формата payload несовместима со старыми клиентами (в границах одной версии мода обновляются оба); part-запрет настроек в MP безопасен и ломает только текущую возможность менять конфиг на ходу.

## F3. major — G1 DoD документально не закрыт на текущей сборке
`docs/Tech_Coop.md:3,15,21,48,50-61`, `docs/plans/roadmap.md:108`.
Сценарий: чеклист требует `PATCHES applied=14 failed=0`, `LIMIT config worldRadius=2000000`, `GUI installed for CareerGameModeManager`; текущая сборка даёт 18 патчей и дефолт 425 000 (`GlobalWarState.cs:60`), а протокол G1 заполнен только по хост-логу 25.12.2026 (лог клиента, канал подключения и desync в игровых логах отсутствуют).
Риск: этап 2 может быть оценён проверенным на 2 ПК, хотя после 007d/014/015 MP не прогонялся; числа в чеклисте не воспроизводятся.
Фикс: пометить G1 «подтверждён владельцем на 14 патчах; на 18 не проверялся», обновить чеклист и список непроверенных пунктов в scorecard. Риск: только документация.

## F4. minor — неполная проверка отправителя/авторитета в кастомных MPInput
`src/CosmoteerGlobalWar/BoostPatches.cs:211-217,228-234`, `Strategy\MPStrategyInputV1.cs:40-73`, `BoostNetwork.cs:35`.
Сценарий: postfix `AllowMPInput` не проверяет `sourcePlayerIndex`/`sourcePlayerID`; `MPStrategyInputV1` не проверяет `TryGetHumanPlayerIndex(playerID) == playerIndex`, `Seq >= 0` и `StrategyAuthority.CanApply` (в этапах 5/13 это no-op); `TryGetHumanPlayerIndex` резолвит отключённых, но в живой игре `MPPlayerLeftInput` (`BaseMPManager.cs:137-140,184-196`) блокирует новые тики после ухода, так что риск ограничен replay/тем же тиком.
Риск: при реализации этапа 13 хост-авторитет не подкреплён на входе; отложенный ввод в replay.
Фикс: проверять `sourcePlayerIndex >= 0` и живой playerID в `AllowMPInput`, добавить `TryGetHumanPlayerIndex` + `Seq>=0` в `MPStrategyInputV1`. Риск: низкий, сверить с ванильным replay.

## F5. quickwin — тихие отказы и дубли ID в `MPBoostInput`
`src/CosmoteerGlobalWar/BoostNetwork.cs:31-33,45-52,54-68`.
Сценарий: длинный/битый/пустой payload или повторяющиеся ID (до 256) → возврат без лога либо 256 переключений одного корабля за тик. Null payload из сети невозможен (`BinarySerializer.cs:113-116`), но `string.IsNullOrEmpty` полезен как guard.
Риск: нет `BOOST net rejected` в логе для диагностики G1 (`Tech_Coop.md:23`), спам-переключения фаз.
Фикс: `LogOnce("BOOST net rejected reason=...")` во всех ветках + `ids.Distinct()` в `Execute`. Риск: только объём лога при атаке.

## F6. quickwin — нулевое юнит-покрытие сетевых Input-ов этапа 2
`tests\GlobalWar.Tests\GlobalWar.Tests.csproj:15-21`; `src\GlobalWar.Core\Strategy\StrategyProtocol.cs:106-176`, `tests\GlobalWar.Tests\StrategyTests.cs:1162-1195`.
Сценарий: `BoostNetwork.cs`, `MPStrategyInputV1.cs`, `BoostPatches.cs`, `GlobalWarModeManager.cs` не компилируются в тесты; покрыт только Core-протокол.
Фикс: вынести чистые проверки (лимит/парсинг `uint[]`, whitelist `MessageType`, `Seq>=0`) в Core или test-linked файлы + xUnit на битые/дубли payload-ы. Риск: рефакторинг без изменения игрового поведения.

## Проверено в исходнике и не отнесено к дефектам
- `GlobalWarModeManager.cs:228-249`: `MPUpdateShipInput`/`MPUpdatePaintInput` разрешены (ванильный `Execute` проверяет `IsCommandableBy`), `MPNewShipInput` SP-only; `StrategyRuntime.cs:186,229` и `RadarRuntime.cs:299` гейтят MP через `IsMultiplayer`, `NetManager==null` = SP.
- `StrategyProtocol.cs` / `StrategyTests.cs:343-365,1162-1195`: контракт `snapshot/delta/ack/reject`, `StrategyAuthority` и тесты согласованы; полная синхронизация и delta этапа 6 полей — этап 13 (`specs/012-stage6/audit.md:59,75`).
- Документально не проверено на 2 ПК: синхронность фаз/авто-торможения/срыва зарядки уроном на клиенте, клиентские `PATCHES`/`GUI installed`, канал подключения, desync в игровых логах, `LIMIT SPEED>600` и `>100 км` в MP. Не выдавать за проверенное.
