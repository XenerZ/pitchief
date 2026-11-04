# PitChief — handoff for the next AI model

Read this first. **Update it after every finished task** (what changed, the state, the next step): the user wants any
model to be able to pick the work up from this file alone. Last updated: 2026-11-04, after the map player and S3c (ideal line) were merged to `master`.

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
- **Map player + S3c** (racing line computed from the track): done, tested in game by the user, **merged to
  `master`** (2026-11-04). Spec `docs/superpowers/specs/2026-11-04-pitchief-s3c-ideal-line-design.md`, plan
  `docs/superpowers/plans/2026-11-04-pitchief-s3c-ideal-line.md`, smoke `docs/superpowers/spikes/2026-11-04-smoke-s3c.md`,
  decisions and review findings `docs/superpowers/spikes/2026-11-04-s3c-decisions.md`. Branches deleted.
- **S4 (own spotter, engineer and voice conversation instead of CrewChief)**: designed, spec
  `docs/superpowers/specs/2026-11-04-pitchief-s4-spotter-design.md` written and committed, **waiting for the
  user's review**. User decisions: scope = spotter + engineer + voice conversation; local AI model; local neural
  voice (Piper); CrewChief optional during the transition (removed in S4c); helper processes (llama-server). **Change
  from the user: the spotter speaks pre-generated, saved phrases, not live synthesis** — the spec extends this to the
  engineer (numbers assembled from recorded pieces, like CrewChief) and keeps live Piper only for the free-text
  conversation answers in S4b (flagged in spec §1 for the user to confirm). Stages: S4a (phrase pack + spotter +
  engineer + playback + Settings), S4b (conversation), S4c (CrewChief removal). The user approved the spec (2026-11-04; the conversation-voice question in spec §1 is still open — default: live Piper in S4b). **S4a plan written:** `docs/superpowers/plans/2026-11-04-pitchief-s4a-spotter-engineer.md` (11 tasks; stops for consent: Piper + voice downloads in Task 3, NAudio in Task 8), waiting for the user's review and choice of execution mode.

## Current work

- S4a in progress on branch `feat/s4a-radio` (Native execution of `docs/superpowers/plans/2026-11-04-pitchief-s4a-spotter-engineer.md`; ledger of rulings in `.superpowers/sdd/2026-11-04-pitchief-s4a-spotter-engineer/progress.md`, git-ignored). Done: Tasks 1, 2, 4–8 (incl. `NAudioOutput`, package NAudio.WinMM 2.2.1), Task 3 steps 1–4 (phrase lists, `tools/PitChief.PhraseGen`), Task 9 part 1 (CrewChief mute in `SpotterLaunchStep`). User consented (2026-11-04) to download Piper + voices + NAudio; Piper and voices gosia/darkman/mc_speech/alan are in the session scratchpad (not in the repo); samples sent to the user (`docs/superpowers/spikes/voice-samples/`, not committed). **Open decision (2026-11-04): the user wants the voice generated from any voice sample (voice cloning)** — proposed Chatterbox Multilingual (MIT, Polish, zero-shot from ~10 s of audio, GPU) as a generator used in place of Piper, packs still pre-generated; waiting for the user to choose where it runs. Left: Task 3 steps 6–8 (voice choice, packs), Task 9 part 2 (wiring in CompositionRoot/App), Task 10 (Voice settings), Task 11.

## S3c and the map player in short (what exists now)

- **Ideal line** (`src/PitChief.Telemetry/Ideal/`): `CarPerformance` (the car's limits by 20 km/h from the player's
  laps of that car on any track: lateral from real cornering only, braking, acceleration, 98th percentile, < 3 laps →
  Estimated 1.2/1.0/0.4 g — kept as a named type for a future car-setup module), `MinCurvatureLine` (∫κ² ds within the
  edges less 1 m, adaptive Levenberg-Marquardt, direct O(N) cyclic pentadiagonal solve, NaN corridor points bridged;
  Monza junior 0.3 s, 6 km ~0.8 s), `SpeedProfile` (corner limit + forward/backward passes with a friction ellipse),
  `IdealLapBuilder` (on the player's grid, pedals from the profile, `ComparableSource.Ideal`), `IdealLineService`
  (cached by track shape + newest lap). Monza junior, MX5: ideal 58.9 s vs the player's best 61.9 s.
- **Telemetry page**: B tab "Idealna" (`#ref-tab-ideal`, computed in the background on lap A) with `#ideal-summary`;
  the map's button `#map-ideal-toggle` overlays the ideal line. **The AI line is not shown any more** (user: not
  needed); its backend (`TrackModelBuilder.AiReference`, catalog `AiLine`) is still in the code, unused by the UI.
- **Map player** (`Components/LapPlayer.razor`): ⏮ ▶/⏸ slider speed; the map's position is a time (`CursorTime`),
  A's dot and B's ghost where each lap was then; hovering does not move it; while playing the map follows A's dot
  (zooms to ±150 m, centred every step, 33 ms tick); key buttons `#map-show-a/b` hide a lap.
- **Window**: title bar presses go to `IWindowChrome.PressCaption()`; the host decides drag or maximize with
  `UI/CaptionClicks` (system double-click time and rectangle).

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
6. **S3b items not tested in game** (the user tested S3c on top of it and merged): checklist `docs/superpowers/spikes/2026-11-04-smoke-s3b.md` (Optimal, AI line,
   track edges, coach, AC folder setting, plus the S3a re-test items: gaps from a grid start, 4 corners at Monza
   junior). The database moves to v4 on first use; an S3a/S2 build can no longer open it.
7. **Deferred minors (S3)**: all listed in `docs/superpowers/spikes/2026-11-04-s3-decisions.md`; the most visible:
   Optimal/AI build failure shows the generic "no point data" message; a configured AC folder cannot be cleared
   and "found through Steam" shows even when AC is not found; "RESET" on the map not localised; the B label has no
   car or gap.
8. **Next milestone**: own spotter with an AI model instead of CrewChief (see Milestones). Other candidates: LMU test
   of the learned corridor and ideal line; the radio test (item 3); CrewChief 4.19.5.8 update is available (never
   update without the user's consent).
9. **Deferred minors (S3c + player)**: in `docs/superpowers/spikes/2026-11-04-s3c-decisions.md` — one hint text for every
   reason the ideal line is unavailable; no sign when the solver hits its 400-iteration cap; `IdealLapBuilder` assumes
   the reference starts at distance 0; coarse curvature on 7 km tracks. Flaky (seen once):
   `TelemetryPageTests.Corner_table_sorted_by_loss_and_click_moves_cursor`.
