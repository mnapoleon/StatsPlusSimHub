# Project Motor Racing implementation plan

> For implementation, use the executing-plans or subagent-driven-development skill. Track progress with the checkboxes below.

**Goal**

Record Project Motor Racing laps, expose personal bests in SimHub, and let users review laps and control recording and diagnostics from the existing StatsPlus UI.

**Architecture**

Register one StatsPlus game profile. Use SimHub's existing game data, the shared pending-lap recorder, and the existing history repository. The implementation assumption to validate in-game is that the counter, lap time, sector and validity updates can be associated with the correct completed lap by the shared recorder.

**Stack and scope**

StatsPlus at `705f7d4` uses C# on .NET Framework 4.8, WPF, JSON settings, LiteDB 5.0.18 and MSTest. The feature request and the acceptance checks below define the scope. Follow `.codex/project-practice.md` during implementation.

## What Affinity establishes

The sibling checkout at `4569e2e` registers `ProjectMotorRacingProfile` with the settings key `projectmotorracing` and display name `Project Motor Racing`. Its tests exercise both the compact and spaced spellings. Its profile uses shared telemetry and default circuit/layout display. See `../AffinitySimHub/Affinity/AffinityGameProfileImplementations.cs`, `../AffinitySimHub/Affinity.Tests/AffinityGameProfileTests.cs` and `../AffinitySimHub/Affinity-distance-counting.md`.

Affinity's distance tests exercise a stationary startup placeholder, a position jump to the line, and the first real movement. For StatsPlus this gives us a concrete garage-departure smoke test. StatsPlus queues a lap on a completed-lap counter increment. Track position alone never triggers that path. The local StatsPlus and Affinity data folders contained no PMR-specific diagnostic log when this plan was prepared, so actual lap rollover and sector ordering still need a driving sample.

## Global constraints

- Keep the SimHub game, car and track/config values as history and personal-best lookup inputs. Use the canonical profile key for recording controls and per-game diagnostics.
- Use the existing JSON settings, LiteDB collections and SimHub dependencies. This feature requires no database migration or new telemetry reader.
- Put any evidenced PMR-specific telemetry behavior behind `IStatsPlusGameProfile`. Keep the ordinary `DataUpdate` flow shared.

## Review focus

| Condition | Acceptance check |
| --- | --- |
| Upgrade with an older settings file | PMR recording defaults on, PMR diagnostics default off, and existing choices survive (task 1). |
| Compact and spaced game names | Both resolve to one settings row and log path. History retains the incoming game identity (tasks 1–2). |
| Counter advances before the lap time arrives | One timed lap appears after the fresh time arrives. Repeated frames add no rows (task 2). |
| Garage departure or restart exposes stale data | Stationary startup and a counter reset contribute no phantom lap (tasks 2–3). |
| Validity, sectors or track configuration change near the line | History and bests match the completed lap and layout (tasks 2–3). |

## Task 1. Register the profile and connect the controls

- [ ] In `StatsPlus.Tests/StatsPlusGameProfileTests.cs`, add assertions that both game spellings resolve to `projectmotorracing`, with display name `Project Motor Racing` and the base boundary capability (`false`). Update the supported-profile count from 8 to 9 and retain the uniqueness checks. Run the profile tests and confirm the missing registration fails.
- [ ] In `StatsPlus/PluginSettings.cs`, add the notifying bool property `RecordProjectMotorRacing`, defaulting to true both on construction and in `Reset()`. In `StatsPlus/StatsPlusGameProfiles.cs`, derive `ProjectMotorRacingProfile` from `StatsPlusGameProfileBase`, register it after Le Mans Ultimate, and implement `IsRecordingEnabled(PluginSettings settings)` using that property. The single spaced alias also matches the compact form through the existing normalizer. Inherit the base track display, sector inference and lap-boundary behavior.
- [ ] In `StatsPlus.Tests/StatsPlusDebugLoggingSettingsTests.cs`, exercise the actual `GameOptions` row. Assert that its initial recording/debug pair is true/false, that switching to false/true changes the corresponding saved values and runtime recording decision, and that reset restores the defaults. Exercise an old JSON settings file missing the new property and an explicit false saved and reloaded. Preserve another game's explicit choice in both cases.
- [ ] Add the `projectmotorracing` cases to **both** `GetRecordingEnabled(string settingsKey)` and `SetRecordingEnabled(string settingsKey, bool isEnabled)` in `StatsPlus/StatsPlusPlugin.cs`. The WPF template in `StatsPlus/SettingsControl.xaml` already generates both checkboxes from `GameOptions`. The registry also supplies debug defaults, cleanup, and the friendly label.
- [ ] Extend `StatsPlus.Tests/StatsPlusDiagnosticLoggingTests.cs` to check both spellings resolve to `StatsPlus.diagnostics.projectmotorracing.log` under the StatsPlus data directory. Check the global and per-game flags must both be on to write. Run the focused tests and expect all to pass.

