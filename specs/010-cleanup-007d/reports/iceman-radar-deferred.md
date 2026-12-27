# Radar deferred / bugs (007c+), read-only audit

Scope: `src/CosmoteerGlobalWar/Radar/*`, `src/GlobalWar.Core/Radar/*`, docs/specs 007a-c. Code not changed.

## Недоделанные механики (оценка объёма)
- Свои станции/вышки как источники контактов (отклонение 007a): `RadarRuntime.cs:408-415` принудительно `IsObserverOwn=false`, `Step` освещает только `IsObserverOwn` (`RadarSystem.cs:118`). Объём M: включить own static sources + фильтр фракции/видимости, но нужен анти-спам 104 станций (лимит/агрегация), иначе панель/лог засорятся как в 007a.
- Лок игрока в UI/оружии: Core API есть (`RadarSystem.cs:441` `TryTogglePlayerLock`, слоты/проверки), UI/хоткей/вызов нигде нет (`rg TryTogglePlayerLock` = только определение). Объём S-M: кнопка/хоткей + выбор цели; интеграция с оружием/ИИ/ракетами - L (007b+).
- Ложные контакты: `RadarTuning.FalseContactChance` (`RadarTuning.cs:71`) не используется нигде. Объём S удалить/спрятать, M реализовать (детерминированный спавн/жизнь, UI-метка, тесты).
- Live-дистанция подпись/карточка: панель считает дальность от живого корабля к `ContactWorldPosition` (`RadarGui.cs:486-501`), оверлей-подпись и карточка берут `contact.RangeMeters` снимка (`RadarGui.cs:854-856,1152-1153`). Объём S: общий helper «дальность к world-point при наличии снимка».
- Клик по offscreen-маркеру: `TryGetContactPos` клампит к краю (`RadarGui.cs:1118-1125`), но выбор отбрасывает `!onScreen` (`RadarGui.cs:273-275`). Объём S: разрешить выбор offscreen/клик по шеврону.
- Remap выбора на соседний корабль того же `RecordKey`: remap только `fleet:`/`convoy:` (`RadarRuntime.cs:598-614`), миграция в Core берёт первый ship с RecordKey (`RadarSystem.cs:151-160`). Объём S-M.
- Звуки/настройки Radar/кооп API/реакция ИИ-автобоя: нет кода/ассетов; объём L-XL (звук - согласование с владельцем по ответу 28; кооп - per-player observer; ИИ/автобой - этап 6/7).

## Quick wins
- S | `RadarGui.cs:273-275` | Offscreen контакт не выбирается (`!onScreen`), хотя рисуется шеврон. | Убрать `!onScreen` из условия выбора или выбирать по клампнутой точке отдельно от отрисовки.
- S | `RadarGui.cs:854-856,1152-1153` + `RadarRuntime.cs` нет | Карточка/оверлей показывают снимковую дальность, панель - живую. | Считать дальность от `LiveOwnPosition` до `ContactWorldPosition` когда есть снимок; fallback `RangeMeters`.
- S | `RadarTuning.cs:71` | `FalseContactChance` мёртвый конфиг (не читается). | Удалить или пометить deferred и не показывать как рабочий; реализовывать только с детерминированным тестом.
- S | `RadarSystem.cs:441` | `TryTogglePlayerLock` есть, но не подключён к GUI/хоткею. | Добавить хоткей/клик по карточке с логом причины; оружие не трогать.
- S | `RadarRuntime.cs:747-749,894` | `_recordMaterializedCache` заполняется, но не используется. | Удалить поле/параметр или использовать для диагностики.

## Баги / краевые случаи
- minor | `RadarRuntime.cs:188-197,816-828` | При rewind времени очищаются `_recordPositions/_farLastTime`, но `_farRecords/_farTick` остаются; `UpdateFarRecords` возвращается по тому же `strategy.Tick` и оставляет старые позиции/скорости дальних отметок до смены тика. | При rewind сбрасывать `_farStrategy/_farTick` или форсировать rebuild.
- minor | `RadarRuntime.cs:166-170,188-197` | `_enabled/_disabledLogged/_strategyMaterialized` не сбрасываются в `OnGameStarting`; после MP-сессии возможны stale состояние/словарь до первого шага. | Сбросить `_enabled=false`, `_disabledLogged=false`, `_strategyMaterialized = empty`.
- minor | `RadarGui.cs:1023` | RWR alpha клампится `minAlpha>=0.75` кодом, хотя `RWRMinAlpha` валиден 0..1 и doc фиксирует «alpha >= 0.75» как трактовку. | Синхронизировать код/валидацию/док (выбрать одно правило).
- minor | `RadarSystem.cs:400-438` | Player lock (`TryTogglePlayerLock`/`UpdatePlayerLocks`) не учитывает `LockStartDelaySeconds`, а enemy RWR lock учитывает (`TrackSeconds + LockStartDelaySeconds`). | Добавить задержку/прогресс-ворота или задокументировать отличие.
- minor | `RadarView.cs:37-41` | `PanelPosition(contact,tuning,time,...)` не использует `tuning/time` (мёртвые параметры). | Удалить параметры или использовать для единой модели позиции.
- nit | `RadarGui.cs:1064-1086` | Миникарта RWR берёт `Minimap._minimapWorldRect` reflection каждый кадр; boxed struct + try/catch на кадр. | Кэшировать FieldInfo уже ок; можно кэшировать делегат/проверять null раз.
- nit | `RadarGui.cs:206-213` | `UpdateVisibility` гасит overlay по `visible`, но panel по `visible && minimap.SelfActive` (дублирует условие ShouldShowRadar). | Выровнять условие для ясности.
- info | `StrategyRuntime.cs:394` | `record missing` в `_failedMaterializations` - вне радара, уже в 007c audit/007d backlog. | Не трогать в radar-фиксе; чинить в strategy-runtime области.
