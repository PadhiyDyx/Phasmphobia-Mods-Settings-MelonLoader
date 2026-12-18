# Руководство по настройке и добавлению категорий в PhasmoModManager

`PhasmoModManager` не требует подключать свою DLL в ссылки (`References`) вашего мода. Вся интеграция работает через стандартный `MelonPreferences` из MelonLoader.

---

## 1. Как менеджер находит категории вашего мода

При выборе мода в списке `PhasmoModManager` ищет среди всех категорий `MelonPreferences.Categories` те, у которых нормализованный `Identifier` **или** `DisplayName` совпадает с нормализованным именем мода из `[assembly: MelonInfo(..., "Имя мода", ...)]`.

Нормализация (`Norm`) оставляет только буквы и цифры в нижнем регистре (пробелы, подчёркивания, дефисы и регистр игнорируются):

| `MelonInfo.Name` | Подходящий `Identifier` / `DisplayName` категории |
|---|---|
| `"Custom Ghosts"` | `"Custom Ghosts"`, `"CustomGhosts"`, `"custom_ghosts"` |
| `"My Cool Mod"` | `"MyCoolMod"`, `"My Cool Mod"` |

> [!TIP]
> Чтобы не ошибиться, передавайте в `MelonPreferences.CreateCategory(...)` то же имя, что и в атрибуте `MelonInfo`.

---

## 2. Стандарт тега `#mm` и добавление настроек

По умолчанию менеджер отображает только те записи `MelonPreferences_Entry`, у которых в параметре `description` содержится тег **`#mm`**.

### Как формируется подпись настройки

1. Из `entry.Description` удаляется тег `#mm` и лишние пробелы по краям.
2. Если оставшийся текст не пустой — он используется как подпись строки в интерфейсе.
3. Если после удаления `#mm` строка пустая — используется `entry.DisplayName` (или `entry.Identifier`, если `DisplayName` не задан).

### Скрытие настроек

- Записи с `IsHidden == true` **не отображаются** в менеджере.
- Записи без тега `#mm` скрыты по умолчанию (но пользователь может включить их отображение через настройку `ShowAllPreferences = true`).

---

## 3. Поддерживаемые типы настроек

`PhasmoModManager` автоматически подбирает элемент управления по типу значения (`BoxedValue`):

| Тип C# | Элемент управления в стиле журнала | Поведение |
|---|---|---|
| `bool` | Две кнопки `On` / `Off` | Переключает `true` / `false` |
| `int` | Кнопки `-` и `+` со значением по центру | Изменяет значение на `±1` |
| `float` | Кнопки `-` и `+` со значением по центру | Изменяет значение на `±0.1` (округление до 2 знаков) |
| `enum` | Кнопка с текущим именем значения | Переключает значения `enum` по кругу |

После любого изменения автоматически вызывается `MelonPreferences.Save()`.

---

## 4. Пример кода для вашего мода

```csharp
using MelonLoader;

[assembly: MelonInfo(typeof(MyMod.Main), "Custom Ghosts", "1.0.0", "Author")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace MyMod
{
    public enum GhostSpeedMode
    {
        Normal,
        Fast,
        Extreme
    }

    public class Main : MelonMod
    {
        private MelonPreferences_Category _category;
        private MelonPreferences_Entry<bool> _enabled;
        private MelonPreferences_Entry<int> _maxGhosts;
        private MelonPreferences_Entry<float> _speedMultiplier;
        private MelonPreferences_Entry<GhostSpeedMode> _mode;

        public override void OnInitializeMelon()
        {
            // Имя категории совпадает с MelonInfo.Name ("Custom Ghosts")
            _category = MelonPreferences.CreateCategory("Custom Ghosts", "Custom Ghosts");

            // Подпись возьмётся из текста рядом с #mm ("Включить мод")
            _enabled = _category.CreateEntry(
                identifier: "Enabled",
                default_value: true,
                display_name: "Enabled",
                description: "Включить мод #mm"
            );

            // Если оставить только "#mm", подписью станет display_name ("Макс. призраков")
            _maxGhosts = _category.CreateEntry(
                identifier: "MaxGhosts",
                default_value: 1,
                display_name: "Макс. призраков",
                description: "#mm"
            );

            _speedMultiplier = _category.CreateEntry(
                identifier: "SpeedMultiplier",
                default_value: 1.0f,
                display_name: "Множитель скорости",
                description: "#mm"
            );

            _mode = _category.CreateEntry(
                identifier: "SpeedMode",
                default_value: GhostSpeedMode.Normal,
                display_name: "Режим скорости",
                description: "#mm"
            );

            // Эта запись НЕ попадёт в Mod Manager (нет #mm)
            _category.CreateEntry("InternalDebug", false, "Debug");
        }
    }
}
```

---

## 5. Собственные настройки Mod Manager

Сам `PhasmoModManager` создаёт категорию `ModManager` (`Mod Manager`) в `UserData/MelonPreferences.cfg` со следующими параметрами:

| Параметр | По умолчанию | Описание |
|---|---|---|
| `ShowAllPreferences` | `false` | Показывать все настройки модов, даже без тега `#mm` |
| `ShowMenuButton` | `true` | Показывать запасную кнопку `Mods` в углу экрана, если кнопка ещё не встроена в Pause Menu и виден курсор |
| `PauseMenuAnchorButtonText` | `"Resume"` | Текст кнопки-якоря в Pause Menu (резервная настройка) |
