# PitChief — handoff for the next AI model

Read this first. **Update it after every finished task** (what changed, the state, the next step): the user wants any
model to be able to pick the work up from this file alone. Last updated: 2026-11-04, after S3a + S3b were merged to
`master` (at the user's request, before the in-game test of S3b).

## What PitChief is

A Windows companion app for sim racing (AC = Assetto Corsa, LMU = Le Mans Ultimate). All live data comes from
**SimHub** (web API on port 8888; works with the Free licence at 10 Hz and the paid one at 60 Hz). **CrewChief V4**
(E:\GRY\CrewChief) stays only as the spotter/radio; the app is built so CrewChief can be dropped later. UI in **Polish and
English**. The user writes in Polish; answer in Polish.

- Repo: `E:\GRY\PitChief` (git, **no remote — never push**). CrewChief install: `E:\GRY\CrewChief`. SimHub:
  `D:\Programy\SimHub`.
- Stack: .NET 10, WPF host + BlazorWebView UI, xUnit + bUnit (UI tests in collection `"UI"`), SQLite.
- Data: `%APPDATA%\PitChief\sessions.db` (schema v4; older copies `sessions.db.v2.bak`, `.v3.bak`), logs `%APPDATA%\PitChief\logs\pitchief-YYYYMMDD.log`,
  raw SimHub recordings `%LOCALAPPDATA%\PitChief\recordings\`.

## Projects (src/)

| Project | What it holds |
|---|---|
| PitChief.Core | Neutral race model `Core/Race` (SessionInfo, PlayerTelemetry, DriverState, SectorTimes, SimSnapshot), IClock, input |
| PitChief.SimHub | SimHubParser (GetGamedata + GetLeaderboarddata → SimSnapshot), SimHubSource (polling), rate detector, prune |
| PitChief.Bridge | BridgeService (queue, replay, recording .pcrec), RaceStateBuilder/RaceState, SessionTracker, Spotter (CrewChief shared memory, launch step) |
| PitChief.Telemetry | Player laps (LapRecorder, analysis, corners), Storage (SqliteTelemetryStore), **Field** (rivals, S2) |
| PitChief.UI | Blazor pages (Start, Live, Standings, Telemetry, Settings, Diagnostics), components, resx strings |
| PitChief.Host | WPF app, `CompositionRoot.cs` (the only place services are wired; mirrored in `tests/PitChief.Tests/UI/UiTestContext.cs`) |
| tools/SimHubCapture | capture / snapshot / prune of SimHub recordings into test fixtures |

## Milestones

- M0–M5, M3 Settings: done, merged.
- **S1** (SimHub as the data source): done, merged to `master` (66efbae).
- **S2** (the whole field): done, **merged to `master` (d46e18f)** at the user's request without the in-game re-check
  of the gaps (see Open items). Plan `docs/superpowers/plans/2026-11-03-pitchief-s2-field.md`, spec
  `docs/superpowers/specs/2026-11-02-pitchief-simhub-design.md`, smoke report
  `docs/superpowers/spikes/2026-11-03-smoke-s2-field.md`, every executor decision and review finding
  `docs/superpowers/spikes/2026-11-03-s2-decisions.md`. Branch deleted.
- **S3** (comparisons, optimal lap, track data, coach): done, **merged to `master`** (2026-11-04) at the user's
  request; S3a was tested in game once (its 3 findings fixed), **S3b not tested in game yet** (see Open items).
  Spec `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md` (§4.3a = step-0 findings on AC files),
  plans `docs/superpowers/plans/2026-11-03-pitchief-s3a-comparisons.md` and
  `docs/superpowers/plans/2026-11-04-pitchief-s3b-optimal-track-coach.md`, smoke reports
  `docs/superpowers/spikes/2026-11-04-smoke-s3a.md` / `-smoke-s3b.md`, every executor decision and review finding
  `docs/superpowers/spikes/2026-11-04-s3-decisions.md`. Branches deleted.
- **Next milestone**: not chosen yet — ask the user (candidates in Open items).

## Current work

- **Map player** (user request 2026-11-04, branch `feat/map-player`, done, not merged): `LapPlayer` under the
  racing line map (⏮, ▶/⏸, slider over A's lap time, 0.25–4×, `m:ss.t` time; clock = `TimeProvider` from DI, tests use
  `TestSupport/StoppedTimeProvider` and call `Advance`). The map's position is a **time** (`CursorTime`): A's dot and
  B's ghost where each was at that moment (`Comparison/LapPosition.AtTime/TimeAt`); hovering the map or the charts
  no longer moves it; a corner row jumps to its apex; while playing a zoomed view follows A (`Follow`). Key buttons
  `#map-show-a` / `#map-show-b` hide or show a lap (lines, marks, dot) — e.g. compare A with the AI line only.
- **Next: S3c** — a racing line computed from the track (not from the player's laps): minimum curvature within the
  edges (AC fast_lane.ai; LMU learned corridor) + speed profile from the car's grip measured from telemetry →
  theoretical lap, braking points, B reference and map line. Design agreed (minimum curvature; car limits from telemetry as a named `CarPerformance`
  profile for a future car-setup module; analysis only). Spec accepted: `docs/superpowers/specs/2026-11-04-pitchief-s3c-ideal-line-design.md`.
  **Plan written:** `docs/superpowers/plans/2026-11-04-pitchief-s3c-ideal-line.md` (6 tasks: CarPerformance,
  MinCurvatureLine, SpeedProfile, IdealLapBuilder + IdealLineService, Telemetry tab, smoke), branch
  `feat/s3c-ideal-line` from `feat/map-player`; executing Native, ledger
  `.superpowers/sdd/2026-11-04-pitchief-s3c-ideal-line/progress.md`.
- S3c Task 1 done: `Ideal/CarPerformance` (bins of 20 km/h in g; Lateral/Braking/Acceleration in m/s²; Estimated
  1.2 / 1.0 / 0.4 g) + `CarPerformanceBuilder.Build(laps)` (98th percentile, ±2-point derivatives, cap 3 g, empty bins
  interpolated, < 3 laps → Estimated). 
- S3c Task 2 done: `Ideal/MinCurvatureLine.Solve(track, out reason)` → `IdealPath` (points every ~5 m,
  smoothed signed curvature, arc length, reference distance) or `IdealUnavailable` (NoEdges / EdgeGap > 3 % /
  NotALoop). Objective ∫κ² ds (NOT plain second differences — they favour the inside); κ linearised, adaptive
  Levenberg-Marquardt, 1 m step cap, bounds by active set, direct O(N) cyclic pentadiagonal solve. Monza junior:
  479 points in 0.3 s, tightest radius 48 m. 
- S3c Task 3 done: `Ideal/SpeedProfile.Compute(path, car)` → `SpeedTrace` (m/s, s, m/s², lap time): corner limit
  √(lateral/|κ|) ≤ top speed, forward (acceleration) and backward (braking) passes reduced by the friction ellipse,
  two turns of the loop from the slowest point. 
- S3c Task 4 done: `IdealLapBuilder.Build` → `IdealLap(Lap, Summary)` (`ComparableSource.Ideal` on the player's grid via
  the scaled reference distance; Brake = a_x < −0.3 g, Throttle = accelerating or at top speed), `IIdealLineService`
  / `IdealLineService` (track edges + the car's laps on any track → profile → line → speed → lap; cached; failures
  logged → `Failed`). DI in CompositionRoot; tests: `FakeIdealLineService` (`UiTestContext.IdealLine`). 
- Real-data check (Monza junior, MX5, 4 laps): ideal 58.9 s vs best 61.93 s; lateral grip now only from real
  cornering (≥ half the car's overall lateral limit, ≥ 10 samples per bin; 692580e).
- S3c Task 5 done: Telemetry tab `#ref-tab-ideal` (enabled once `IIdealLineService` returns a lap — computed in the
  background on lap A selection, `_ideal`), `#ideal-summary` (time, potential, "zmierzone (n okr.)"/"szacunkowe"),
  B label "Idealna"; `ReferenceTab.Ideal`; the comparison uses the service's lap instead of the catalog. Checked
  visually with the real lap and file. 
- S3c final review (opus, fresh context): solver maths checked by hand (band, border, fixed rows), a 6.1 km
  uneven loop solves in ~0.8 s. Fixed with tests: NaN corridor line points (bridged ≤ 3 %, else EdgeGap) — they
  gave a 0:00 ideal lap; "Measured" label with estimated values; stale cache (key now has the edges' shape and the
  newest lap id); NotALoop/EdgeGap logged. Deferred minors in the ledger (one hint for every reason, no sign of
  the 400-iteration cap, Locate assumes the reference starts at 0, coarse curvature on 7 km tracks).
  Suite 996/996. Next: Task 6 — in-game test (needs the user's OK to restart PitChief), then the merge question
  (`feat/map-player` + `feat/s3c-ideal-line`; this branch contains both).
- S3c in-game feedback 1 (2026-11-04) done: "Linia AI" removed from the UI (B tab and map toggle); the map's
  button `#map-ideal-toggle` overlays the computed ideal line (dashed `.line-ideal`). Playback camera follows A's
  dot smoothly (centred every step, zooms to ±150 m from the whole track; player tick 33 ms). The AI-line backend
  stays in the code, unused. Flaky once: `TelemetryPageTests.Corner_table_sorted_by_loss_and_click_moves_cursor`.
- Title bar double click fixed (user 2026-11-04: the window jumped). The first press hands the mouse to Windows'
  move loop, so the browser's click count (Detail) is unreliable; `TitleBar` now sends every left press to
  `IWindowChrome.PressCaption()` (was `BeginDrag`) and the host decides with `UI/CaptionClicks` (system double-click
  time and rectangle): double click → maximize/restore, otherwise drag.
  After S3c: replace CrewChief with PitChief's own spotter with a built-in AI model (user, 2026-11-04).

## S3 in short (what exists now)

- **Comparison model** (`src/PitChief.Telemetry/Comparison/`): every lap as `ComparableLap` on the 500-point grid
  (i × L / 500, last point one step short of the line). `FieldLapResampler` puts a rival's path on it (pedals NaN).
  `SpeedMarkers` = brake / minimum / throttle from speed. `MiniSectors` (20 slices, `TimeAt` public).
  `ReferenceCatalog`: B tabs Mine / Rivals (bests by name) / Fastest / **Optimal** / **AI line**; Optimal and AI are
  built on load from `ReferenceOption.Parts` and cached by their parts. `CarNames.Same` matches player vs rival cars.
  `OptimalLapBuilder`: best of each slice among suitable laps (valid, coverage ≥ 0.85, a time at every point of the
  slice), A included; `ComparableLap.SectorSources`. `SectorComparison` = live/saved sector table (up to 4 drivers).
- **Track data** (`src/PitChief.Telemetry/Track/`): `AcTrackData` reads AC `fast_lane.ai` v7 (geometry only — its AI
  speeds are not a lap time), `AcFolder` (setting `AppSettings.AssettoCorsaFolder`, else Steam registry +
  libraryfolders.vdf), `TrackModelBuilder` (corridor from laps: median line, 1st/99th percentile ± 0.5 m, ≥ 3 laps;
  AI line = median of ≥ 3 rivals' bests), `TrackDataService` (AC file first, else the corridor saved in
  `track_models`, rebuilt after 5 new laps). Schema **v4** = table `track_models`.
- **Analysis**: `CornerDetector` = speed corners + corners from the track's shape (≥ 20°, closed laps), maps versioned
  (`CornerDetector.Version` 2). `LapAnalyzer` reads pedal-less laps from speed. `Coach.Hints` = top 3 losses
  ≥ 0.05 s with brake / apex / throttle / line rules (`CoachCard`).
- **Gaps** (`Field/GapTimer`): timed from race distance; a lap correction not undone within 2 s rebases the car onto
  the game's counter (AC does not count the start crossing for cars gridded behind the line).
- **UI**: Telemetry page (no max width) = compare bar with B tabs → **racing line map first, full width**
  (`RacingLineMap`: key A/B, dark ribbon or real track surface + edges, mini-sector tint, brake bars across the
  track, corner numbers outside, min/throttle when zoomed, AI-line toggle, zoom/pan/RESET, cursor shared with
  charts) → coach card → charts → mini-sector table (source column for Optimal) and corner table → saved sector
  comparison. Standings has a "Porównanie sektorów" tab. Settings → PitChief has the AC folder.
- **Visual checks without the app**: render a component with bUnit, wrap its markup with `glass.css` + `app.css`,
  serve it from the scratchpad and screenshot with headless Edge (`msedge --headless=new --screenshot`). While
  PitChief runs, its `bin` is locked: build the host with `-o <scratch folder>` to check it compiles.

## S2 in short (what exists now)

- Store v3: `drivers`, `field_laps` (rival laps with a float32 path: distance, time, X, Z, speed), player laps get
  `s1_ms..s3_ms`. Migration copies `sessions.db.v2.bak` once and runs in one transaction; failure → `MigrationFailed`.
  `GetSessionsAsync` lists only sessions with player laps (rival laps also create sessions).
- `Telemetry/Field`: `SectorBoundaries` (learned from the player's sector changes), `SectorClock` (rival sectors for AC,
  which gives none), `FieldRecorder` (rival laps), `GapTimer` (gaps timed from race distance), `FieldService`
  (queue, batched saves 2 s / 50 laps, standings view ≤ 4×/s), `StandingsView`.
- UI: `/standings` ("Wyniki"), `FieldTable` on Live (all rivals), Diagnostics card "Dane rywali" (delete older than N days).

## Facts learned the hard way (do not rediscover)

- SimHub `GetGamedata` has no opponents; the field is in `GetLeaderboarddata`. AC needs the CrewChiefEx app
  (`python.ini [CREWCHIEFEX] ACTIVE=1`) for the field.
- LMU: an opponent's lap count changes at ~99.99 % of the lap (a packet before the distance resets); AC resets the
  distance first. Cut laps where the distance wraps, not on the counter.
- AC opponents give no sectors and no speed; AC's leaderboard repeats positions for consecutive packets.
- SimHub's `GamePaused` stays false through an LMU pause; a pause = field and player frozen while PacketTime runs.
- SimHub gaps (`GaptoLeader`, `GaptoPlayer`) are estimates, up to ~2 s off: PitChief times gaps itself (`GapTimer`).
- `EndReplay` used to let the replay's queued tail pass as live data: services read `BridgeService.DeliveringReplay`.
- Player: lap clock and distance reset one packet before CurrentLap changes; sector times update with LastLapTime.
- CrewChief silent in LMU when `limit_available_games` lacked the game; in AC when `messages_volume` was 0.
- AC race start: cars gridded behind the line cross it without the lap counter counting (pct 0.996 lap 1 → 0.0 lap 1).
- AC `fast_lane.ai` (v7) uses the same world X/Z as SimHub (no transform); extra[6] width lies on the (-tz, tx) side;
  its AI speeds are far too low to give a lap time (125 s vs 62 s at Monza junior).
- SimHub marks no car as AI (AC and LMU); the game id of AC sessions is `AssettoCorsa`.
- Player and rival car names differ (AC display name vs `ks_` id; LMU livery names): compare with `CarNames.Same`.
- The `ac-field` fixture's leaderboard was glued from a separate capture (rival timing uneven): check rival speed
  and markers on `lmu-field`.
- Bash heredocs in this environment can drop backslashes: write files with the Write tool.

## Rules from the user (always)

- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` (or your own model line); `git add` with
  explicit paths; never commit `spikes/` (scratch dir) or `.superpowers/`. No push. Branch per milestone, merge to
  `master` only after the user agrees.
- Tests never touch the real Documents, %APPDATA%, Start menu, CrewChief or SimHub installs.
- No CrewChief update and no UAC actions without consent. Closing a running PitChief needs the user's OK each time.
- When SimHub is not running, PitChief only informs (never starts it).
- Live table lists **all** rivals, not only the nearest. Rival history is saved. Racing-line view = map + speed.
- Execution mode the user chose for S1/S2: native (one model implements) with reviews (fresh reviewer per slice +
  final whole-branch review); TDD (test first, watch it fail).
- **After every finished task, update this file.**

## Build, test, run

- Tests: `dotnet test tests/PitChief.Tests` (818 tests, ~15 s). Must be green before every commit.
- Host build while PitChief runs: `dotnet build src/PitChief.Host -p:OutDir=<temp>/hostbuild/` (0 warnings required;
  TreatWarningsAsErrors is on).
- Run: `src/PitChief.Host/bin/Debug/net10.0-windows10.0.17763.0/PitChief.exe` (close the running one first, with OK).
- Fixtures: `tests/PitChief.Tests/Fixtures/SimHub/` (`ac-laps`, `lmu-laps`, `ac-field`, `lmu-field` .pcrec = gzip,
  one RecordedEvent JSON per line; kinds `simhub`, `simhub-lb`, `shm`). Test helper `TestSupport/SimHubRecording.cs`.
- Executor workspace (git-ignored): `.superpowers/sdd/<plan>/progress.md` = ledger of rulings per task.

## Open items

1. **Gaps not re-checked in game**: `33b367e` times gaps from positions and shows "Do auta przed" before "Do lidera";
   the user merged without checking. Check them at the next AC session. PitChief was still running a build from
   before that fix — rebuild and restart only with the user's OK.
2. ~~Merge S2~~ — done (d46e18f).
3. **Radio test on Start does not make CrewChief speak** (F15 bound to `press_to_replay_the_last_message`, SendInput
   scan code, 150 ms hold). The user set it aside for now.
4. LMU not tested in S2 (the user is not testing LMU for now).
5. Deferred minors (S2): log warning every 2 s while the store is unavailable; MigrationFailed text mentions a `.bak`
   even when the backup failed; own row on Standings says "no laps"; class filter can keep a vanished class; Live
   table sticky header translucent; new session with no field shows the old drivers for one update; pending rival laps
   flushed only by a snapshot or on exit; replay round-trip clears the live session's in-view laps; one throwing
   `Changed` handler skips the others.
6. **S3b not tested in game**: checklist `docs/superpowers/spikes/2026-11-04-smoke-s3b.md` (Optimal, AI line,
   track edges, coach, AC folder setting, plus the S3a re-test items: gaps from a grid start, 4 corners at Monza
   junior). The database moves to v4 on first use; an S3a/S2 build can no longer open it.
7. **Deferred minors (S3)**: all listed in `docs/superpowers/spikes/2026-11-04-s3-decisions.md`; the most visible:
   Optimal/AI build failure shows the generic "no point data" message; a configured AC folder cannot be cleared
   and "found through Steam" shows even when AC is not found; "RESET" on the map not localised; the B label has no
   car or gap.
8. **Next milestone candidates** (ask the user): S3b in-game fixes; LMU test of the learned corridor; the radio test
   (item 3); CrewChief 4.19.5.8 update is available (never update without the user's consent).
