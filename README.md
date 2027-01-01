# StatsPlus SimHub Plugin

StatsPlus is a SimHub plugin for recording and reviewing personal lap history. It tracks laps by game, car, and track variation, exposes personal-best properties back to SimHub, and provides a settings/history UI for reviewing stored laps.

## Reviewing laps

**History** lists each track layout and car combination in the selected game, most recent first. Choosing a track narrows the car list to cars driven there. Choosing a car narrows the tracks in the same way. Use the search box to narrow the list further or **Clear filters** to see everything for the game.

Select a combination to see its best time, car class, last session date, and recorded laps. The fastest valid lap is highlighted. If all laps are invalid, the detail pane labels the fastest recorded time as invalid. Change a lap’s **Valid** checkbox to update the best time and ranking.

**Track leaderboard** opens on the layout selected in History. Pick another layout on the left to compare the fastest valid lap for every car there, regardless of the History filters. Equal times share a position. Select a car name to open its exact layout and car in History, or return using the **History** tab to keep your filters.

## RaceRoom track names

StatsPlus ships the same [RaceRoom track map](StatsPlus/PluginsData/StatsPlus/rrre_track_id_map.json) as Affinity. It reads its own copy from `PluginsData\StatsPlus\rrre_track_id_map.json` when SimHub starts. Affinity can be installed separately or left out.

For RaceRoom Racing Experience (`RRRE` or `R3E`), History, the track leaderboard and best laps group current and historical track names by layout ID. For example, `Mid Ohio-Full`, `Mid-Ohio Sports Car Course-Full` and `1674` all appear as **Mid-Ohio Sports Car Course · Full**. Separate IDs stay separate even when their labels match. Each recorded name keeps its original personal-best property and reports the fastest valid lap for that car and layout.

Each map entry contains a circuit, a layout and optional aliases. Restart SimHub after editing the map. If a mapping is missing or unusable, StatsPlus keeps the original track grouping and splits the name at the first hyphen. Removing the file and restarting restores the original grouping for all tracks without changing saved laps.

## Color theme

In **Settings → General → Color theme**, choose **Lime and lavender** (default) or **Classic blue and orange**. All StatsPlus tabs update immediately. Click **Save settings** to keep your choice. **Reset defaults** resets all settings, including the theme.

## Current Storage Model

Runtime lap history is stored in LiteDB:

```text
C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.laps.ldb
```

Plugin settings still use JSON:

```text
C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.settings.json
```

`StatsPlus.laps.json` is no longer used for lap history. The plugin does not read it, write it, import it, or fall back to it.

SQLite is no longer part of the runtime plugin. It exists only in `StatsPlus.Migration` so existing SQLite lap data can be moved once into LiteDB.

## LiteDB Shape

The runtime LiteDB store uses three collections:

- `trackHistories`
- `laps`
- `cars`

`trackHistories` contains one document per game/car/track variation. It stores normalized identity fields for lookups and original/display fields for UI text.

Important fields:

- `GameName`
- `NormalizedGameName`
- `CarModel`
- `NormalizedModelName`
- `DisplayModelName`
- `RawTrackName`
- `TrackNameWithConfig`
- `NormalizedTrackNameWithConfig`
- `DisplayTrackNameWithConfig`
- `CreatedUtc`
- `LastUpdatedUtc`

StatsPlus resolves supported games through lightweight game profiles. Profiles own recording-toggle lookup, supported-game/debug metadata, track display mapping, circuit/layout display, sector-layout inference, and game-specific lap-boundary capabilities. `StatsPlusPlugin` owns game-agnostic telemetry orchestration and resolves a profile instead of classifying games directly.

Stored-history UI rows resolve the raw `TrackNameWithConfig` into display-oriented fields before binding:

- `TrackNameWithConfigDisplay` keeps the full resolved track display text.
- `CircuitNameDisplay` and `CircuitLayoutDisplay` mirror Affinity's track display columns.
- `CarModelDisplay` keeps a display-friendly car label when available.

