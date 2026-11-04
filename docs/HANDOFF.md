# PitChief — handoff for the next AI model

Read this first. **Update it after every finished task** (what changed, the state, the next step): the user wants any
model to be able to pick the work up from this file alone. Last updated: 2026-11-03, after the S3a plan was written
(waiting for the user's review and choice of execution mode).

## What PitChief is

A Windows companion app for sim racing (AC = Assetto Corsa, LMU = Le Mans Ultimate). All live data comes from
**SimHub** (web API on port 8888; works with the Free licence at 10 Hz and the paid one at 60 Hz). **CrewChief V4**
(E:\GRY\CrewChief) stays only as the spotter/radio; the app is built so CrewChief can be dropped later. UI in **Polish and
English**. The user writes in Polish; answer in Polish.

- Repo: `E:\GRY\PitChief` (git, **no remote — never push**). CrewChief install: `E:\GRY\CrewChief`. SimHub:
  `D:\Programy\SimHub`.
- Stack: .NET 10, WPF host + BlazorWebView UI, xUnit + bUnit (UI tests in collection `"UI"`), SQLite.
- Data: `%APPDATA%\PitChief\sessions.db` (schema v3), logs `%APPDATA%\PitChief\logs\pitchief-YYYYMMDD.log`,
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
- **S3** (next): spec written, **waiting for the user's review**:
  `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md`. Modelled on go-fast.gg and Track Titan.
  A = player's lap; B = my best / a rival's best / fastest recorded / optimal (stitched from the best of 20
  mini-sectors) / AI line. Map with two lines, brake/min-speed/throttle markers (from speed), mini-sectors, zoom, cursor
  shared with charts; sector comparison of up to 4 drivers live (Standings tab) and saved (Telemetry); coach (top 3
  losses with a tip). Track edges + AI line: AC from `content/tracks/<track>/<layout>/ai/fast_lane.ai` (AC install
  `F:\Steam\steamapps\common\assettocorsa` on this PC); **LMU (encrypted track files) from driven laps** (corridor of
  all cars + median AI line), schema v4 `track_models`. Split into two plans: **S3a** comparisons, **S3b** optimal +
  track data + coach. Spec accepted by the user. **S3a plan:** `docs/superpowers/plans/2026-11-03-pitchief-s3a-comparisons.md`
  (8 tasks, branch `feat/s3a-comparisons`), waiting for the user's review + execution mode (S1/S2 were native +
  reviews). Car names differ between player and rivals (AC display name vs `ks_` id; LMU livery names) → normalised
  name match, else all rivals of the track. The rival laps from the 2026-11-03 AC test were deleted by the user's
  0-day cleanup; tests use the `ac-field`/`lmu-field` fixtures.

## Current work

- **S3a in progress** on branch `feat/s3a-comparisons` (executor: native, reviews after Tasks 3-4 and 6-7 + final).
  Ledger (git-ignored): `.superpowers/sdd/2026-11-03-pitchief-s3a-comparisons/progress.md`.
- Done: Task 1 (`ComparableLap`, `FieldLapResampler` in `src/PitChief.Telemetry/Comparison/`); Task 2
  (`ITelemetryStore.GetTrackFieldLapsAsync` → `TrackFieldLap`, cap 500; `CarNames.Normalize/Same`).
  Task 3 (`SpeedMarkers` from speed; `LapAnalyzer` reads both laps from speed when either has no pedals).
- Learned: the `ac-field` fixture's leaderboard was recorded by a separate process and glued on, so its rival timing
  is uneven (speeds swing ±40 km/h); use `lmu-field` (game gives rival speed) for rival speed/markers checks.
  Task 4 (`MiniSectors` 20 slices; `IReferenceCatalog`/`ReferenceCatalog`: Mine / rival bests by name / Fastest,
  paths read only on load; registered in CompositionRoot + UiTestContext).
  Task 5 (`Components/RacingLineMap.razor` + `wwwroot/js/racingline.js` `pitchiefMap.toSvg`; shared
  `Components/TrackProjection.cs`, `TrackMap` uses it). Map not yet seen in the real WebView (Task 8 smoke).
