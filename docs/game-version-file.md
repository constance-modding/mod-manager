# Game version file

The Constance Mod Manager reads the installed game version from a JSON file written at runtime by
ConstanceKit (the required BepInEx plugin). The file is the source of truth for the `gameVersion`
used by dependency resolution and update checks; without it the game version is unknown.

## Location

```
<game>/BepInEx/config/constancekit/game.json
```

`<game>` is the Constance install directory (the folder containing `CONSTANCE.exe`).

## Format

```json
{
  "gameVersion": "1.0.0",
  "unityVersion": "6000.3.23f1"
}
```

| Property | Type | Required | Notes |
| --- | --- | --- | --- |
| `gameVersion` | string | yes | The Constance game version. The manager accepts strict SemVer 2.0.0 (`major.minor.patch`, optional prerelease/build suffix) and also the raw Unity form `a.b.c.d` (e.g. `1.1.3.11845`), which it normalizes to SemVer `a.b.c+d` (e.g. `1.1.3+11845`). Compared with the `gameVersion` ranges of mod versions. |
| `unityVersion` | string | no | The Unity runtime version string (e.g. `6000.3.23f1`). Informational only. |

Property names are camelCase. Unknown properties must be ignored by readers (forward compatibility).

## Writer contract (ConstanceKit)

- ConstanceKit writes (or refreshes) this file at game startup, before any other mod loads.
- The write must be atomic enough to survive a crash: write a temp file then move it over the target,
  or accept a partially written file (readers treat unreadable content as "unknown").
- `gameVersion` may be strict SemVer 2.0.0 or the raw Unity `Application.version` form `a.b.c.d`; the
  manager normalizes `a.b.c.d` to `a.b.c+d`. A value that is neither is treated as unknown by the manager.

## Reader contract (Manager.Core)

- `GameVersionProvider.GetVersionAsync` reads the file; missing file, unreadable file, invalid JSON or an
  invalid `gameVersion` all produce `GameVersionInfo.IsKnown == false`.
- Unknown game version never blocks installs: the manager shows a warning flag and skips game-version
  compatibility filtering.
- The Steam build id (from `appmanifest_2313700.acf`) is exposed separately as `SteamBuildId` info and is
  not part of this file.