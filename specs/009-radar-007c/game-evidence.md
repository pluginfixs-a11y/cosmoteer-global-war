# 007c: игровые улики (27.12.2026, `.test-run`, RU 1920x1080 Dpi125)

Сборка: `scripts\build.ps1` 229/229 (в игре проверялась сборка 225/225, затем добавлены 2 теста), `PATCHES applied=18 failed=0`. Временный хук `RadarDevHooks.cs` (4 вражеских Enforcer по 5 км + junk Falconet `PlayerIndex=-3`) включался файлом `radar-dev.txt`, после проверки удалён из дерева и профиля, чистая пересборка без хука (`RadarDevHooks|radar-dev` в `src` = 0).

## Лог `.test-run` (сценарий с хуком, 11:37-11:39)

```
11:37:47.419 RADAR dev spawned enemies=4 junk=1 at own=57602,37082
11:37:47.453 RADAR init observer=player:0 best=ship:126EE4F3 name="Enforcer" blocks=2 range=45km mode=Cone entities=603
11:39:03.367 RADAR contact key=ship:BA3E69A4 kind=Wreck state=BearingOnly identity=Unknown range=0km speed=0 revealed=0
11:39:03.471 RADAR contact key=ship:BA3E69A4 kind=Wreck state=BearingOnly identity=Neutral range=0km speed=0 revealed=0
11:39:05.423 RADAR rwr source=ship:9FBE31DD state=Illuminated bearing=54
11:39:05.423 RADAR rwr source=ship:EA767532 state=Illuminated bearing=110
11:39:05.423 RADAR rwr source=station:20201 state=Illuminated bearing=165
11:39:11.917 RADAR contact key=ship:CD86B227 kind=Ship state=Tracked identity=Enemy range=31.8km speed=4 revealed=1
11:39:11.917 RADAR contact key=ship:702FF059 kind=Ship state=Tracked identity=Enemy range=5.3km speed=0 revealed=1
11:39:11.917 RADAR contact key=ship:BA3E69A4 kind=Wreck state=Tracked identity=Neutral range=0.4km speed=1 revealed=1
11:39:11.917 RADAR rwr source=ship:9FBE31DD state=Detected bearing=54
11:39:14.296 RADAR rwr source=ship:9FBE31DD state=Locking bearing=54
11:39:34.938 RADAR tick ms avg=2.429 p99=21.458 max=24.163 n=300 contacts=8 rwr=4 entities=603
11:39:42.380 RADAR mode ship=ship:126EE4F3 mode=Hemisphere range=38.3km
11:39:43.043 RADAR passive ship=ship:126EE4F3 on=1
11:39:43.714 RADAR passive ship=ship:126EE4F3 on=0
```

Клик по месту панели в редакторе корабля (после `B`) новых строк `RADAR mode`/`RADAR passive` не дал. Ошибок `Exception`/`RADAR ... error`/`BLOCKER` в логе нет.

## Скриншоты (временные, `D:\Temp\c3_full.png`, `c4_zoom.png`, `c5_editor.png`)

- Панель радара над миникартой: кнопки «Конус»/«Активен», серый круг, зелёный силуэт Enforcer, точки контактов с дистанциями 4.6/27/28 км.
- Оверлей при отдалении: один сектор/луч FOV (второй луч -14° отсутствует), красные точки контактов на 28-31 км и 5.3 км, серый обломок у корабля, красные дуги СПО вокруг корабля и на миникарте.
- Редактор корабля (`B`): панель радара, миникарта и дуги СПО скрыты.
- Живой лог владельца до 007c (установленная 007b, 10:47-11:10): `RADAR init ... name="Model-S" blocks=0 range=5km`, `rwr=0` во всех `RADAR tick ms`, ноль `RADAR mode`/`RADAR passive` - воспроизведены причины багов СПО и кнопок.

## Не проверено

Кабинный `Model-S` (кнопка пассива/неактивный режим) в игре - Core-тесты; покраска/экипаж/ресурсы отдельными скриншотами (тот же предикат `HasOpenToolbox`, что и редактор); убийство настоящего корабля в бою (удаление контакта - Core-тест `Step_MissingTarget_RemovesContactImmediately`, junk - лог игры через хук); `STRAT shiplost reason=junk` в живом бою; 1280x720 Dpi100/150 и EN; QuickSave/Load после 007c; туман/шторм; MP; 300k/600k.