- Review of Tasks 3-4 done and fixed (7ab982f): signed marker offsets, rival grid = player grid (i × L / 500),
  `MiniSectors.Compare(a, lapTimeA, b, lapTimeB, trackLength)`, track rival laps ≤ 20 per driver without in/out laps,
  valid laps first for Fastest. Known flaky (untouched): `RecordingTests.Replay_with_positive_speed_waits_and_honours_cancellation`.
  Task 6 (Telemetry page: B tabs Mine/Rivals/Fastest via `IReferenceCatalog`, `RacingLineMap` replaces the loss
  map, mini-sector table, map ↔ charts range and cursor sync — `charts.js` `setRange` + `OnChartCursor`). The logic
  stayed in `TelemetryPage.razor` (no `LapComparisonPanel`, see ledger). Colours: A blue #5AC8FA, B orange #FF9F0A
  (the charts' colours).
  Task 7 (`SectorComparison` + `Components/SectorComparisonTable.razor`; Standings tab "Porównanie sektorów";
  Telemetry card `#saved-sector-comparison` — a rival's lap click becomes B; `FieldService` now adds the player's own
  finished laps (time, sectors) to their row in memory, never saved).
- Review of Tasks 5-7 done and fixed: the player's lap waits for a late LastLapTime (FieldService), the map lays
  out only when corners/markers/sectors change, a click released before the pointer position arrives no longer
  pans, the Standings comparison returns to default drivers on a new session.
- Final whole-branch review done and fixed: "B → live reference" only for a B from Mine, a failing rival read
  leaves Rivals/Fastest empty instead of hiding the comparison, faster rival = red in the sector table too,
  "Fastest" only when faster than A, speed-based comments need ≥ 2 grid steps. Deferred minors are in the ledger.
- Task 8 smoke (2026-11-04, `docs/superpowers/spikes/2026-11-04-smoke-s3a.md`): tables/comments work; three
  problems to fix before merge: (1) racing line map unreadable — no A/B legend, lines and brake markers hard to read,
  corner numbers on the track; the user wants the go-fast.gg / Track Titan look and numbers outside the line;
  (2) not every corner is listed; (3) Standings gaps still wrong (interval +62 s while gap to leader +6.9 s).
- (3) fixed (81afc2e): AC does not count the start crossing for cars gridded behind the line (pct 0.996, lap 1 → 0.0,
  lap 1; seen in `%LOCALAPPDATA%/PitChief/recordings/simhub-ac2-leaderboard.jsonl.gz`), so `GapTimer` kept them a lap
  ahead all race. Now a lap correction not undone within `GapTimer.CounterLag` (2 s) moves the car's history onto the
  game's counter. Tests: `Field/GapTimerTests.cs`.
- (2) fixed: `CornerDetector` = speed corners (unchanged ranges) + the track's shape (X/Z, closed laps only): a
  stretch turning one way ≥ 20° (rate ≥ 0.1°/m) with no speed corner adds one — its slowest point when the speed
  recovers on one side only (long corner), else its tightest (flat out). Monza 66 junior: 2 → 4 corners. Stored maps
  carry `CornerDetector.Version` (2); an older map reads as null → TelemetryService recomputes, the Telemetry page
  detects on lap A.
- (1) done: `RacingLineMap` in the go-fast / Track Titan style — key above the map (`LabelA` / `LabelB`, same text
  as the charts), dark track ribbon (`.track-ribbon`) tinted by mini-sector (butt caps, bands joined to the next
  sector's first point), thin lines with a dark halo, braking as a bar across the track (`line.marker.brake`, normal
  from `Outward`), corner numbers outside the corner (`LabelOffset` 64, leader line `.corner-leader`, view box widened
  by `LabelMargin`), min/throttle marks only when zoomed (`svg.overview` + CSS). The marker legend moved into the
  component (`MarkerZoomHint`). Checked visually on a real Monza lap (bUnit markup + app CSS, headless Edge).
- Rebuilt and restarted for the re-test (PID 12300, 2026-11-04). Next: the user's re-test (gaps from the grid start,
  4 corners at Monza junior, the map), then the merge question.
- **S3b plan written** (2026-11-04): `docs/superpowers/plans/2026-11-04-pitchief-s3b-optimal-track-coach.md`, 9 tasks
  (fast_lane.ai + AC folder, learned corridor + AI line, schema v4 `track_models`, optimal lap, `TrackDataService`,
  Optimal/AI references, UI, coach, smoke). Step-0 findings added to the spec as §4.3a: `fast_lane.ai` v7 layout,
  coordinates equal SimHub's (no transform), extra[6] on the `(-tz, tx)` side, AI speeds in the file unusable for
  time (125 s vs 62 s) → file gives geometry only, timed AI line from rivals' laps; SimHub has no AI flag. S3b runs
  Native on `feat/s3b-optimal` (from `feat/s3a-comparisons`); ledger `.superpowers/sdd/2026-11-04-pitchief-s3b-optimal-track-coach/progress.md`.
