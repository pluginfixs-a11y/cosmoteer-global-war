# Cosmoteer: Глобальная война

Мод для Cosmoteer 0.30.5a (YAML Mod Loader): лимиты мира и сверх-разгон с активным торможением.

## Что умеет

- Стена мира 2 000 000 м и снятие ванильного ограничения скорости.
- Сверх-разгон: зарядка 10 с, полёт на скорости x5 и выше (до x10 со сверх-двигателями), активное торможение, авто-торможение у точки назначения.
- Деталь «Сверх-двигатель» (`globalwar.super_engine`).
- Кнопка разгона в панели команд с короткой подсказкой; горячая клавиша K.
- Кооп 2-4: на Этапе 2, сейчас проверен только одиночный режим.

## Установка

1. Установите YAML Mod Loader по его README (winmm.dll, ModLoader, доверие DLL).
2. Скачайте `globalwar-0.1.0.zip` из раздела Releases и распакуйте в `Saved Games/Cosmoteer/<steam_id>/Mods/globalwar` так, чтобы внутри лежали `mod.rules`, `GlobalWar.dll`, `ships/`, `strings/`.
3. Включите мод `globalwar.cosmoteer_mod (0.1.0)` в меню модификаций.

## Сборка из исходников

Нужны .NET SDK 10, Cosmoteer 0.30.5a и ссылки на сборочные DLL игры, указанные в `src/CosmoteerGlobalWar/CosmoteerGlobalWar.csproj`.

```powershell
pwsh -File scripts/build.ps1
```

Результат собирается в `build/mod`. Скрипт `scripts/install-mod.ps1` устанавливает мод в локальный профиль владельца.

## Документация

- `AGENTS.md`: краткое состояние проекта и правила.
- `docs/Tech_Base.md`: числа, формулы, конфиг, что проверено и что нет.
- `docs/plans/roadmap.md`: план этапов.
- `docs/Cosmoteer_Global_War_Vision_v1.md`: видение.
