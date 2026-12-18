**Language:** English | [Русский](README.ru.md)

# PhasmoModManager

A journal-styled Mod Manager for **Phasmophobia** built on **MelonLoader**. It lists all loaded mods and plugins and lets you configure their settings in-game with zero hard dependencies.

## Target Versions

- **Game:** Phasmophobia (`0.21.1.0`, Unity `6000.0.71f1`, IL2CPP)
- **Mod Loader:** MelonLoader `v0.7.2` (Open-Beta, `net6`)
- **Target Framework:** `net6.0`
- **Build SDK:** .NET SDK 6.0 / 8.0 (tested with .NET SDK `8.0.428`)

## Features

- Injects a **Mods** button into `PauseMenuController.mainMenu` (clones the native pause button's style, font, and sprites, and disables localization components on the clone).
- Displays all loaded `MelonMod` and `MelonPlugin` instances with their author and version.
- Reads and saves mod settings via `MelonPreferences` (`bool`, `int`, `float`, `enum`).
- Hotkeys:
  - `F10` — open/close the Mod Manager window
  - `Esc` — close the window
  - `F9` — dump active UI Canvas hierarchy to `UserData/ModManager_UIDump.txt`

## Building

### Prerequisites

1. **MelonLoader 0.7.2** installed in your Phasmophobia directory.
2. Launch the game at least once with MelonLoader so that these directories are generated:
   - `MelonLoader/net6/` (`MelonLoader.dll`, `0Harmony.dll`, `Il2CppInterop.Runtime.dll`)
   - `MelonLoader/Il2CppAssemblies/` (`Assembly-CSharp.dll`, `Il2Cppmscorlib.dll`, Unity modules, and `Unity.TextMeshPro.dll`)
3. **.NET SDK** (e.g., 8.0) installed.

### Build Command

By default, [PhasmoModManager.csproj](PhasmoModManager.csproj) points to `C:\Program Files (x86)\Steam\steamapps\common\Phasmophobia`. If your game is installed elsewhere, pass `PhasmoPath`:

```powershell
dotnet build -c Release -p:PhasmoPath="D:\SteamLibrary\steamapps\common\Phasmophobia"
```

After a successful build, `PhasmoModManager.dll` is automatically copied into `<PhasmoPath>\Mods\` (if that folder exists).

## Documentation for Mod Developers

For details on the `#mm` settings standard, category matching, supported types, and C# code examples, see the Wiki:

- [GitHub Wiki (English)](https://github.com/PadhiyDyx/Phasmphobia-Mods-Settings-MelonLoader/wiki)
- [GitHub Wiki (Русский)](https://github.com/PadhiyDyx/Phasmphobia-Mods-Settings-MelonLoader/wiki/Home-RU)
- [Local Copy (wiki/Mod-Settings-Guide.md)](wiki/Mod-Settings-Guide.md)
