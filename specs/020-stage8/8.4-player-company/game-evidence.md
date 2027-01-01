# 8.4 (итерация 030): игровые улики (01.01.2027, `.test-run`, RU)

Сборка: `scripts\build.ps1` - 705/705 тестов (`Stage84Tests` 25 `[Fact]`), `SimHarness smoke ok`, `build.ps1` зелёный (лог `D:\Temp\gw84_build.log`). Временный dev-хук `gw-company` удалён до финальной сборки: в `src/` и обеих DLL (`build\mod\GlobalWar.dll`, `A_GlobalWarCore.dll`, поиск ASCII+UTF-16) вхождения `gw-company`, `COMPANY dev`, `CompanyScenario`, `gw-scene`, `DEV77`, `SCENE ` = 0 (лог `D:\Temp\gw84_final_smoke.log`).

## 1. Сценарий компании на Main-тест-сейве (требования 7, 9; DoD «сценарий сбора/отправки/грабежа, лог»)

- **Стенд:** `D:\Temp\gw84_company.ps1` (разовый вне репозитория), `.test-run/save` (`prepare-test-profile.ps1`), `--no-audio`; лог `D:\Temp\gw84_company.log` (архив `D:\Temp\longrun\gw84_company3.log`).
- **Ход (строки лога):**
  - `MODE START loaded=True mode=Observer seed=141296857001809201 schemaVersion=6 ... money=0` - старт на каноническом v5-сейве (миграция v5->v6, Observer money=0);
  - `COMPANY dev loaded forceRaid=true startDelaySec=3 money=100000`, `COMPANY dev force mode=Main money=100000 companyMoney=0`, `COMPANY dev init tick=43 mode=Main money=100000 playerMoney=100000` - переключение на Main-профиль с 100000 и адопция кошелька из `PlayerState.Money`;
  - `nearest pair from=20007 to=20100 dist=6829` (две живые A-станции);
  - `COMPANY op=assemble ok=true err= convoy=10076 amount=0 money=95495` - сборка 2 транспорта + 2 эскорта, списано 4505 (снаряжение по ценам `From`), состояние `Loading`;
  - `convoy=C10076 state=EnRoute tick=73 to=20045 pos=159489,155349 cargo=80 money=87680` - `PlanTrip` перепланировал `To` (20100 под угрозой, Q81), закупка 80 ед. по `BuyPrice` и операционные 80 (`D:\Temp\gw84_company.log`, около строк 1086-1088; `nudge leg=20045 dist=145382` - dev-хук телепортирует позицию к текущему плегу маршрута, перегон 145 км на 80 м/с занял бы ~30 мин);
  - грабёж: `forceRaid` (`PirateRaidChance=1`, `CargoLossFraction=0.5`, `ShipLossChance=0`) -> `robbed count=1 cargoLostUnits=40 cargoLostValue=320 eventsRobbed=1`, событие `STRAT event kind=ConvoyRobbed tick=74 robbed convoy=C10076 cause=transit cargo=40`; груз 80 -> 40, убыток в профиле компании (`CargoLostValue=320`);
  - прибытие: `state=Unloading tick=74` -> `state=Returning tick=104 ... money=64072`: `UnloadCompanyCargo` на станции `20045`, `income=288` (40 ед. по Q75), `arrived count=1 income=288 eventsArrived=1`, событие `ConvoyArrived tick=104 arrived convoy=C10076 station=20045 income=288`;
  - ручная торговля: `op=sell ok=true amount=92` (10 `ammo` со склада станции 20007), `op=buy ok=true amount=96.6` (10 `ammo` 20007 -> 20100), `op=status ... money=64067 income=380 expenses=5456 sent=1 arrived=1 lost=0 robbed=1 live=1`;
  - `COMPANY dev DONE tick=104 money=64067 playerMoney=64067 income=380 expenses=5456 sent=1 arrived=1 lost=0 robbed=1 cargoLostValue=320 shipLostValue=0` - кошелёк компании равен `PlayerState.Money`.
- **Скриншот сценария:** **отсутствует** (`D:\Temp\gw84_company.png` не создан): в скрипте сценария `Save-ScreenRect` по `Get-WindowBox` упал (`stream null` - окно свёрнуто/бокс пуст). Сцена подтверждена логом; финальный смоук ниже снимает монитор (`D:\Temp\gw84_final_smoke.png`). Повторить сценарий для скриншота после удаления dev-хука нельзя без возврата тестового хука.
- **Замечание по деньгам:** между тиками кошелёк компании адоптирует `PlayerState.Money`, поэтому в Main в него попадают и потоки NPC-коалиции A (8.2/8.3 `ApplyPlayerMoneyFromEconomy`): за 104 тика `money` ушёл 87680 -> 64072 в основном за счёт закупок NPC-конвоев A (собственный доход компании за рейс: `income=288` из разгрузки + 92 ручной продажи; `expenses=5456` = 4505 снаряжение + ~774 закупка груза + 80 операционные + 97 ручная покупка). Это существующая семантика «деньги Main = `PlayerState.Money`» (8.2), не новая утечка; в 50 ч `SimHarness` (без NPC-потоков на кошелёк) компания убыточна структурно (покупка `BuyPrice=+5%`, продажа Q75, операционные 20/корабль).

## 2. Финальный смоук без хука (канонический v5-сейв, Observer)

- **Скрипт:** `D:\Temp\gw84_smoke.ps1` (канонический `D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame`, `prepare-test-profile.ps1`, `gw-company.json`/`gw-scene.json` отсутствуют, `--no-audio`, скриншот монитора 1920x1080).
- **Лог `D:\Temp\gw84_final_smoke.log`:** `PATCHES applied=30 failed=0`, `BOOT ok: all required patches applied`, `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded: schemaVersion=6 seed=141296857001809201 difficulty=NormalPlus worldRadius=425000 playMode=Observer ... money=0 reputation=0 shipSlots=1`, `STRAT adopt tagged=83 stale=0`, `RADAR reset loaded=true tuning ranges=30/45/55/60 mode=O passive=Shift+O`, `MODE START loaded=True mode=Observer ... schemaVersion=6 ... money=0`. `COMPANY`-строк 0, `SCENE`-строк 0, исключений/ошибок 0.
- **Скриншот:** `D:\Temp\gw84_final_smoke.png` 1097842 Б, 1920x1080 (монитор `DISPLAY1`).
- **DLL (`build\mod`):** `GlobalWar.dll` 441344 Б SHA256 `3BB5FBAF799B28505643E0A628F528BA9C62EA4792368C82B2195FF82EAD74AF`, `A_GlobalWarCore.dll` 388096 Б SHA256 `CCE45F3A06E523A261D9625DD9D536274C97DA4A6B7018B03536761A94259F98`.

## 3. Что не проверено в игре

- Скриншот сценария компании (см. выше); повторный прогон сценария с хуком не делался.
- MP-гейт команды (`not-main` при `NetManager.IsMultiplayer`) - код и юнит-уровень `CompanyMoneyRules` (в тестах нет `GameRoot`), в игре не проверялся.
- Ручная торговля через будущий UI (9/12) - контракт `CompanyCommandRunner` проверен API-вызовом сценария.
