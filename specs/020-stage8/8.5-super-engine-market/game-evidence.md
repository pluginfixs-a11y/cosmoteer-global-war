# 8.5 (итерация 031): игровые улики `.test-run`

Дата: 01.01.2027. Профиль: `.test-run` (канонический v5-сейв `D:\Temp\gw77_canonical_Quick-Save_2026-12-31_03-08-02.savedgame`), запуск `--rootsavepath ...\.test-run\save --rootcachepath ...\.test-run\cache --no-audio`, мод `PATCHES applied=30 failed=0`.

## 1. Сценарий Q125/Q118 с временным dev-хуком (`MarketScenario`, удалён)

Скрипт: `D:\Temp\gw85_market.ps1`, хук `gw-market.json` (`forceMain:true`, `money:100000`, `steps:22`). Лог: `D:\Temp\gw85_market.log`, скриншот монитора `DISPLAY1`: `D:\Temp\gw85_market.png` (1920x1080).

Факты из лога (05:29:34 загрузка сейва, 05:29:53-05:30:07 шаги):

| шаг | факт в логе |
|---|---|
| load | `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded: schemaVersion=6 ... playMode=Observer ... money=0`, `STRAT adopt tagged=83 stale=0` |
| forceMain | `MARKET dev step=forcemain ok=true money=100000` |
| станции A | `station id=20000 kind=Hub faction=0`, `20002 Shipyard`, `20003.. Station` (хук выбрал 20000) |
| Early, rep 0 | `COMPANY market phase=Early super_engine=25000 available=false reason=early-phase goods=7`; `COMPANY op=buy-engine ok=false err=early-phase ... money=100000` |
| Middle, rep 0 | `COMPANY market phase=Middle super_engine=25000 available=false reason=low-reputation goods=10`; `COMPANY op=buy-engine ok=false err=low-reputation` |
| Middle, rep 25 | `COMPANY market phase=Middle super_engine=25000 available=true reason=ok goods=10`; `COMPANY op=buy-engine ok=true amount=25000 money=75000`; `MARKET dev step=buyengine ... owned=1` |
| сборка конвоя | `COMPANY op=assemble ok=true convoy=10076 money=70868`; `MARKET dev step=assembleengine from=20000 to=20001 ok=true convoy=10076 superEngine=true owned=0 money=70868` |
| rep 0 -> отказ | `COMPANY op=buy-engine ok=false err=low-reputation ... money=70868` |
| rep 25 -> продажа | `COMPANY op=buy-engine ok=true amount=25000 money=45868`; `COMPANY op=sell-engine ok=true amount=12500 money=58368`; `owned=0` |
| rep 0 -> продажа | `COMPANY op=sell-engine ok=false err=low-reputation` |
| status | `COMPANY op=status ok=true ... money=58368 income=12500 expenses=4132 sent=1 arrived=0 lost=0 robbed=0 live=1 owned=0` |
| конец | `MARKET dev DONE` |

## 2. Финальный смоук без хука (финальные DLL)

Скрипт: `D:\Temp\gw85_smoke.ps1`; `gw-market.json`/`gw-company.json`/`gw-scene.json` в профиле отсутствуют. Лог: `D:\Temp\gw85_final_smoke.log`, скриншот: `D:\Temp\gw85_final_smoke.png`.

- `PATCHES applied=30 failed=0`, `BOOT ok: all required patches applied`.
- `STATE migrated v5->v6 world=kept strategy=backfill economy=init spawn=true`, `MODE loaded: schemaVersion=6 ... playMode=Observer ... money=0`, `STRAT adopt tagged=83 stale=0`, `RADAR reset`, `MODE START loaded=True mode=Observer`.
- `MARKET`-строк 0, `COMPANY`-строк 0, `SCENE`-строк 0; исключений/ошибок 0.
- DLL (ASCII+UTF-16): `gw-market=0 MARKET dev=0 MarketScenario=0 TrySetMainMoneyForDev=0 gw-company=0 COMPANY dev=0 CompanyScenario=0 gw-scene=0 DEV77=0 SCENE =0` для `GlobalWar.dll` и `A_GlobalWarCore.dll`.
- Размеры/SHA256 финальных DLL (после пост-кодовых фиксов, смоук повторён): `GlobalWar.dll` 447488 Б `0F8E5A53CF4CC45054F1426ED23FA1ACF0913D8316E716184791DB80609E31CE`, `A_GlobalWarCore.dll` 401920 Б `121793EF0D8AA6207853040190A10328A147D538B75A83A6B0988A673BDA9E60` (до фиксов было 446976/401408 Б `FB80A744...`/`DED4CE37...`).

Не проверено в игре: реальный UI магазина/кнопки (этап 9/12), физический разгон материализованного конвоя со сверх-двигателем (7.1 `BoostManager`, не менялся), QuickSave/Load после 8.5 полей в живом профиле (roundtrip покрыт тестом 13).
