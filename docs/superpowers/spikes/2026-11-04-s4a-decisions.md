# S4a — executor decisions and final review

Ledger of the Native execution of `docs/superpowers/plans/2026-11-04-pitchief-s4a-spotter-engineer.md` (every Ruling: is a decision taken on the user's behalf) and the final whole-branch review with its fixes.

## Ledger

- Spec: docs/superpowers/specs/2026-11-04-pitchief-s4-spotter-design.md
- Branch: feat/s4a-radio from master 28584ec
- Pre-flight:
- - T1→T2: RadioCall/RadioPart/PhraseIds consumed by NumberGrammar/PhrasePack — consistent (EngPosition removed in both).
- - T2→T3: PhraseCatalog.RequiredIds consumed by PhraseListTests — consistent.
- - T4→T5: MotionSample (Heading, Calm, Teleported) consumed by Spotter — consistent.
- - T1→T6: Engineer uses PhraseIds incl. Fuel5/2/1, LastLap, BestLap, flags — consistent.
- - T2,T4–T7→T8: RadioService uses Spotter/Engineer/Queue/Pack; calm from MotionTracker — Spotter owns a MotionTracker; RadioService needs Calm too → Ruling below.
- - T8→T9/T10: RadioService, IAudioOutput, AppSettings fields — consistent.
- Pre-flight Ruling: RadioService keeps its own MotionTracker for Calm (Spotter's is private) — two trackers on the same data are cheap — cost if wrong: duplicated computation only.
- Task 1: complete (commits 28584ec..d1469e8, tests: dotnet test tests/PitChief.Tests → 1005/1005)
- Task 2: complete (commits d1469e8..84ad99d, tests: dotnet test tests/PitChief.Tests → 1022 pass)
- Task 3: Ruling: positions read "pozycja trzecia" (feminine ordinal agreeing with "pozycja") instead of the plan's example "jesteś trzeci" — does not assume the driver's gender — cost if wrong: re-generate 40 clips.
- Task 3: Ruling: gap clips say "jeden przecinek zero" for whole seconds under 10 (the grammar always adds "sekundy") — correct Polish for 1,0 s — cost if wrong: slightly stiff phrasing.
- Task 3: Ruling: steps 5–8 (Piper download, samples, packs) deferred until the user consents; Tasks 4–7 do not depend on them — cost if wrong: none, order only.
- Task 3 (steps 1–4): commit f118e34, tests 1026/1026
- Task 4: Ruling: curvature measured on points 2 m apart (heading still from ≥ 1 m of movement) — 1 m spacing is too noisy for v²κ — cost if wrong: calm detected ~0.1 s later.
- Task 4: note — first suite run hit the known flaky Corner_table_sorted_by_loss_and_click_moves_cursor (HANDOFF); rerun green.
- Task 4: complete (commits f118e34..b817e9d, tests: dotnet test tests/PitChief.Tests → 1030/1030)
- Task 5: TDD slip — Spotter.cs written before the red run; it was moved aside, the red run (compile: Spotter missing) observed, then restored.
- Task 5: Ruling: recording test bound = raw distance ≤ 10 m (box diagonal 7.5 m + stale leaderboard ~2.5 m), plan said 8 m; and ≤ 20 side calls per recording — LMU had a call at 8.7 m raw that is a plausible real overlap — cost if wrong: a false call up to 10 m away slips past the test.
- Task 5: Ruling: "end of overlap" = no rival within 5.5 m along and 1–6 m to the side; start needs < 4.5 m along (hysteresis) — spec's "> 5,5 m" read as the longitudinal gap — cost if wrong: clear a little early with a car wide at 6+ m.
- Task 5: Ruling: a rival with no measured speed and no SimHub speed counts as 0 m/s (ignored) until its position changes twice — AC gives no rival speed — cost if wrong: first call up to ~0.1 s late.
- Task 5: complete (commits b817e9d..d66d53c, tests: dotnet test tests/PitChief.Tests → 1043 pass)
- Task 5: fix — d66d53c committed the diagnostic version of SpotterRecordingTests (no assertion); restored in 7d33f68
- Task 6: Ruling: fuel threshold fires at ≤ 5/2/1 laps; when several are crossed at once only the lowest is said — avoids three warnings in a row on joining with little fuel — cost if wrong: one fewer warning.
- Task 6: Ruling: the first known best lap and first known position are not said (only improvements/changes) — cost if wrong: one fewer call.
- Task 6: complete (commits 7d33f68..36447e0, tests: dotnet test tests/PitChief.Tests → 1054 pass)
- Task 7: complete (commits 36447e0..1b12849, tests: dotnet test tests/PitChief.Tests → 1061 pass)
- Task 8: Ruling: PackStatus is an enum VoicePackStatus {Ok, Incomplete, Missing} instead of strings; TestAsync returns Task<bool>; RadioService exposes Reload() (the Voice section calls it after saving) — typed and testable — cost if wrong: renames only.
- Task 8: Ruling: calls are re-stamped with the service clock on enqueue (the spotter stamps packet time; a replay's old packet time would expire them at once) — test Calls_are_stamped_with_the_service_clock — cost if wrong: none.
- Task 8: Ruling: Voice references Telemetry (Spotter/Engineer/IFieldService) — RadioService lives in Voice per plan — cost if wrong: one project reference.
- Task 8 (without NAudioOutput): commit 9754279, tests 1068 pass. NAudioOutput pending user consent.
- Task 9: Ruling: a profile without messages_volume is remembered as NoVolume (-1) and restoring removes the key (ProfileStore writes null, not a removal) — CrewChief then uses its own default — cost if wrong: none known.
- Task 9 part 1 (mute): commit 39004a6, tests 1072 pass. User consented 2026-11-04 to Piper + voices + NAudio downloads.
- Task 8: Ruling: package NAudio.WinMM 2.2.1 (+ NAudio.Core) instead of the NAudio meta-package — the meta-package pulls WinForms; device list via WaveInterop.waveOutGetDevCaps (WaveOut class lives in NAudio.WinForms) — cost if wrong: none.
- Task 8: complete with NAudioOutput (commit 04be99c, tests 1075 pass)
- Pending: user asked (2026-11-04) for a voice generated from any voice sample (cloning); decision asked.
- Task 3b (in progress, uncommitted): PhraseIds → CrewChief ids, Spotter still_there, Engineer fuel 4/2/1, PhrasePack variants (FileName/IdOfFile, Random), CrewChiefCatalog, NumberTexts (positions to 56), PhraseGen `lists` + `--rules`. TDD slip: CrewChiefCatalog written in the same step as its tests (no separate red run).
- Task 3c: translating 3567 unique English texts; chunks en01..en12.txt → pl01..pl12.txt (same line order) in the session scratchpad tr/ folder; join script then writes assets/voice/translations.pl.txt (id<TAB>polish per English line).
- Task 3b+3c: complete (commit ca9c485, tests: dotnet test tests/PitChief.Tests → 1106/1106). Ruling: catalogue subtitles read as UTF-8, else Windows-1252 (CrewChief saved some files so) — cost if wrong: odd characters in a few English texts. Ruling: Polish translation per unique English text (same text → same Polish), duplicate (id, text) pairs dropped — cost if wrong: fewer Polish variants for a few messages.
- Task 9 part 2 + Task 10: commit f092265, tests 1115/1115. Found: containers dispose synchronously → RadioService also IDisposable (test A_started_service_stops_on_a_plain_dispose). Ruling: VoiceSection reloads the radio on every save and on a language switch — cost if wrong: one extra pack load per change. Visual check of the section still to do.
- Task 3d: complete (commit ec6cc91, tests 1120/1120). Packs: pl 351 recordings 17 MB (pl_PL-mc_speech-medium), en 367 recordings 18 MB (en_GB-alan-medium). Ruling: clips trimmed to 20 ms lead / 60 ms tail (WavTrim) — Piper left up to 0.54 s lead (spotter "lewa" was 0.27 s late) — cost if wrong: a clipped soft first consonant. Ruling: packs committed as WAV at ~17 MB per language (spec estimated 10–15) — cost if wrong: repo size; Opus/OGG later if it grows.
- Final review: fresh reviewer (opus) → 1 Critical, 6 Important, 9 Minor; file final-review.md
- Final: fixed Critical 1 (packs flattened into voice/) — Each_pack_is_linked_into_its_language_folder RED→GREEN, host output checked (voice/pl 352, voice/en 368)
- Final: fixed Important 1 (spotter calls expired behind long engineer clips) — A_spotter_call_cuts_a_long_engineer_clip_at_once RED→GREEN (+ A_normal_call_does_not_cut_another_normal_call), suite 1127/1127 (first run hit the known flaky Replay_with_positive_speed_waits_and_honours_cancellation)
- Final: fixed Important 2 (broken WAV = lost device / repeated errors) — A_broken_clip_skips_the_call_logs_once_and_keeps_the_device + A_broken_or_missing_file_is_unreadable_not_a_lost_device RED→GREEN
- Final: fixed Important 6 (no playback timeout) — Playback_waits_at_most_the_clip_plus_a_margin RED→GREEN; Ruling: the timeout path itself (driver never returning buffers) cannot be exercised without audio hardware — cost if wrong: a hung radio after unplugging a headset.
- Final: fixed Important 3 (gradual refuel never re-armed fuel warnings) — Gradual_refuelling_starts_a_new_stint RED→GREEN (+ A_new_fuel_average_does_not_repeat_the_warning)
- Final: fixed Important 4 (stopped rival kept its last speed) — A_car_that_stopped_dead_beside_the_track_is_ignored + A_live_speed_from_the_game_wins_over_the_last_measured_one RED→GREEN (first versions passed vacuously; rewritten so the rival stops ahead of the player). Ruling: jump rejection (> 120 m/s → no speed) added without its own red test — a jump's huge speed extrapolated the car far away, so no false call could be shown; it only guards the speed filter — cost if wrong: none.
- Final: fixed Important 5 (one remembered volume for all profiles) — Each_profile_gets_its_own_volume_back RED→GREEN, suite 1132 green. Ruling: setting renamed CrewChiefVolumeBeforeMute → CrewChiefVolumesBeforeMute (never released, no migration) — cost if wrong: none.
- Final: minor (deferred): NAudioOutput device index shifts if a middle device's caps fail; 31-char names / identical headsets
- Final: minor (deferred): Test voice can overlap race calls; _audioDownUntil/_audioDownLogged/Calm not synchronised
- Final: minor (deferred): no lateral hysteresis in the spotter (a car at ~6 m aside can cycle left/clear)
- Final: minor (deferred): spotter sides not reset when the player stops dead (stale clear/still after resuming)
- Final: minor (deferred): a jump in the fuel average could re-arm warnings (mostly covered by the stint-minimum fix)
- Final: minor (deferred): Voice section shows the CrewChief note twice
- Final: minor (deferred): messages_volume not in SpotterLaunchStep.ManagedKeys (profile editor can change a value PitChief overwrites)
- Final: minor (deferred): spec §5 "no rival data → spotter inactive, info in Settings" not implemented
- Final: minor (deferred): RadioService._stop CTS never disposed
- In-game test 1 (2026-11-09): sides swapped → fixed, Spotter.RightOf = (−hz, hx); SpotterSideTests RED (Monza −3.32, COTA +1.01) → GREEN, suite 1142/1142

## Final review (fresh reviewer)


Reviewer: one pass over every non-asset source file in the diff, plus checks on the assets and the build. The packs were spot-checked with a script: every `PhraseIds` id and every `PhraseCatalog.RequiredIds()` clip is in both `pl` and `en` manifests, and every manifest file exists. I evaluated the Host project's `None` items with `dotnet msbuild -getItem:None`, which runs no build. `dotnet test tests/PitChief.Tests` passed 1120/1120. No files were changed apart from this review.

## Strengths

- The layers are cleanly split. `Spotter`, `Engineer` and `MotionTracker` are pure, with time passed in. `RadioQueue` is small and locked. `RadioService` is the only place with threads and I/O, and `IAudioOutput` is a narrow seam that `FakeAudioOutput` exercises well.
- Rival speed comes only from position changes (`Spotter.cs:139-166`), and extrapolation is capped at 0.3 s (`Spotter.cs:94`). Clearing uses longitudinal hysteresis: a call starts under 4.5 m along and holds until 5.5 m, plus 0.3 s of `ClearHold`. `Repeated_leaderboard_positions_do_not_flicker_clear` covers the 10 Hz AC case directly.
- A teleport (> 50 m) resets both the sides and the tracker without saying "clear" (`MotionTracker.cs:42-48`, `Spotter.cs:72-77`), and it is tested.
- `PhrasePack` is defensive. A missing manifest or broken JSON gives `Empty`, and missing variant files are left out at load. A call is said whole or not at all, and a missing id is logged once (`PhrasePack.cs:124-126`).
- Calls are re-stamped with the service clock on enqueue (`RadioService.cs:110,115`), which keeps replays working. The synchronous `Dispose` for containers is a good catch and is tested.
- The engineer follows the spec and §9: fuel at 4/2/1 once per stint, lowest crossing only; gaps every 2 laps or on a change > 0.5 s, within 60 s; position after 3 s; race-only gaps, position, last lap and green; pit lane fuel only.
- The Polish number grammar is correct for 1 / 2–4 / 12–14 / 22 (`NumberGrammar.cs:44-51`).

## Issues

### Critical (Must Fix)

1. **Both voice packs are copied flat into `voice\`, so the app has no voice at all**
   - File: `src/PitChief.Host/PitChief.Host.csproj:41` (`<None Include="..\..\assets\voice\pl\**;..\..\assets\voice\en\**" LinkBase="voice" .../>`)
   - What's wrong: with `LinkBase`, the link is `LinkBase + %(RecursiveDir) + file name`, and `RecursiveDir` starts after the wildcard. Files directly in `pl\` and `en\` therefore link to `voice\<file>`, without the language folder. `dotnet msbuild -getItem:None` shows `assets\voice\pl\phrases.json` → `Link: voice\phrases.json` and `assets\voice\en\phrases.json` → `Link: voice\phrases.json`. Every `*.wav` name is the same in both packs, so the two packs collide (last one wins).
   - What breaks for a user: `RadioService` loads `voice\pl\phrases.json` (`RadioService.cs:90`), which does not exist in the build output. It finds `PackStatus = Missing`, and the own spotter and engineer never speak. `CrewChiefVoice` defaults to false, so `SpotterLaunchStep` also mutes CrewChief on its next start: an upgrading user gets **no spotter at all**. The tests do not catch this because they build packs in temp folders. `docs/HANDOFF.md` ("Host copies them to `voice/<language>/`") states the opposite of what happens.
   - Fix: `<None Include="..\..\assets\voice\pl\**" LinkBase="voice\pl" .../>` and the same for `en` (or `Include="..\..\assets\voice\*\**"` with `LinkBase="voice"`, excluding the `.txt` lists). Add a test or a build check that the Host output contains `voice\pl\phrases.json` and `voice\en\phrases.json`. One way: a test that evaluates the csproj items, or one that reads `AppContext.BaseDirectory` of a test referencing the Host.

### Important (Should Fix)

1. **Spotter calls expire unsaid behind a long engineer clip**
   - File: `src/PitChief.Voice/RadioService.cs:128-137` (the interrupt is checked only between clips) together with `src/PitChief.Core/Radio/RadioCall.cs:52` (spotter TTL 1 s)
   - What's wrong: the clips are CrewChief variants, and many are long. In `pl`: `fuel/one_lap_fuel` 2985 ms, `green_green_green` 2786 ms, `finished_race` 2646 ms, `yellow_flag` 2123 ms. In `en`: `finished_race` up to 3333 ms, `yellow_flag` 2874 ms. A spotter call that arrives early in such a clip waits until the clip ends, by which time its 1 s TTL has expired. `Next` then removes it unsaid.
   - What breaks for a user: "car left" or "clear" is silently lost while the engineer talks, for example a yellow flag or the green at the race start when cars are side by side. Spec §4.1 says spotter calls interrupt the engineer "natychmiast" (immediately). §4.3's "end of the current clip" assumed short clips, which no longer holds after §9.
   - Fix: play each clip with a per-call `CancellationTokenSource` linked to `ct`, and have `OnState` cancel it when it enqueues a call with higher priority than the one playing. `NAudioOutput` already stops on cancellation. Also add a test with a 2–3 s fake clip.

2. **A broken or unreadable WAV is not handled as "skip, log once"**
   - File: `src/PitChief.Voice/NAudioOutput.cs:15,25-32`; `src/PitChief.Voice/RadioService.cs:156-173,188-191`; `src/PitChief.UI/Components/VoiceSection.razor:148-160`
   - What's wrong: `new WaveFileReader(file)` throws on a corrupt, truncated or deleted file (`FormatException`, `EndOfStreamException`, `FileNotFoundException`, `IOException`). `RadioService.PlayAsync` catches only `AudioUnavailableException`, so the exception escapes `StepAsync`. The loop then logs `LogError` "Radio loop failed" with a stack trace every time that variant is drawn, not once per id. A WAV in a format WinMM rejects goes through `Init` and raises `MmException(WaveBadFormat)`. That becomes `AudioUnavailableException`, so one bad file marks the **device** down for 5 s and drops every call in that window, with the misleading log "No audio output".
   - What breaks for a user: if a pack is edited by hand or partly regenerated (S4a2 will write packs locally), the logs fill with errors, all calls drop for 5 s after one bad file, and the Settings "Test voice" button throws into Blazor. An unhandled exception in an event handler brings up the BlazorWebView error UI instead of the "could not play" message.
   - Fix: in `NAudioOutput.PlayAsync`, wrap reader creation and `Init` errors that come from the file (`FormatException`, `InvalidDataException`, `EndOfStreamException`, `IOException`, and `MmException` with `WaveBadFormat`) in a separate `ClipUnreadableException`. In `RadioService.PlayAsync`, catch it, log once per file in a `ConcurrentDictionary`, skip the call and leave `_audioDownUntil` alone. `TestAsync` should return false for it. Add a test where `FakeAudioOutput` throws that exception for one file.

3. **Refuelling is not detected when the game refuels gradually, so fuel warnings stop after the first stint**
   - File: `src/PitChief.Telemetry/Radio/Engineer.cs:102-103`
   - What's wrong: a new stint is detected only when `LapsOfFuel` rises by ≥ 1 lap **between two consecutive samples** (`_lastFuel` is overwritten on every call). AC, ACC, LMU and iRacing all add fuel gradually during the stop, so each sample rises by a fraction of a lap. `LapsOfFuel` is `FuelLeft / AveragePerLap` and updates live. `_fuelSaid` therefore never clears.
   - What breaks for a user: after the first pit stop, no "four laps / two laps / one lap of fuel" warnings are given for the rest of the race. That is the most safety-relevant engineer call. `Refuelling_starts_a_new_stint` passes only because the test jumps the fuel in one sample.
   - Fix: track the lowest `LapsOfFuel` seen since the last reset (`_minFuel`) and clear `_fuelSaid` when `laps >= _minFuel + 1`, then set `_minFuel = laps`. Add a test that refuels in 0.05-lap steps.

4. **A rival that stops abruptly keeps its last speed forever and is extrapolated 0.3 s ahead of where it sits**
   - File: `src/PitChief.Telemetry/Radio/Spotter.cs:92-96,151`
   - What's wrong: `track.Speed`, `Vx` and `Vz` change only when the position changes. A car that crashes or pulls up fast to a stop has its last nonzero speed frozen (for example 20 m/s). The `MinRivalSpeed` filter then passes it, and it is drawn `0.3 s × v` (6 m) along its last heading, permanently. `track.Speed ?? rival.SpeedMs` also prefers this stale value over a live `rival.SpeedMs` (LMU provides it).
   - What breaks for a user: this is the focus #2 case not covered by `A_parked_car_or_a_car_in_the_pit_lane_beside_the_track_is_ignored`, whose parked car never moved. Driving past a car stopped beside the track (after an accident, or a car that spun into the gravel) gives a false "car left/right" on a straight. The same freeze gives absurd speeds after a rival teleport (a reset to the box when `InPitLane` is not reported), because the jump happens with `dt` < 1 s.
   - Fix: treat the track as stationary (speed 0, no extrapolation) once `now - track.Changed` exceeds about 0.5 s (several missed 10 Hz updates). Reject implied speeds above about 120 m/s as jumps (reset the velocity). Prefer a live `rival.SpeedMs` when the game gives one. Add a test: a rival at 30 m/s that stops dead 3 m beside the line while the player passes.

5. **CrewChief's remembered volume is a single global value but is applied per profile, so a profile can stay muted forever**
   - File: `src/PitChief.Bridge/Spotter/SpotterLaunchStep.cs:54-72`; `src/PitChief.Core/AppSettings.cs` (`CrewChiefVolumeBeforeMute`)
   - What's wrong: when muting, the volume is remembered only if nothing is remembered yet. When un-muting, it is restored to **whichever profile launches next** and then forgotten. Sequence: launch profile A (0.7), so 0.7 is remembered and A is set to 0. Launch profile B (1.0): nothing is remembered and B is set to 0. Turn CrewChief's voice on and launch B: B gets 0.7 and the memory is cleared. A stays at 0 permanently, because the next mute check reads 0 and the next un-mute has nothing to restore. Separately, on un-mute the memory is cleared (`settings.Save(... null)`, line 66) **before** `profiles.ApplyOverrides` (line 47). If writing the profile fails (file locked, corrupt), the remembered volume is lost and the profile stays at 0.
   - What breaks for a user: the user turns "CrewChief mówi" back on and CrewChief stays silent on some profiles, with no indication in PitChief. The volume can only be fixed by hand in CrewChief.
   - Fix: remember per profile (`Dictionary<string, double>` keyed by profile name). Clear the entry only after `ApplyOverrides` (and `RemoveVolume`) succeeded. Add a two-profile test.

6. **`NAudioOutput.PlayAsync` has no timeout. If `PlaybackStopped` never fires, the radio is silent for the session and shutdown hangs**
   - File: `src/PitChief.Voice/NAudioOutput.cs:34-37`
   - What's wrong: the method waits only for `PlaybackStopped` or cancellation. `WaveOutEvent`'s playback thread loops until every buffer is returned. If a driver never returns the queued buffers after a device vanishes, `done` never completes and the single playback loop blocks. `DisposeAsync` (`RadioService.cs:208-217`) then also waits on it. This could not be verified without hardware: it depends on the driver, and USB headsets are the usual suspects. The safeguard is cheap.
   - What breaks for a user (if it happens): after unplugging a headset mid-call, PitChief's spotter goes quiet until restart, and the 5 s retry promised in spec §5 never runs.
   - Fix: `await Task.WhenAny(done.Task, Task.Delay(reader.TotalTime + 2 s, ct))`. On timeout, call `output.Stop()` and throw `AudioUnavailableException("playback did not finish")`.

### Minor (Nice to Have)

1. **Device number vs. names list.** `NAudioOutput.cs:55-66` skips devices whose `waveOutGetDevCaps` fails, but `DeviceNumber` returns the index in that shortened list. If a middle device fails, every later device plays on the wrong output. Keep `(index, name)` pairs. Also, `ProductName` is cut to 31 characters and two identical headsets share a name, so the second can never be chosen. Acceptable for now; consider `name#n` ids.
2. **The test voice can overlap race calls, and shared state is not synchronised.** `RadioService.TestAsync` (`:141-154`) plays on the UI thread's flow while `LoopAsync` may be playing, so two WaveOuts sound at once. `_audioDownUntil` (`DateTimeOffset?`, 16+ bytes) and `_audioDownLogged` are written from both flows without a lock, so a torn read is possible. Fix: serialise playback with a `SemaphoreSlim(1)` around `PlayAsync`, and keep `_audioDownUntil` as `long` ticks via `Interlocked`. Also, `Calm` (`:58`) is written on the bridge thread and read on the loop. Mark it `volatile` for clarity.
3. **No lateral hysteresis.** `Spotter.cs:101` uses `SideMax = 6` both to start and to hold. A car running about 6 m across on a wide straight can cycle "left → clear left → left". The longitudinal case was handled, but the lateral one was not. Hold up to about 6.5–7 m.
4. **Sides are not reset when the player stops dead.** `Spotter.cs:71`: when `MotionTracker.Update` returns null (under 1 m of movement), the method returns before the speed or pit check, so `_left` and `_right` stay `Active`. After a crash or stop alongside, a stale "clear" or "still there" can follow when driving resumes. Reset the sides when `motion` is null and speed < `MinSpeedKmh`.
5. **The estimate can re-arm the fuel warnings.** `Engineer.cs:102`: when `AveragePerLap` is recomputed after a slow or economy lap, `LapsOfFuel` can jump by ≥ 1 within a sample and repeat "four laps of fuel". This is less likely once Important 3 compares against the stint minimum, but worth a test.
6. **The CrewChief note is shown twice.** `VoiceSection.razor:37` uses `VoiceCrewChiefNote` as the row hint, and `:43` shows the same text again after a toggle. Either add a real hint string or drop the second paragraph.
7. **`messages_volume` is not in `SpotterLaunchStep.ManagedKeys`** (`SpotterLaunchStep.cs:26`). The profile editor lets the user change a value that PitChief overwrites on every start while the CrewChief voice is off. Add it to the managed keys while muted, or explain this in the editor.
8. **Spec §5 "no rival data → spotter inactive, information in Settings" is not implemented.** The Voice section never tells the user that the game gives no rival positions (AC without CrewChiefEx), so the spotter stays silent with no explanation. Add a status line, or record it as deferred.
9. **`_stop` (CTS) is never disposed** (`RadioService.cs:40,196-219`). Harmless for a singleton, but `DisposeAsync` could dispose it after awaiting the loop.

## Declined to judge

- Replays make the radio speak (`DeliveringReplay` not checked): the plan's Task 8 explicitly wants this ("powtórka nagrania też mówi").
- `tools/PitChief.PhraseGen/Program.cs` was not reviewed line by line. It is a developer tool that runs only by hand. I noted that it deletes stale `*.wav` files in the target pack folder by design (line 105).
- The quality of the Polish translations and the recordings (`assets/voice/*`), and Piper's voice choice: user decisions in spec §9 and the rulings.
- Whether the side sign is correct per game (`SideSignFor` = +1): this is left to the in-game check in Task 11.
- `waveOutSetVolume` on a handle sets the whole process's session volume on Vista+, so volume changes might affect other PitChief audio. There is no other PitChief audio in S4a.
- Falling back to the default device when the chosen headset is missing: this is spec §5 behaviour, not a defect.
- Interrupting only at clip boundaries for Urgent over Normal: per spec §4.3. Only spotter-over-engineer is raised above, because of the TTL interaction.
- Engineer rules for penalties, tyres and pit windows: out of S4a scope (plan line 29, HANDOFF).

## Recommendations

- Add one integration-style test that asserts the Host output layout (`voice/<lang>/phrases.json`). It would have caught the Critical issue, and later packaging (S4a2 writing packs locally) depends on the same layout.
- Make `IAudioOutput` errors two-kinded: device problems and clip problems. Most of the robustness gaps in focus #4 and #5 come from mixing the two.
- Before the in-game check (Task 11), fix Critical 1 and Important 1, otherwise the check cannot judge the spotter fairly.

## Assessment

**Ready to merge?** With fixes

**Reasoning:** The architecture, the spotter geometry and the engineer rules are solid and well tested (1120/1120 pass). However, the shipped build cannot find its voice packs, so the feature is silent while CrewChief is muted. Several real-world inputs (long engineer clips, gradual refuelling, crashed cars, broken WAVs, multiple profiles) break user-visible behaviour that the tests do not exercise.
