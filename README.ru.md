**Язык:** [English](README.md) | Русский

# PhasmoModManager

Мод-менеджер для **Phasmophobia** на **MelonLoader**, выполненный в стиле игрового журнала. Показывает список всех загруженных модов и плагинов и позволяет менять их настройки прямо из игры без сторонних зависимостей.

## Целевые версии

- **Игра:** Phasmophobia (`0.21.1.0`, Unity `6000.0.71f1`, IL2CPP)
- **Загрузчик модов:** MelonLoader `v0.7.2` (Open-Beta, `net6`)
- **Целевой фреймворк:** `net6.0`
- **SDK для сборки:** .NET SDK 6.0 / 8.0 (проверено на .NET SDK `8.0.428`)

## Возможности

- Добавляет кнопку **Mods** в `PauseMenuController.mainMenu` (клонирует стиль, шрифт и спрайты родной кнопки паузы, отключает локализацию на клоне).
- Отображает все загруженные моды (`MelonMod`) и плагины (`MelonPlugin`) с автором и версией.
- Показывает и сохраняет настройки модов из `MelonPreferences` (`bool`, `int`, `float`, `enum`).
- Хоткеи:
  - `F10` — открыть/закрыть окно менеджера
  - `Esc` — закрыть окно
  - `F9` — сохранить дамп активных Canvas UI в `UserData/ModManager_UIDump.txt`

## Сборка

### Требования

1. Установленный **MelonLoader 0.7.2** в папке с игрой Phasmophobia.
2. Игра должна быть запущена хотя бы один раз с MelonLoader, чтобы сгенерировались папки:
   - `MelonLoader/net6/` (`MelonLoader.dll`, `0Harmony.dll`, `Il2CppInterop.Runtime.dll`)
   - `MelonLoader/Il2CppAssemblies/` (`Assembly-CSharp.dll`, `Il2Cppmscorlib.dll`, модули Unity и `Unity.TextMeshPro.dll`)
3. Установленный **.NET SDK** (например, 8.0).

### Команда сборки

По умолчанию в [PhasmoModManager.csproj](PhasmoModManager.csproj) указан путь `C:\Program Files (x86)\Steam\steamapps\common\Phasmophobia`. Если игра установлена в другом месте, передайте параметр `PhasmoPath`:

```powershell
dotnet build -c Release -p:PhasmoPath="D:\SteamLibrary\steamapps\common\Phasmophobia"
```

После успешной сборки `PhasmoModManager.dll` автоматически копируется в `<PhasmoPath>\Mods\` (если эта папка существует).

## Документация для разработчиков модов

Подробное описание стандарта настроек `#mm`, сопоставления категорий, поддерживаемых типов и примеров кода вынесено на вики-страницы:

- [GitHub Wiki (Русский)](https://github.com/PadhiyDyx/Phasmphobia-Mods-Settings-MelonLoader/wiki/Home-RU)
- [GitHub Wiki (English)](https://github.com/PadhiyDyx/Phasmphobia-Mods-Settings-MelonLoader/wiki)
- [Локальная копия (wiki/Mod-Settings-Guide.md)](wiki/Mod-Settings-Guide.md)