```powershell
dotnet test StatsPlus.Tests/StatsPlus.Tests.csproj --filter "FullyQualifiedName~StatsPlusGameProfileTests|FullyQualifiedName~StatsPlusDebugLoggingSettingsTests|FullyQualifiedName~StatsPlusDiagnosticLoggingTests"
```

## Task 2. Prove recording through the normal plugin entry point

- [ ] In `StatsPlus.Tests/StatsPlusPluginLapCaptureTests.cs`, use the existing `SendUpdate` fixture and temporary LiteDB. Use clearly synthetic car/track values and `GameName = "ProjectMotorRacing"`. Feed an idle 0→0 update, a 0→1 boundary with zero last-lap time, then a 1→1 update carrying 90.000 seconds. Supply S1 = 28.000 and S2 = 31.000 before finalization. Assert zero laps before the fresh time, exactly one afterwards, sectors 28/31/31, and a 90-second valid best. Repeat the final frame and verify the count stays at one.
- [ ] Extend the fixture to set `IsLapValid` if needed. Send a second, faster invalid lap. Verify both laps are visible under the incoming game name, only the valid lap counts toward the best, and the stored car, class (when supplied), track and layout survive a reload. Exercise a disabled PMR session separately and assert it writes zero **lap** rows. Car observation already runs before the recording gate.
- [ ] Exercise a completed-lap counter reset with the previous time still present and no fresh sectors. Check the old time is never inserted a second time. Run the tests below. If an assertion fails, inspect the queue/finalize sequence and compare it with a PMR trace before introducing a profile override.

```powershell
dotnet test StatsPlus.Tests/StatsPlus.Tests.csproj --filter "FullyQualifiedName~StatsPlusPluginLapCaptureTests"
```

## Task 3. Verify on track and document the supported behavior

- [ ] Run the full test suite and build with the repository's no-deploy override. Expect passing tests and a successful plugin build.

```powershell
dotnet test StatsPlus.Tests\StatsPlus.Tests.csproj
dotnet build StatsPlus\StatsPlus.csproj /p:SimHubInstallPath=C:\does-not-exist
```

- [ ] For the driving test, deploy the plugin with the normal build, enable global and PMR diagnostics, and start in the garage. Record the car, track/configuration, and in-game lap results. Drive two timed laps with different times, include an invalid lap if practical, then return to the garage and restart the session. Check the first departure, each line crossing, and the final lap before exit.
- [ ] Compare the game's results with the `LAP BOUNDARY` and `PENDING SAVED` entries in `PluginsData\StatsPlus\StatsPlus.diagnostics.projectmotorracing.log`, the History tab after restart, and a snapshot of `StatsPlus.laps.ldb`. Verify one row per timed lap, lap numbers, times and available splits, validity, game/car/track identity and personal best. Record which splits the game actually supplies and which StatsPlus infers. If a discrepancy appears, turn that frame sequence into a failing regression test before adjusting the PMR profile, then repeat verification.
- [ ] Update `README.md` with the supported game name, how to enable its diagnostics and any verified telemetry limitations. Include the session evidence alongside the automated verification results in the eventual feature PR.