`cars` stores the latest known class for each game and car model. The History detail pane uses that value, including for laps recorded before class tracking was added. It stays blank until StatsPlus sees valid class telemetry for that car. Missing or placeholder values leave the last known class in place. When a car is seen again with a valid class, its existing history reflects the class the next time History is loaded or refreshed.

Raw `GameName`, `CarModel`, and `TrackNameWithConfig` identify stored laps and personal-best property names. Exact filters and rankings use the mapped layout ID when available and the raw track key otherwise. Text search uses the display names for the car, circuit, and layout.

`laps` contains one document per recorded lap.

Important fields:

- `TrackHistoryId`
- `LapNumber`
- `LapTimeSeconds`
- `Sector1Seconds`
- `Sector2Seconds`
- `Sector3Seconds`
- `IsValid`
- `TimestampUtc`

`CreatedUtc` is set when a track-history document is first created. Later sessions do not rewrite it. `LastUpdatedUtc` advances only when a newer lap timestamp is recorded. `laps.TimestampUtc` is the source of truth for when the lap happened.

Laps are not embedded inside `trackHistories`; they are separate documents so validity toggles and history growth do not rewrite a large parent document.

## SimHub LiteDB Compatibility

Current SimHub installations ship LiteDB 5.0.18 and log4net 3.6.0. StatsPlus targets those assembly versions and requires a compatible SimHub installation. Older SimHub versions using LiteDB 4 need an older StatsPlus build.

When StatsPlus first opens a LiteDB 4 history, it upgrades a temporary copy and replaces the original only after conversion succeeds. The original remains alongside the database as `StatsPlus.laps.ldb.v4.bak`; if that name is already used, a unique backup name is selected. Keep this backup if you might return to an older SimHub version.

The deploy target excludes `LiteDB.dll`, `System.Buffers.dll`, `log4net.dll` and other shared dependencies so it does not overwrite SimHub's copies.
## UTC Timestamp Lesson

LiteDB 4 can round-trip `DateTime` through local time. To keep session dates stable, StatsPlus stores UTC timestamps as ticks in LiteDB while exposing `DateTime` properties in code.

The persisted field names remain:

- `CreatedUtc`
- `LastUpdatedUtc`
- `TimestampUtc`

Internally those fields are stored as UTC ticks, so migration and runtime reads preserve exact UTC values regardless of the machine timezone.

## Migration Utility

Use `StatsPlus.Migration` to convert an existing SQLite database into the LiteDB document structure:

```powershell
cd C:\Users\micha\dev\StatsPlusSimHub

.\StatsPlus.Migration\bin\Debug\net48\StatsPlus.Migration.exe `
  --source "C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.laps.db" `
  --target "C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.laps.ldb"
```

If the target already exists and should be replaced:

```powershell
.\StatsPlus.Migration\bin\Debug\net48\StatsPlus.Migration.exe `
  --source "C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.laps.db" `
  --target "C:\Program Files (x86)\SimHub\PluginsData\StatsPlus\StatsPlus.laps.ldb" `
  --overwrite
