# Constance Mod Manager

A desktop mod manager for **Constance** (Unity 6000.3.23f1), built with Avalonia 12. Browse, install, update and organize BepInEx mods from a curated database.

## Features

- **Browse** the mod database with search, tag filters and a detail pane (versions, dependencies, README fetched from the mod repository).
- **One-click setup**: detect the game install (Steam or manual), install BepInEx + ConstanceKit together, and get the Proton launch option when needed.
- **Installed mods**: enable/disable, update badges, uninstall with dependent warnings, "update all".
- **Drag and drop** `.zip` packages or single `.dll` plugins straight onto the window to install them.
- **Game theme**: the UI palette and nine-slice frames are extracted from the game's own assets, with a built-in fallback theme.
- Notifications, progress dialogs with cancellation, and a log file in the app data folder.

## Building

Requirements: .NET SDK 10.0.301+ (pinned by `global.json`).

`Manager.Core` depends on the `ModDb.Models` package, which is not published on nuget.org. Build it from the [mod-db](https://github.com/constance-modding/mod-db) repository first and expose it through a local feed:

```powershell
git clone https://github.com/constance-modding/mod-db <path-to-mod-db>
dotnet pack <path-to-mod-db>/src/ModDb.Models -c Release -o <local-feed-dir>
dotnet nuget add source <local-feed-dir> --name moddb-local
```

Alternatively, register the ecosystem feed `B:/Sky/Projets/Constance/_feed` (source `constance-local`) if you have it locally. CI does the pack step automatically in both workflows.

```powershell
dotnet build ConstanceModManager.slnx
```

Run the app:

```powershell
dotnet run --project src/Manager.App
```

Run the tests:

```powershell
dotnet test ConstanceModManager.slnx
```

## Projects

| Project | Description |
|---|---|
| `src/Manager.Core` | Game detection, mod index client, dependency resolver, install service, settings. |
| `src/Manager.Theme` | Game asset extraction (nine-slice images, fonts, colors) and fallback theme. |
| `src/Manager.App` | The Avalonia desktop application (shell, views, view models, dialogs). |
| `tests/Manager.Core.Tests` | xUnit tests for the core services. |
| `tests/Manager.App.Tests` | xUnit tests for the app services (README stripping). |
| `tools/ThemeProbe` | Inspects the game theme assets. |
| `tools/Screenshots` | Headless screenshot renderer used for documentation. |

## Screenshots

Generated with `tools/Screenshots` (headless Avalonia + Skia, fake game folder and sample database):

```powershell
dotnet run --project tools/Screenshots -- --out <dir> --theme fallback --profile configured
dotnet run --project tools/Screenshots -- --out <dir> --theme game --profile configured --game <path-to-game>
dotnet run --project tools/Screenshots -- --out <dir> --theme game --profile live --game <path-to-game>
```

`--out` is required. `--game <path>` points at a Constance install (required for `live` and for the game theme). `--database-url <url>` overrides the database (defaults to the published one; `configured`/`setup` use a generated sample otherwise). Profiles: `setup` (first-run screen), `configured` (all main views with a sample database), `live` (browse list against the real published database).

## Configuration

Settings are stored in the app data folder (`~/.local/share/ConstanceModManager` on Linux, `%LOCALAPPDATA%/ConstanceModManager` on Windows):

- `settings.json`: game path, database URL.
- `ui-settings.json`: theme mode (Game or Fallback; a restart is required after changing it).
- `logs/app.log`: rotating log file.
- `icons/`: downloaded mod icon cache.

The mod database is published at `https://constance-modding.github.io/mod-db/database.json`.

## License

MIT. See [LICENSE](LICENSE).
