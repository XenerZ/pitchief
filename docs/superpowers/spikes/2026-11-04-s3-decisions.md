# S3 (S3a + S3b) — executor decisions and review findings

Copied from the git-ignored SDD ledgers before they were deleted at the merge (2026-11-04). Format: `Ruling: <decision> — <why> — <cost if wrong>`; `minor (deferred)` = review findings left for later; `fixed` = review findings fixed with a test that failed first.

## S3a

- Pre-flight:
- | T1 → T4/T6 | ComparableLap, FieldLapResampler.Resample(path, lapTime, trackLength) | consistent |
- | T2 → T4 | GetTrackFieldLapsAsync, TrackFieldLap, CarNames.Same | consistent |
- | T3 → T5/T6 | CornerMarkers, SpeedMarkers.Find(lap, corner); LapAnalyzer.Compare unchanged signature | consistent |
- | T4 → T5/T6/T7 | MiniSector, MiniSectors.Compare, ReferenceOption/ReferenceList/IReferenceCatalog | T7 "click rival lap → B" needs a ReferenceOption for a field lap — constructible from TrackFieldLap fields; consistent |
- | T5 → T6 | RacingLineMap params (A, B, Corners, Markers, MiniSectors, CursorDistance, Range, OnCursor, OnRangeChanged) | consistent |
- | T6 → T7 | LapComparisonPanel hosts the saved sector card and accepts a B pick | T7 adds a parameter/handler to T6's component — consistent (T7 modifies it) |
- Task 1: Ruling: added test Comparable_lap_reports_map_and_coverage; grid ends anchored at 0 m/0 s and track length/lap time with the nearest sample's position and speed — cost if wrong: ≤ one sample spacing of position error at the line.
- Task 3: Ruling: the recording cross-check runs on lmu-field, not ac-field, and requires ≥ 70 % of corners' braking points within 40 m (apex within 60 m on all) — the ac-field leaderboard was recorded by a separate process and glued on (rival speeds swing ±40 km/h), and player vs AI genuinely brake differently on some corners — cost if wrong: a marker bug affecting < 30 % of corners would pass.
- Task 3: Ruling: resampled rival speed = the samples' speed (LMU: the game's; AC: coordinate speed) and, only where that is missing, speed from the lap's own clock over ±4 grid points — time-derived speed smooths braking zones by ±20 km/h in LMU — cost if wrong: AC rival speed traces keep the recorder's 0.5 s-averaged coordinate noise.
- Task 3: Ruling: LapAnalyzerTests.Missing_pedal_data_gives_null_point_diffs replaced by Missing_pedal_data_reads_the_points_from_speed (spec §2.3 now reads pedal-less laps from speed; the plan's "existing tests unchanged" did not foresee this one) — cost if wrong: none.
- Task 3: Ruling: added A_corner_without_a_speed_drop_has_no_braking and Missing_sample_speed_comes_from_the_lap_clock (the latter written after the code: guards the fallback) — cost: none.
- Task 4: Ruling: ReferenceOption carries its source record (PlayerLap / FieldLap init properties) so LoadAsync needs no second lookup; rivals are grouped by name (RivalLaps keyed by StoredDriver.Name), not by driver key, because a driver's key is per session — cost if wrong: two different drivers with the same name merge into one entry.
- Task 4: Ruling: rival in/out laps are excluded from the offered rivals as well as partial ones (spec: "not Partial"; plan Global Constraints: in/out never count to bests) — cost if wrong: a rival's pit-lap line cannot be chosen.
- Task 4: Ruling: "Fastest" considers only same-car rivals; with no matching rival it is the player's best — the plan's Fastest = record vs matching rivals — cost if wrong: none.
- Task 4: Ruling: catalog tests run on FakeTelemetryStore (FieldPaths + FieldPathReads added) instead of SQLite; the store query itself is covered by Task 2 — cost if wrong: none; added Mine_lists… and A_rival_lap_with_too_little_path_does_not_load.
- Task 5: Ruling: pointer → SVG coordinates go through a small script (wwwroot/js/racingline.js, pitchiefMap.toSvg via getScreenCTM) — Blazor knows only client pixels — cost if wrong: hover/wheel/pan need JS; without it the map still draws and clicks zoom.
- Task 5: Ruling: markers and corner marks scale with the zoom so they keep their on-screen size; lines use non-scaling strokes — cost if wrong: cosmetic.
- Task 5: Ruling: added tests Clicking_a_mini_sector_zooms_around_its_middle, Cursor_distance_puts_a_dot_on_each_line, Range_from_outside_zooms_the_map — cost: none. Not yet checked in the real WebView (Task 8).
- Review T3-4: fixed 1 — A_lap_whose_minimum_comes_before_the_corner_apex_gets_no_lap_long_offsets RED (2988 m) → GREEN; 2 — The_same_lap_as_player_and_as_rival_compares_as_equal RED→GREEN; 3 — Sum_equals_the_lap_time_difference_for_player_shaped_laps RED→GREEN (MiniSectors.Compare now takes both lap times — signature change from the plan); 4 — Track_field_laps_keep_slower_drivers_and_skip_pit_laps RED→GREEN (per-driver cap 20, in/out skipped in SQL); 5 — Fastest_is_never_an_invalid_lap RED→GREEN. Suite 862/862 (4 of 5 runs; one run had RecordingTests.Replay_with_positive_speed_waits_and_honours_cancellation fail — wall-clock test, untouched, flaky).
- Review T3-4: Ruling: tests whose expectations assumed the old rival grid end (last point = lap time) were adjusted to the player grid (last point one step short; AC path clock vs game time −0.05 s allowed) and Track_field_laps_are_capped now uses 26 drivers — cost: none.
- Review T3-4: minor (deferred): NaN hole across a braking zone can move a rival's brake marker; a single >5 km/h speed reversal inside braking ends the search early; corners across the line on the rival grid; TimeAt(0) handled (now 0), leading-NaN slice 1 fine; ReferenceOption.HasPath always true.
- Task 6: Ruling: no LapComparisonPanel component — the comparison logic stays in TelemetryPage.razor, with the old #ref-b select as the "Mine" tab — extracting it would rewrite a tested flow (13 tests on #ref-b, live-reference buttons, refresh/resync) for no user-visible gain; tests are in TelemetryRacingLineTests.cs (not LapComparisonPanelTests.cs) — cost if wrong: the page file is larger (~800 lines).
- Task 6: Ruling: the Mine tab keeps today's default (session best, else record) instead of the plan's "default = record" — existing tested behaviour — cost if wrong: one click to pick the record.
- Task 6: Ruling: map colours follow the existing charts (A blue #5AC8FA, B orange #FF9F0A) instead of the spec's "A orange, B blue" — A and B must look the same on the map and the charts — cost if wrong: cosmetic.
- Task 6: Ruling: the loss-coloured TrackMap card is replaced by the racing line map; TelemetryPageTests.Track_map_is_coloured_by_loss_and_corner_click_moves_cursor became Racing_line_map_shows_mini_sectors_and_a_corner_row_click_moves_the_cursor (a corner on the new map zooms; a corner table row moves the cursor and zooms) — cost if wrong: none.
- Task 6: Ruling: zoom and cursor reset only when A or B changes (compare key), not when the same pair is recompared after a refresh — a store refresh mid-zoom wiped it (found by the tests) — cost if wrong: none.
- Task 7: Ruling: FieldService now adds the player's own finished laps (time; sectors when they add up within 0.1 s; InLap when in the pit lane) to the player's row in memory, never saved — the live comparison needs the player's laps and FieldService had none (also fixes S2 deferred minor "own Standings row shows no laps") — cost if wrong: the first lap after PitChief starts is skipped.
- Task 7: Ruling: DriverLaps.Laps uses a DriverLap record struct instead of the plan's tuple list; the saved card lives on TelemetryPage (no LapComparisonPanel, Task 6 ruling) with the player keyed "\u0001player"; defaults for a saved session = player + 3 fastest rivals (no positions in the store) — cost if wrong: none.
- Task 7: Ruling: TDD slip — SectorComparison.cs was written before its tests had been run; verified afterwards by mutation (NotForBests = None → Best_sectors… fails; TrackPlayerLap disabled → The_players_laps… fails) — cost: none.
- Review T5-7: Ruling: re-graded 4 (map pans with no button held) and 7 (table left with no columns and no way back) to Important.
- Review T5-7: fixed 1 — A_player_lap_time_one_packet_late_is_waited_for RED→GREEN; 2 — Moving_the_cursor_does_not_lay_the_map_out_again RED→GREEN (+ charts.js reports only a changed cursor index); 4 — A_click_released_before_the_pointer_position_arrives_does_not_pan RED→GREEN; 7 — A_new_session_brings_the_default_drivers_back RED→GREEN. Suite 883/883 twice.
- Review T5-7: minor (deferred): 3 wheel-event bursts drift the zoom anchor; 5 a recreated map ignores a kept Range; 6 charts' own RESET/wheel/cursor shift not reported back (same row click then does not re-zoom them); 8 saved-card lap buttons inert without lap A, saved card and B lists not refreshed for the live session; 9 corner marks no keyboard handler, "RESET" not localised, NaN mini-sector diff opacity, duplicate driver columns allowed, VisibleRange across the line zooms charts out.
- Final: Ruling: re-graded 3, 4 and 5 to Important — each tells a driver the wrong thing (green meaning "the rival beats you", "Fastest" slower than A, "brake 11 m earlier" on every corner).
- Final: fixed 1 — The_live_reference_b_button_is_only_for_a_b_from_mine RED→GREEN; 2 — A_failing_rival_read_keeps_the_own_lap_comparison RED→GREEN; 3 — A_faster_rival_is_red_like_in_the_rival_list RED→GREEN; 4 — There_is_no_fastest_when_a_is_the_fastest RED→GREEN; 5 — One_grid_step_of_difference_is_not_a_comment RED→GREEN (threshold max(8 m, 2 grid steps) when read from speed). Suite 888/888 twice, host 0 warnings.
- Final: minor (deferred): 6 map ▼/▲ from speed vs pedal-based comments can disagree in player-vs-player; 7 charts cursor report drops the last move within 50 ms; 8 B label without car/diff, last-lap and best-lap cells uncoloured (no yellow); 9 saved-card lap buttons offer partial/in/out rival laps; 10 the player's in-memory laps carry no validity (a cut lap can be the purple best in Standings).
- Task 8: Ruling: gaps — cars gridded behind the line were kept a lap ahead by GapTimer's continuity offset (AC does not count the start crossing); a correction not undone within 2 s rebases the car onto the counter (81afc2e, Field/GapTimerTests) — cost if wrong: a genuine >2 s lag of the counter would shift that car's history by a lap.
- Task 8: Ruling: corners — speed corners kept unchanged, shape-based stretches (≥ 20°, ≥ 0.1°/m, closed laps only) add flat-out and long corners; stored maps versioned (CornerDetector.Version = 2), the Telemetry page detects on lap A when no current map (9ec6dca) — cost if wrong: extra corners on tracks with long sweeping kinks.
- Task 8: Ruling: map redesign in go-fast / Track Titan style (key, ribbon, brake bars, outside corner numbers, min/throttle only zoomed) checked on a real lap via headless Edge (116f7e1) — cost if wrong: look-and-feel rework after the user's re-test.

## S3b

- Ruling: Task 10 (map on top, full width — user request 2026-11-04) added at the end of the plan and run first — independent of the others — cost if wrong: none.
- Pre-flight:
- | T1 → T5 | TrackGeometry/TrackPoint, AcTrackData.Read/FindFastLane, AcFolder.Find | consumed as declared | ok |
- | T2 → T5, T6 | TrackModelBuilder.Corridor/AiReference, ComparableSource.Optimal/AiLine | ok |
- | T3 → T5 | TrackModel, Get/SaveTrackModelAsync, TrackGeometryCodec | ok |
- | T4 → T6 | OptimalLapBuilder.Build → OptimalLap(Lap, Sources) | ok; T6 sets SectorSources on Lap |
- | T5 → T7 | ITrackDataService.GetAsync → TrackData(Edges, AiLine, EdgesNeedMoreLaps) | ok |
- | T6 → T7 | ReferenceList.Optimal/AiLine, ComparableLap.SectorSources | ok |
- | T2 → T6 | AiReference consumes rival bests as ComparableLap; T6 Parts = per-driver best options | ok |
- | T8 ← T6/T7 | Coach uses LapComparison + markers already in CompareView | ok |
- | T10 ↔ T7 | both edit TelemetryPage layout; T10 first, T7 builds on it | ok |
- Task 10: Ruling: 'full window width' = the Telemetry page drops its 1080 px max width (charts and cards widen too) — the map card alone cannot leave the page column cleanly — cost if wrong: one CSS rule.
- Task 4: Ruling: a lap is a candidate for a mini-sector only when every grid point of it, both ends included, has a time (plan said 'both ends') — a hole inside would otherwise be interpolated over; a slice's first point is the previous slice's end, so the test's hole sits inside slice 7 — cost if wrong: rivals with short gaps contribute fewer slices.
- Task 6: Ruling: the optimal lap's candidates include A itself (when valid) besides Mine and the same-car rivals (≤ 5 laps each) — the spec says 'all suitable laps'; without A the optimal could be slower than A in a slice — cost if wrong: none for the user (optimal only gets faster).
- Task 7: Ruling: AC folder row shows the setting or 'found through Steam' without looking it up — the settings page must not read the registry (tests) — cost if wrong: the user does not see the detected path.
- Task 7: Ruling: with track edges the mini-sector band narrows to 11 px (CSS .has-edges) so the asphalt and edges show — checked on the real Monza file — cost if wrong: CSS tweak.
- Task 8: Ruling: the coach card goes right under the racing line map, not at the very top — the user asked (2026-11-04) for the map first — cost if wrong: move one card.
- Final: minor (deferred): Optimal/AI build failure shows the generic "no point data" message.
- Final: minor (deferred): OptimalLapBuilder picks points by grid index while Covers/TimeAt use each lap's distance (laps of slightly different track length).
- Final: minor (deferred): AI line lap time is the median of lap times while points carry per-point medians — last mini-sector of B may be off.
- Final: minor (deferred): AI line parts can include a rival's invalid best when he has no valid lap.
- Final: minor (deferred): Settings row says "found through Steam" even when AC is not found; a configured AC folder cannot be cleared.
- Final: minor (deferred): a corrupt fast_lane.ai stays cached as unusable until restart (cache not keyed on last-write time).
- Final: minor (deferred): Optimal B column in the mini-sector table can differ by ms from the source sector times (interpolation across joints).
- Final: fixed map relaid out on every render with B = AI line — Ai_line_tab_does_not_lay_the_map_out_on_every_render RED→GREEN, suite 952/952
- Final: fixed track surface across edge gaps (surface only for unbroken edges, edges drawn per piece) — Edges_with_gaps_draw_no_surface_and_no_chord RED→GREEN, suite 952/952
- Final: fixed Optimal/AI rebuilt on every click (ReferenceCatalog cache by parts, ≤ 16) and corridor rebuilt per lap (RebuildAfterLaps = 5) — Optimal_is_built_once_for_the_same_laps + Corridor_is_saved_and_reused_until_new_laps_arrive RED→GREEN, suite 952/952
- Final: fixed coach "different line 0 m" (needs ≥ LineGapMeters, else no hint) — Corner_without_a_cause_is_not_a_different_line_of_zero_metres RED→GREEN, suite 952/952