```

Close SimHub before migrating. Back up `StatsPlus.laps.db` first.

The migration utility:

- Reads the SQLite `games`, `cars`, `tracks`, `track_contexts`, and `laps` tables.
- Collapses each game/car/track/context combination into one `trackHistories` document.
- Writes each SQLite lap row into `laps`.
- Preserves lap ids, lap counts, validity flags, lap/sector times, timestamps, names, normalized names, and display-name fields.
- Recomputes `LastUpdatedUtc` from the newest migrated lap timestamp.
- Writes to a temporary `.tmp` LiteDB file before promoting it to the target.
- Leaves the source SQLite database untouched.
- Refuses to overwrite an existing target unless `--overwrite` is supplied.

The current migration utility writes LiteDB 5 history.

## GitHub Actions

- **CI** restores, builds and tests the solution on pull requests and pushes to `main`. It also builds and checks the release ZIP.
- **PR Title** checks for a `major:`, `minor:` or `patch:` prefix.
- **Beta Package** runs manually. Choose a ref and a version bump, then download the Actions artifact containing the ZIP and its SHA-256 checksum. This creates no tag or release. A package named `StatsPlus-v1.2.3-beta.42.zip` shows `1.2.3-beta.42` in Settings and `StatsPlus.Version`.
- **Release** runs manually and publishes the stable ZIP and checksum with release notes. Both manual workflows reuse the version if the selected commit already has a stable version tag. Otherwise they apply the selected bump to the latest stable tag.

All three builds use [New-StatsPlusPackage.ps1](.github/scripts/New-StatsPlusPackage.ps1). The ZIP contains `StatsPlus.dll` and `PluginsData\StatsPlus\rrre_track_id_map.json`. Verify the ZIP against its `.sha256` file, close SimHub, extract the ZIP into the SimHub installation folder with its folders intact and restart SimHub. Back up custom RaceRoom map edits before upgrading or deploying a local build.

## Build And Deploy

Build without copying into SimHub:

```powershell
dotnet build StatsPlus.sln /p:SimHubInstallPath=C:\does-not-exist
```

Run tests:

```powershell
dotnet test StatsPlus.Tests\StatsPlus.Tests.csproj
```

Deploy to the local SimHub install:

```powershell
dotnet build StatsPlus\StatsPlus.csproj
```

Close SimHub before deploying. If SimHub is running, `StatsPlus.dll` and `StatsPlus.pdb` will be locked and the copy step will fail.

After deploying, verify SimHub still has its bundled LiteDB:

```powershell
[Reflection.AssemblyName]::GetAssemblyName('C:\Program Files (x86)\SimHub\LiteDB.dll').Version
```

Expected:

```text
4.1.4.0
```

## What Changed

- Replaced runtime SQLite lap-history storage with LiteDB.
- Removed runtime JSON lap-history support.
- Kept settings JSON unchanged.
- Added `StatsPlusLiteDbRepository`.
- Added LiteDB document models for `trackHistories` and `laps`.
- Added `StatsPlus.Migration` for one-time SQLite-to-LiteDB conversion.
- Updated tests for LiteDB repository behavior, plugin storage behavior, and migration behavior.
- Added a `Test` configuration with SimHub SDK stubs so tests can run without a local SimHub SDK reference path.
- Changed runtime LiteDB package from `5.0.21` to `4.1.4` to match SimHub's built-in dependency.
- Updated deploy copy rules so StatsPlus does not overwrite SimHub's shared `LiteDB.dll` or `System.Buffers.dll`.
- Changed timestamp persistence to UTC ticks to avoid LiteDB 4 local-time conversion.

## What We Learned

- LiteDB is a document database, so mirroring the old normalized SQLite schema was not the best fit.
- Keeping `trackHistories` and `laps` separate is better than embedding unbounded lap arrays in track documents.
- In a SimHub plugin, dependency compatibility matters more than normal NuGet freshness because all plugins share the host process and root assembly load context.
- Copying a plugin dependency into the SimHub root can break built-in SimHub plugins if they depend on a different assembly version.
- The migration utility must target the same LiteDB major version as runtime, otherwise the plugin may not be able to open the migrated file.
- SimHub's built-in Statistics plugin is a useful smoke test after deployment because it exercises SimHub's own LiteDB dependency.

## Current Caveats

- LiteDB `4.1.4` raises a NuGet vulnerability warning. This is accepted for now because SimHub itself ships and loads that version.
- LiteDB 4 does not expose the same transaction API used by LiteDB 5, so runtime multi-document operations are best-effort rather than wrapped in LiteDB 5-style transactions.
- The migration utility protects ordinary source/target path mistakes, but filesystem aliases such as hard links or junctions should still be avoided. Keep a source database backup before migrating.