- S3b Task 10 done (user request, run first): `#racing-line-card` is the first card of the comparison, outside
  `.telemetry-grid`, class `wide`; the Telemetry page has no max width (`.telemetry.page { max-width: none }`), map
  `max-height: 78vh`. - S3b Task 1 done: `PitChief.Telemetry.Track` — `TrackGeometry` (Line/Left/Right, Source), `AcTrackData.Read` (v7,
  null + log otherwise) and `FindFastLane` (split id on - and :), `AcFolder.Find` (setting, else Steam registry +
  libraryfolders.vdf), `AppSettings.AssettoCorsaFolder`. Checked on the real Monza junior file (1566 pts, 2394 m).
  Test helper `TestSupport/FastLaneFile` writes synthetic files. 
- S3b Task 2 done: `TrackModelBuilder.Corridor` (median line, edges at 1st/99th percentile of sideways offsets
  ± 0.5 m, ≥ 3 laps; LMU field ≥ 98 % inside) and `AiReference` (one best lap per driver, ≥ 3 drivers, median
  position/time/speed, `ComparableSource.AiLine`); `ComparableSource.Optimal` added. 
- S3b Task 3 done: **schema v4** — table `track_models(game, track, length_m, edges, laps_used, updated_at)`
  (corridor only), `TrackModel` + `TrackGeometryCodec` (float32 LE), `ITelemetryStore.Get/SaveTrackModelAsync`; a v3
  database is copied to `sessions.db.v3.bak` and migrated. 
- S3b Task 4 done: `OptimalLapBuilder.Build(laps, L)` → `OptimalLap(Lap, Sources)`: per mini-sector the fastest
  suitable lap (valid, coverage ≥ 0.85, a time at every grid point of the slice incl. both ends), points stitched,
  times continued; `MiniSectors.TimeAt` now public. 
- S3b Task 5 done: `ITrackDataService` / `TrackDataService` → `TrackData(Edges, AiLine, EdgesNeedMoreLaps)`: AC
  (`AssettoCorsa`) from fast_lane.ai (cached per file), else the learned corridor from the track's laps (player ≤ 10
  sessions × 20, rivals ≤ 5 per driver) saved in `track_models` and rebuilt when the lap count changes. DI in
  CompositionRoot; tests use `FakeTrackDataService` (`UiTestContext.TrackData`) and `TestSupport/LogSink`. While
  PitChief runs, build the host with `-o` to a scratch folder (its bin is locked). 
- S3b Task 6 done: `ReferenceTab.Optimal/AiLine`, `ReferenceList.Optimal/AiLine` (time NaN until loaded),
  `ReferenceOption.Parts`, `ComparableLap.SectorSources`; `LoadAsync` builds the optimal (A + Mine valid + same-car
  rivals ≤ 5 each) or the AI line (one best per same-car rival, ≥ 3). 
- S3b Task 7 done: Telemetry tabs `#ref-tab-optimal` / `#ref-tab-ai` (disabled with hints), `#optimal-summary`
  (time + potential vs the best valid player lap), mini-sector `.mini-sector-source` column, B label "Optymalne" /
  "Linia AI"; track data fetched in `CompareAsync` (`CompareView.Track`, `SourceB`, `SectorSources`, `TimeB` from the
  loaded lap). `RacingLineMap` + `Edges` (even-odd `.track-surface` + two `.track-edge`, `svg.has-edges` → 11 px
  sector band), `AiLine` (dashed `.line-ai`, toggle `#map-ai-toggle`, off by default), `EdgesNote` (`#map-edges-note`).
  Settings → PitChief: `#pc-ac-folder` (needs content/tracks, no restart). Checked visually with the real Monza file.
  
- S3b Task 8 done: `Coach.Hints` (≥ 0.05 s, top 3; rule = largest of brake ≥ 8 m / apex ≥ 3 km/h / throttle ≥ 8 m
  by weight, else line gap entry→apex; mini-sectors mostly inside a losing corner skipped → `LostOnStraight`),
  `CoachCard` (`#coach-card .coach-hint`, click → map/charts range) right under the map (ruling: the user wanted
  the map first). `CompareView.Hints`. 
- S3b final review (opus, fresh context): no Critical; 4 Important fixed with tests — AI-line map relayout per
  render (`CompareView.AiLine` now built once), surface fill across edge gaps (surface only for unbroken edges),
  Optimal/AI cache in `ReferenceCatalog` + corridor rebuilt only after `TrackDataService.RebuildAfterLaps` (5) new laps,
  coach needs a line gap ≥ 1.5 m. 7 deferred minors are in the ledger (`final-review.md` has the full report).
  Suite 952/952. S3b build started for the in-game test (PID 13960, 2026-11-04 11:06); checklist
  `docs/superpowers/spikes/2026-11-04-smoke-s3b.md`. Next: the user's test, fill the report, fixes, merge question
  (S3a and S3b both unmerged; S3b contains S3a).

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
6. **S3a**: plan waiting for review (see Milestones); S3b plan after S3a.
