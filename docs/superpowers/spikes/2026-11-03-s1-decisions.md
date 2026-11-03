# S1 (SimHub jako źródło) — decyzje wykonawcy i odłożone drobiazgi

Spisane z ledgera wykonania planu `docs/superpowers/plans/2026-11-02-pitchief-s1-simhub.md` przed jego usunięciem (2026-11-03). Każda decyzja: co postanowiono — dlaczego — koszt, jeśli błędna.

## Decyzje (w kolejności podejmowania)

- | T3 → T7 | SimHubParser.UsedPaths needed by prune | not in T3 Produces; Ruling: add UsedPaths in T7 as stated there — ok |
- Task 1: Ruling: capture tool writes only new-PacketTime responses, gzipped, stop via <out>.stop file — raw 60 req/s would be GBs — cost: none (repeats carry no data).
- Task 1: Ruling: SimHubSource polls TWO endpoints — GetGamedata (session+player, every packet) and GetLeaderboarddata (field) — parser takes both; spec §2.4 amended — cost if wrong: one extra request per cycle (~1 ms locally).
- Task 1: Ruling: SpotterLaunchStep (Task 9) also makes sure the launched game is allowed by limit_available_games (adds it when the list is non-empty and lacks it) — PitChief launches a game the profile would refuse — cost if wrong: profile's game list widened by one entry.
- Task 1: Ruling: parser signature SimHubParser.Parse(string gameData, string? leaderboard, DateTimeOffset receivedAt) (plan had one json) — data lives in two endpoints — cost if wrong: none.
- Task 1: Ruling: recordings carry two kinds, "simhub" (GetGamedata) and "simhub-lb" (GetLeaderboarddata, fetched right after each new packet); capture tool updated — cost: none.
- Task 1: Ruling: fixtures named {game}-{track|pits|menu}.{gamedata|leaderboard}.json (pairs); ac-pits has no leaderboard (second AC run never entered the pits) — cost: AC pit test without field.
- Task 1: Ruling: AC opponent sectors/speed stay null in S1 (SimHub gives none); computing them is S2/S3 — cost: AC sector comparison needs S2 work.
- Task 1: Ruling: LMU recording has one full lap (2:27.852); Task 7 LMU test asserts that lap — cost: thinner LMU lap coverage.
- Task 2: Ruling: SimSnapshot.PacketTime is DateTimeOffset? (plan: DateTime?) — SimHub sends ISO 8601 with offset — cost: none.
- Task 2: Ruling: SessionInfo gets SourceSessionId (SimHub root SessionId, new per session) for session detection in Task 5 — cost: one extra field.
- Task 2: Ruling: records use required/init properties, DriverState.Connected defaults true — readable construction in tests — cost: none.
- Task 3: Ruling: Session.TrackId = TrackIdWithConfig ?? TrackId (AC "ks_monza66-junior") — layouts are different tracks for laps/references — cost: none.
- Task 3: Ruling: DriverState.Retired added (DidNotFinish); Finished stays without a source in S1 — cost: one field.
- Task 3: Ruling: DriverState.Car = CarModelExtraInfo ?? CarName (LMU CarName is the team) — cost: none.
- Task 3: Ruling: extra tests Lmu_player_distance_comes_from_the_field…, Garbage_leaderboard_leaves_the_field_empty, NewData-without-TrackId unrecognized — from step 0 findings.
- Task 4: Ruling: SimHubRateDetector has no IClock — rate comes from SimHub's PacketTime alone — cost: none.
- Task 4: Ruling: FormatChanged after 5 s of unrecognized responses regardless of an earlier Live (a SimHub update can break the format before PitChief ever sees Live) — cost: none; menu responses are NoGame, not unrecognized.
- Task 4: Ruling: leaderboard fetched only for new packets; a failed leaderboard still raises the snapshot with an empty field (extra tests Leaderboard_is_fetched_only_for_new_packets, Field_failure_still_gives_the_player) — cost: none.
- Task 5: Ruling: RaceState gets Info/Player/Drivers as init properties (not positional) and Frame is NOT marked [Obsolete] — keeps the existing constructor and avoids CS0618 pragmas across UI/tests until Task 10 deletes Frame; removal enforced by Task 10's grep — cost: no compiler nudge toward the new fields meanwhile.
- Task 5: Ruling: RaceStateBuilder's SessionTracker parameter is optional (defaults to new SessionTracker(clock)) — composition/tests keep compiling — cost: none.
- Task 5: Ruling: FuelStrategyTests stay on TelemetryFrame until Task 9 removes it (old and new overloads share one core, OnSample/Estimate); new overloads covered by RaceStateFromSimHubTests — cost: duplicate coverage moves in Task 9.
- Task 5: Ruling: SessionTracker also starts a session on a new SimHub SessionId, fires the restart flag once per raise, and makes start times unique (+1 s) — step 0 showed SessionId per session — cost: none.
- Task 6: Ruling: IBridgeInput.OnSimHub(gameData, leaderboard?, receivedAt) is a default (no-op) interface method — existing test inputs keep compiling; bridge and recorder implement it — cost: an input that forgets it silently drops SimHub data.
- Task 6: Ruling: ISimDataSource.RawResponse is Action<string, string?, DateTimeOffset> (two endpoints, Task 1) — cost: none.
- Task 6: Ruling: SessionReplayer keeps Task<int>; SkippedLegacy moves to Task 9 as a replayer property instead of ReplayResult — avoids touching 15 callers twice — cost: none.
- Task 6: Ruling: .pcrec files were always gzipped, so "read .pcrec.gz" needs nothing; test is Capture_tool_recordings_replay (tool format) instead of Gzip_recording_replays — cost: none.
- Task 6: Ruling: BridgeService subscribes to the source in StartAsync (and starts it); BridgeStats gains init properties (positional record kept) — cost: none.
- Task 6: Ruling: SimHub address fixed to http://127.0.0.1:8888 in CompositionRoot until Task 9 adds AppSettings.SimHubAddress — cost: none (replaced in Task 9).
- Review after T5-6 (opus): Critical 1 Hz=0 after a >2 s gap → OverflowException, source spins forever; Important 2 duplicate-name keys follow standings order; 3 failed leaderboard empties the field for a frame; 4 non-object leaderboard → source/bridge disagree. Minor 5-9 (recorder pair interleave, triple parse, ParseFailures 0 while live, torn double? read, flaky UI test). Ruling: fix pass for 1-4 right after Task 7 commit (Task 7 does not consume them) — cost: none.
- Task 7: Ruling: LapRecorder takes LastLapTime at the line only when it differs from the value seen during the lap or is within 0.25 s of the lap clock; otherwise the lap clock — SimHub may switch CurrentLap before LastLapTime; equal consecutive lap times must still count — cost: a stale value within 0.25 s of the real time is accepted.
- Task 7: Ruling: PreviousLapWasValid dropped (SimHub has no such field); validity only from IsLapValid during the lap, default valid; test PreviousLapWasValid_is_used… removed, Recorder_emits_lap… now expects Valid — cost: a lap invalidated only at the line counts as valid.
- Task 7: Ruling: TelemetryService prefers the game's TrackLength (RaceState.Info) over the length learned from laps — cost: none.
- Task 7: Ruling: SimHubParser.UsedFields (root/NewData/leaderboard/opponent sets) + SimHubPrune instead of UsedPaths; Pruned_fixtures_parse_the_same pins completeness — cost: none.
- Task 7: Ruling: fixtures ac-laps.pcrec (AC run 1, 1260-1525 s, laps 2-3: 62.441/73.662) and lmu-laps.pcrec (LMU 425-605 s, field merged with offset -66404 ms, player entry only, lap 2: 147.852); prune --player-only added; .pcrec always gzip — cost: AC fixture has no field.
- Task 7: Ruling: Monza GP expectations (5.8 km, 8 apexes) replaced by Monza 66 junior facts (2395.6 m, 2 corners at ~311/541 m) — the real recording is the junior layout — cost: corner-map test covers a simpler track.
- Task 7: Ruling: "Source_dropping_mid_lap…" asserts the lap falls below analysis coverage (LapRecorder has no clock) — cost: a short gap is still interpolated over.
- Task 8: Ruling: coverage = lap length minus holes (gaps > min(max(4 × median spacing, 2 bins), 5% of the lap), start/end gaps included); no SampleSpacingM field and no CornerDetector change (YAGNI: nothing consumes it) — cost: a lap with many evenly spread 4%-of-lap gaps counts as full.
- Task 8: Ruling: "Same corners at 10 and 60 Hz" done as 10 Hz vs the same recording thinned to 5 Hz (only 10 Hz recordings exist; thinning is real data, interpolating up to 60 Hz is not) — cost: 60 Hz not exercised.
- Task 8: Ruling: tests encoding bin coverage changed: Coverage_counts_bins… → Even_sparse_sampling_is_full_coverage + Coverage_is_the_lap_without_its_holes; Coverage_below_50_percent… now drives a lap that stops at 43%; Missing_channels… expects coverage 0 for two samples — cost: none.
- Task 9+10: Ruling: Tasks 9 and 10 done as one change — the broker, TelemetryFrame and the MQTT reading fields are consumed directly by UI pages; splitting would need throw-away shims to keep an intermediate commit green — cost: one larger commit to review.
- Task 9+10: Ruling: SpotterLaunchStep adds the launched game to limit_available_games when the list is non-empty and lacks it (step 0 LMU silence) — cost: a profile's game list widened by one entry.
- Task 9+10: Ruling: SimHub address read once at startup (change shows "restart PitChief" like the CrewChief folder) — cost: one restart after changing it.
- Task 9+10: Ruling: radio test (MQTT /coach) removed with the broker; MQTT tests deleted (broker, parser, config writer, telemetry watch, launch step); old .pcrec MQTT events counted in SessionReplayer.SkippedLegacy and shown after replay — cost: no in-app way to make CrewChief speak on demand.
- Task 9+10: Ruling: WaitingForTelemetry = bridge running && CrewChief running && SimHub not Live (TelemetryWatch removed); waiting text generic ("Czekam na dane gry z SimHub…") because Live uses it without CrewChief — cost: no 15 s grace any more.
- Task 9+10: Ruling: SimHubBanner lives in MainLayout and decides by route: "start SimHub" on Start/Live/Diagnostics, low-rate notice on Live/Telemetry/Diagnostics, format/CrewChiefEx everywhere; onboarding gets a SimHub card (never blocks) — cost: none.
- Task 9+10: Ruling: flags reduced to RaceFlag (no double-yellow/red/red-yellow/unknown, SimHub has none); FlagOrange added — cost: none.
- Task 9+10: Ruling: strings helper bug (template literal ate regex backslashes) produced duplicate resx keys; fixed helper and re-ran; both resx files 337 keys, 0 duplicates — cost: none.
- S1 smoke follow-up: Ruling: radio test (user: key, not MQTT) uses CrewChief's button action press_to_replay_the_last_message, not RADIO_CHECK — RADIO_CHECK is a voice command with availableAction=false in ControllerData; right after start the last message is CrewChief's own 'radio check' — cost: later in a session the test replays whatever was said last.
- Final: Ruling: fixed the key hold (down, 150 ms, up; IKeySender.PressAsync, Start awaits it) without a RED test — WindowsKeySender calls SendInput and the test project does not reference Host; the fake keeps the Start tests green — cost: the hold is verified only in game (smoke note).

## Odłożone drobiazgi (minor)

- Review T5-6: minor (deferred): recorder writes simhub/simhub-lb as two TryWrites (another thread's event can split the pair in a recording); packet parsed three times (source x2 + bridge); BridgeStats.ParseFailures stays 0 live (source swallows unrecognised); UpdateHz double? torn read; one bUnit UI test flaky once in two runs.
- Review T7-10: minor (deferred): old MQTT recordings replay their delays while skipping (delay before the skip); banner shows the saved SimHub address, not the one polled until restart; CrewChiefEx warning also on an AI-less AC hotlap when python.ini is missing; profiles keep update_interval=40 from the old launch step (now editable); no minimum sample density (a 2-3 Hz lap counts as full).
- Final: minor (deferred): a restart without the game's flag after lap 1 (lap number falls) stays one session; Start RadioTest returns silently without a Request; WindowsKeySender sets SetLastError but never logs it; the corner comments row renders blank when a corner has no comments and is not clickable.

## Ustalenia i poprawki z przeglądów

- Task 1: finding: SimHub Free web API = 10.0 Hz (PacketTime), ~18 KB/response on track (AC, 6 opp), latency ~1 ms.
- Task 1: finding: /api/GetGamedata NewData has NO Opponents list (OpponentsCount=6 present); opponents only via /api/GetLeaderboarddata (used by SimHub's diaglb.html) — verify on track (LMU now, AC again).
- Task 1: finding: LMU /api/GetLeaderboarddata on track = full field (18 cars, ~57 KB): Id/Name/CarNumber/CarName/CarClass/Position/PositionInClass/StartPosition/Coordinates[x,y,z]/TrackPositionPercent/CurrentLap/Speed(km/h)/GaptoLeader/GaptoPlayer/IsCarInPit/IsCarInPitLane/PitCount/LastLapTime/BestLapTime ("hh:mm:ss.fffffff")/LastLapSectorTimes.Data{"1".."3"}.SectorTimeMS CUMULATIVE splits/BestSectorSplits.Data{..}.SplitTimeMS per-sector/IsPlayer/FrontTyreCompound/DidNotFinish; root SectorsCount. Sectors empty until a lap completes.
- Task 1: finding (not S1): CrewChief silent in LMU — profile PitChief-Spike has limit_available_games='ASSETTO_64BIT', CC rejected "-game LMU" ("not present in current profile"). AC: CC spoke 22 messages (log subtitles) to saved device "PRO X 2 LIGHTSPEED" (WAVEOUT); MQTT connect to PitChief broker failed (task canceled).
- Task 1: finding: AC GetLeaderboarddata on track = 6 cars with Coordinates/Position/TrackPositionPercent/CurrentLap/LastLap/BestLap/GaptoPlayer; NO sectors, Speed null, GaptoLeader null, CarNumber "". Gate (step 5): coordinates present in AC and LMU → proceed without plugin.
- Task 1: finding: LMU NewData.TrackPositionPercent often -1 (TrackPositionMeters negative) → use leaderboard player entry. Throttle/Brake/Clutch 0-100; Gear is text; IsInPitLane int; times "hh:mm:ss.fffffff"; opponent LastLapSectorTimes cumulative, BestSectorSplits per sector; root SessionId GUID changes per session.
- Review T5-6: fixed C1 rate 0 after a pause — Long_gap_never_breaks_the_rate, Pause_longer_than_two_seconds_keeps_snapshots_flowing RED→GREEN (detector restarts after a >2 s gap, never Hz<1; interval clamped 5-200 ms; loop waits on the error path too)
- Review T5-6: fixed I2 unstable duplicate-name keys — Same_name_drivers_keep_their_keys_when_they_swap_places RED→GREEN (disambiguate by CarNumber, then CarName; order only for identical cars)
- Review T5-6: fixed I3 failed field read as everyone left — Unknown_field_keeps_the_previous_drivers, Failed_field_fetch_marks_the_field_unknown RED→GREEN (SimSnapshot.FieldKnown; builder keeps previous Drivers)
- Review T5-6: fixed I4 non-object leaderboard → Unrecognized — Leaderboard_without_a_field_keeps_the_player… RED→GREEN
- Review T5-6: Ruling (declined-to-judge): lap time going back on lap 0/1 = new session — LMU/AC return-to-garage resets lap 1 clock; treating it as a new session (fuel reset) matches a restart; cost: a garage visit on lap 1 restarts fuel learning (it had no samples yet anyway).
- Review T5-6: Ruling (declined-to-judge): GamePaused/GameReplay ignored in S1 — a SimHub replay is rare; analysis would record its laps as live — cost: replayed laps stored as real ones (deferred to Task 10 smoke if seen).
- Task 8: finding: corner detection was already rate-independent (500 resampled points, 20 km/h dip); the rate dependence was in LapResampler coverage (share of 500 bins with a sample): 5 Hz on Monza junior dropped every lap below 85%, 10 Hz on a fast short track would too.
- Review T7-10 (opus): Important 1 clock/distance reset a packet before CurrentLap (both recordings) split sessions and dropped laps; 2 outages <15% still analysed; 3 validity = last value. Minor 4-9.
- Review T7-10: fixed I1 — Clock_reset_a_packet_before_the_lap_number_is_the_same_session, …keeps_the_lap RED→GREEN (SessionTracker and LapRecorder treat clock+distance wrap as the line; earlier Ruling "lap time back on lap 0/1 = garage" was wrong); the AC recording now also keeps lap 1 (69.051, partial)
- Review T7-10: fixed I2 — A_simhub_outage_of_a_few_seconds_keeps_the_lap_from_analysis RED→GREEN (a lap-clock jump > 1 s caps coverage at 0.8 < 0.85 analysis); follow-up A_stop_on_track_is_not_an_outage RED→GREEN (checked in time order; AC lap 3 crash/roll-back had been flagged)
- Review T7-10: fixed I3 — A_lap_invalidated_once_stays_invalid RED→GREEN
- Review T7-10: fixed m4 re-graded Important (LMU short tracks would lose laps) — Repeated_positions_do_not_make_a_lap_look_holed RED→GREEN (median of positive gaps)
- Review T7-10: fixed m6 re-graded Important (contradictory messages on Start/Diagnostics) — Does_not_say_waiting_while_simhub_is_down RED→GREEN (waiting only for NoGame); 3 waiting tests now set NoGame. Suite 747/747.
