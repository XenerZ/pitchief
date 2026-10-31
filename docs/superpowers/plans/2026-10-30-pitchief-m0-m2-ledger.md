# SDD ledger — plan: docs/superpowers/plans/2026-10-30-pitchief-m0-m2.md

Spec: docs/superpowers/specs/2026-10-30-pitchief-design.md
Branch: feat/m0-m2 (base 709b739)
Global constraints + Review Focus + file structure: .superpowers/sdd/2026-10-30-pitchief-m0-m2/global-constraints.md

## Pre-flight scan

| Pair / task | Produces vs consumes | Finding |
|---|---|---|
| T2→T3 | AtomicFile, IClock → ProfileStore | consistent |
| T2→T4 | CrewChiefPaths, AppSettingsStore → CrewChiefLocator/WindowsInstallSources | consistent |
| T3→T7 | ProfileStore.ApplyOverrides → ProfileLaunchStep | consistent |
| T5→T7 | IProcessHost.Start/FindRunning, IRunningProcess.StartedAt → adoption | consistent |
| T6→T7 | WatchdogPolicy.Evaluate/RecordRestart, HealthSample.ExitRequested | consistent |
| T7→T8 | ICrewChiefSupervisor Stop/Start + Status.Request → UpdateInstaller | T8 needs T7 → conflicts with user-approved pre-M0 list (2,3,4,6,8,9) — see R1 |
| T8→T9→T10 | Host re-removes CC shortcuts after update | T10 text silent — see R3 |
| T7/T11/T16 | IPreLaunchStep, LaunchRequest, IHeartbeatSource in Core | consistent after plan fix |
| T11→T13 | TelemetryChannels.TelemetryField names | consistent (contract) |
| T12→T16/T18 | MqttBrokerHost.StartAsync/PublishAsync | consistent |
| T14/T15→T16 | snapshot/RaceState types | consistent |
| T16→T17 | BridgeService forwards to SessionRecorder | T17 file list lacks Modify BridgeService.cs — see R4 |
| T10→T18 | CompositionRoot.cs, Start.razor modified | consistent (Modify listed) |
| T1→T5,T11,T13,T16,T17,T18 | M0 values (-profile format, update_interval, channels, fixtures, TickExpected) | T13/T17 fixtures need M0 → run after M0 |
| T1 self | probe untracked until T2 adds spikes/ to .gitignore | fine |
| T2 self | tests vs types | consistent |
| T3 self | fixture copied from user Documents | consistent |
| T4 self | consistent |
| T5 self | default -profile format pending E4 | consistent (plan says adapt) |
| T6 self | consistent |
| T7 self | internal RunWatchdogOnceAsync + InternalsVisibleTo | consistent |
| T8 self | consistent |
| T9 self | consistent |
| T10 self | consistent |
| T11–T18 self | consistent |

## Rulings

- Ruling R1: Pre-M0 batch = Task 1 step 1 (probe), then Tasks 2,3,4,5,6,7,8,9 in order; stop for the in-game M0 session; then Task 1 steps 2-5, then 10..18 — user asked for game-independent tasks first, and T8 consumes T7 (which needs T5); T5's only M0 dependency is the -profile format — cost if wrong: small rework of CrewChiefCommandLine.Start after E4.
- Ruling R2: Work on branch feat/m0-m2 in place, no separate worktree — fresh repo with only docs, nothing else in flight — cost if wrong: none.
- Ruling R3: Task 10 also wires "after successful UpdateInstaller.InstallAsync, if AppSettings.ReplaceShortcuts, call ShortcutManager.RemoveCrewChiefShortcutsAsync" — Task 9 text assigns it to the Host — cost if wrong: CC icon reappears after updates.
- Ruling R4: Task 17 may modify src/PitChief.Bridge/BridgeService.cs to forward inputs to the active recorder — required by Task 17 text — cost if wrong: none.

## Progress
Task 1 step 1: probe built, uncommitted (spikes/M0Probe) — report task-1-report.md. Ruling R5: no task review for the throwaway probe — spike code is never merged and is verified live in the M0 session — cost if wrong: probe bug surfaces during experiments and gets fixed then. Steps 2-5 pending the in-game session (R1).
Task 2: dispatched (base 709b739)
Task 2: ⚠️ ControllerDataFolder = Profiles\ControllerData — verified by controller against real Documents\CrewChiefV4\Profiles\ControllerData. ⚠️ display names — deferred minor below.
Task 2: minor (deferred): GameCatalog display names ASR → "ARCA Sim Racing", MARCAS → "Copa Petrobras de Marcas", RACE_REMASTER unverified guess
Task 2: minor (deferred): catalog test pins only 7 of 36 ids; corrupt-settings test asserts only BrokerPort (use full record equality, cover wrong-shape JSON)
Task 2: minor (deferred): AtomicFile cleanup path untested; no fsync before move; File.Exists/ReadAllText race in AppSettingsStore.Load; broad [Ll]ogs/ in .gitignore; %TEMP%\PitChiefTests never removed
Task 2: complete (commits 709b739..d40a588, review clean)
Task 3: dispatched (base d40a588)
Task 3: ⚠️ fixture verbatim — verified by controller (cmp identical to Documents\CrewChiefV4\Profiles\defaultSettings.json); ⚠️ build props / AtomicFile — verified in Task 2 review.
Task 3: minor (deferred): backup name collision within 1 ms overwrites earlier backup (File.Move overwrite:true) — guard with suffix
Task 3: minor (deferred): ApplyOverrides silently replaces non-object userSettings; trailing-space profile names not rejected; empty-file Read untested
Task 3: complete (commits d40a588..dcc5839, review clean)
Task 4: dispatched (base dcc5839)
- Ruling R6: CrewChief exe version is read from AssemblyName.GetAssemblyName(path).Version, falling back to FileVersionInfo.FileVersion (plan said FileVersion) — on the real install FileVersion is 1.0.0.0 while the assembly version is 4.19.4.8 — cost if wrong: none observed; Task 8 must reuse WindowsInstallSources.ReadExeVersion for post-update verification.
Task 4: ⚠️ build props — inherited Directory.Build.props, verified in Task 2; ⚠️ real registry/COM path — implementer smoke run resolved E:\GRY\CrewChief 4.19.4.8; re-verified in Task 10 smoke test.
Task 4: minor (deferred): GetAssemblyName 0.0.0.0 not treated as unreadable; FileVersion parse fragile with suffixes; one WScript.Shell per .lnk; duplicate candidates validated twice; IInstallSources shares file with locator; blank/illegal path tests missing
Task 4: complete (commits dcc5839..c8fb1b1, review clean)
Task 5: dispatched (base c8fb1b1)
Task 5: ⚠️ Responding fallback — confirmed real gap by controller: Process.Responding returns true when MainWindowHandle is 0, and CrewChief minimized to tray has no visible main window, so hangs (the user's main complaint) go undetected until M2 heartbeat, which only works with a game running.
- Ruling R7: IsHung() enumerates all top-level windows of the process (EnumWindows + GetWindowThreadProcessId, hidden included) and reports hung when any responds false to SendMessageTimeout(WM_NULL, SMTO_ABORTIFHUNG, 2000 ms) or IsHungAppWindow; no windows → false (plan text said MainWindowHandle + Responding fallback) — spec §6.1 requires detecting a non-responding main window and the plan's method cannot see a tray-hidden window — cost if wrong: a 2 s probe per watchdog tick on a hung process; false positives only if CC legitimately blocks its UI thread >2 s (watchdog still requires 10 s continuous).
Task 5: minor (deferred): FindRunning leaks Process objects if SystemRunningProcess ctor throws; IRunningProcess not IDisposable (handles until finalization); cancelled -c_exit helper not killed; exePath compared without GetFullPath; gameId not checked for spaces/quotes; no WindowsProcessHost tests; no StopAsync cancellation test
Task 5: fix round 1/5 dispatched (fix base 17dd320)
Task 5: fix round 1/5 (1 addressed, 0 open — IsHung tray-hidden windows; commits 17dd320..cacf60b)
Task 5: minor (deferred): HasHungWindow blocks up to 2 s per hung window — Task 7 must call IsHung off the UI thread; WindowResponsiveness test name imprecise; Start-based test doesn't dispose Process
Task 5: complete (commits c8fb1b1..cacf60b, review clean)
Task 6: dispatched (base cacf60b)
Task 6: ⚠️ test claim — verified by controller: dotnet test 68/68 passing at d76e8fa.
Task 6: minor (deferred): RecordRestart/Reset tests don't prove stall timer cleared; exact 5-min boundary untested; _restarts never pruned; style (static Healthy placement)
- Ruling R8: Task 7 supervisor does not call WatchdogPolicy.Evaluate while its own stop/restart/start operation is in flight, and calls policy.Reset() + skips one sample when the gap since the previous sample exceeds 5 s (system sleep) — reviewer flagged that the policy can Restart on a hang while ExitRequested, and that a wall-clock gap satisfies the 10 s threshold from one sample — cost if wrong: a sleep gap also wipes restart history (could allow >3 restarts across a sleep).
Task 6: complete (commits cacf60b..d76e8fa, review clean)
Task 7: dispatched (base d76e8fa)
Task 7: ⚠️ ExitRequested always false — resolved by controller: this was the R8 dispatch instruction (no evaluation during own operations, so the flag is never needed). ⚠️ test counts — controller re-verifies after fix round.
Task 7: minor (deferred): swallowed launch-details save failure and tick exceptions (track for Task 10 logging); untested paths (ReferenceEquals guard, TakeOver stop failure, Launch exception, GiveUp on live process, Restart while foreign); StopLoop CTS not disposed; ops can slip past DisposeAsync; "Restart failed" error has no log tail; event threading undocumented (Task 10 must marshal to UI thread); LogTail reads whole file
Task 7: fix round 1/5 dispatched (fix base 33e5795) — stuck Starting/Restarting on cancel/exception/throwing handler
Task 7: fix round 1/5 (1 addressed, 0 open — stuck Starting/Restarting; commits 33e5795..065e162)
Task 7: minor (deferred): Error status may carry new request while old process is still tracked and unsupervised; GiveUp stop failure retries each tick
Task 7: complete (commits d76e8fa..065e162, review clean)
Task 8: dispatched (base 065e162)
Task 8: ⚠️ RunToExitAsync kills + returns -1 on timeout — verified in Task 5 review; ⚠️ ReadExeVersion — Task 4/R6; ⚠️ DTD — XDocument.Parse in .NET uses DtdProcessing.Prohibit by default (controller).
Task 8: minor (deferred): msiexec start exception not mapped to Failed, timeout reported as "exit code -1"; strict 3- vs 4-part version compare; StartAsync throwing in finally replaces result; no MSI integrity/signature check (http mirror) — spec-owner follow-up; UpdateInfo.cs holds 4 types; MSI left in %TEMP%; 200 ms real delay in mirror test; implementation written before tests (RED only compile failure)
Task 8: fix round 1/5 dispatched (fix base a654057) — ForeignRunning install
Task 8: fix round 1/5 (1 addressed, 0 open — refuse install while foreign/still running; commits a654057..1c39061)
Task 8: minor (deferred): restart in finally while a Hung process survived Stop goes through supervisor foreign path; before.State snapshot race (covered by post-stop FindRunning)
Task 8: complete (commits 065e162..1c39061, review clean)
Task 9: dispatched (base 1c39061)
Task 9: minor (deferred): % in .lnk names expanded by cmd; non-1223 Win32Exception propagates from RemoveCrewChiefShortcutsAsync (Task 10 must catch); user-scope shortcuts also go through UAC; COM boilerplate duplicated in WindowsShellLinks; trivial ReadShortcutTarget wrapper; no corrupt .lnk test
Task 9: complete (commits 1c39061..c331b0d, review clean)
PAUSE (R1): pre-M0 batch done; waiting for the user's in-game M0 session (Task 1 steps 2-5). Next after M0: Task 10.
Task 1 steps 2-5: M0 session done with user (AC via Content Manager) — report docs/superpowers/spikes/2026-10-30-m0-findings.md; CC config restored; probe samples in spikes/M0Probe/out (1..13.json, shm.log).
- Ruling R9: BridgeLaunchStep sets update_interval = 40 (plan said "value from M0/E2") — E2 measured 16 Hz at 50 ms, 21-22 Hz at 40 ms, CC CPU ~0.1% — cost if wrong: slightly more CC CPU on weak machines.
- Ruling R10: IHeartbeatSource.TickExpected = latest shared-memory UpdateStatus == 2 (plan default was "MQTT in last 2 s") — E5: tickCount keeps growing in status 2 even after the game closes, and stays 0 in status 1 — cost if wrong: false hang restarts if a CC version stops ticking in status 2.
- Ruling R11: TelemetryWatch warns when CC Running, UpdateStatus == 2 for > 15 s and zero MQTT messages since the current CC launch (plan said UpdateStatus==2 + no MQTT > 15 s) — status 2 persists after the game closes, the plan rule would warn after every session — cost if wrong: misconfig appearing mid-run is not flagged.
- Ruling R12: CrewChief window is hidden by PitChief (ShowWindow SW_HIDE on the process's top-level windows once the main window exists, up to 15 s after launch) and ProfileLaunchStep sets minimize_on_startup=false, minimize_to_tray=false, run_immediately=true (plan: all three true) — E4 showed minimize_* does not hide the window and E9 suggests window-handle races at startup — cost if wrong: brief CC window flash after launch.
- Ruling R13: v1 TelemetryChannels excludes OpponentData — only 1 of several AI appeared and per-opponent payload ~9 KB (×21 Hz) is unmeasured at full grid; pitboard uses SessionData gaps; full standings/map re-decided in M4 planning — cost if wrong: M4 needs an extra channel task.
- Ruling R14: PitChief does not change tts_setting_listprop; Diagnostics "Test radia" shows a hint when it is NEVER — E8: /coach is silent with TTS NEVER — cost if wrong: radio test looks broken until the user enables TTS.
- Ruling R15: Watchdog treats a top-level CC window titled "Fatal error during start up" as hung (restart after 10 s) — E9: CC shows this dialog, responds to messages, ignores -c_exit — cost if wrong: none (the dialog means CC is dead).
- Ruling R16: New Task 9b "M0 follow-ups in Supervisor" before Task 10: R15 detection in WindowResponsiveness, R12 ProfileLaunchStep keys, IRunningProcess.HideWindows()/ShowWindows() and supervisor hiding after launch — they change Task 5/7 code that Task 10 builds on — cost if wrong: one extra review cycle.
- Ruling R17: RadioLog identifies new phrases by (FileTime, Text, Voice), not SequenceId — E: phraseSequenceIds always 0 — cost if wrong: none.
- Ruling R18: Task 13/17 fixtures come from spikes/M0Probe/out/*.json (no .pcrec recording exists yet; Task 17's "fixture z M0" is built from those messages) — cost if wrong: replay test uses synthetic timing.
Task 9b: complete-pending. Review: Important (plan-mandated by my brief) hide loop stops on splash, 15 s too short.
- Ruling R19: hide loop keeps hiding every visible top-level CC window until a window whose title starts with "Crew Chief" has been hidden, timeout 60 s; Show awaits the cancelled hide task before showing; adoption (InitializeAsync adopting our process) starts the hide loop too — my 9b brief mandated stop-on-first-success and 15 s, but M0 evidence (splash strings in exe, show_splash_screen=True, MainWindowHandle change up to ~20 s) shows the main window appears after the splash — cost if wrong: loop runs up to 60 s polling every 250 ms.
- Ruling R20: when the user quits PitChief without stopping CrewChief, Task 10 calls ShowCrewChiefWindowAsync before exit so CC is not left invisible without a tray icon; after a PitChief crash the hidden CC is adopted and stays hidden — reviewer Minor 6 — cost if wrong: invisible CC after a PitChief crash until PitChief restarts.
Task 9b: minor (deferred): CTS not disposed in StopWindowHiding; window tests rely on sequential class execution (Task 10 UI tests: consider [Collection] DisableParallelization); test title path differs from cross-process path; HideWindows over-reports when ShowWindowAsync returns false; loose main-window fallback
Task 9b: fix round 1/5 dispatched (fix base 97d7d9c)
- Ruling R21 (amends R19): MainWindowHidden is true only when THIS call hid a visible 'Crew Chief…' window; an already-invisible main window does not end the loop (adoption simply polls up to 60 s, hiding the window if it ever shows) — implementer showed WinForms creates the titled handle invisible before Show, so R19's 'present and not visible' could stop the loop before the window appears — cost if wrong: up to 60 s of 250 ms polling after adoption.
Task 9b: fix round 1/5 (implemented R19 at 97d7d9c..1ef0b57; R19 defect found by implementer) — round 2 dispatched before re-review, both rounds re-reviewed together
Task 9b: fix rounds 1-2/5 (1 Important + 1 folded Minor addressed, 0 open; commits 97d7d9c..7aa299b)
Task 9b: minor (deferred): supervisor test for invisible-main-window mostly re-exercises polling; loop ends if HideWindows throws; adoption re-hides a tray-restored window for 60 s
Task 9b: complete (commits 7b044e7..7aa299b, review clean)
Task 10: dispatched (base 7aa299b)
Task 10: implementer DONE_WITH_CONCERNS (09d1cc9) after API-limit interruption + resume. Smoke: detection OK, banner 4.19.5.8, start 0.1 s hidden, kill-recover 0.2 s, stop 5.7 s. Found: watchdog restarts CC during its 8-15 s startup (UI thread not pumping) → 3 restarts → Error.
- Ruling R22: new Task 10b in Supervisor — window-unresponsiveness probes (IsHungAppWindow / SendMessageTimeout) are ignored for the first 45 s after each launch (startup grace); the "Fatal error during start up" title check applies immediately; implemented by splitting IRunningProcess.IsHung() into a result with FatalDialog and Unresponsive, supervisor builds WindowHung = FatalDialog || (uptime >= 45 s && Unresponsive) — smoke test shows CC's UI thread blocks 8-15 s at startup — cost if wrong: a CC that hangs immediately at startup is caught after 55 s instead of 10 s.
- Ruling R23: PitChief.Host targets net10.0-windows10.0.17763.0 (Global Constraints said net10.0-windows) — BlazorWebView 10 requires the Windows SDK projection — cost if wrong: Host needs Windows 10 1809+ (user is on Windows 11).
Task 10: review dispatched (base 7aa299b, head 09d1cc9)
Task 10: ⚠️ UI TFM — inherited from Directory.Build.props (net10.0-windows); ⚠️ DisposeAsync leaves CC running — Task 7 design (reviewed); ⚠️ WPF tray/exit prompt/hide-to-tray untested manually — to be verified in the final smoke with the user.
Task 10: minor (deferred): Start/Onboarding handlers without catch → ErrorBoundary never recovers on single route; half-activated state if sessionFactory throws; ExitAsync unprotected tail can make exit impossible; closing during update exits without asking; StopAsync throw skips ShutdownAsync; OnExit doesn't dispose on session end; supervisor messages shown in English; profile list loaded once; sound-pack button disabled when CC not active; stale CrewChiefInstall in session after update; FileLoggerProvider test timezone-dependent; logs bypass AtomicFile (append-only exemption); Start.razor 314 lines mixed logic; AppController.Shortcuts exposure; CrewChiefPaths workaround; UiTestContext duplicates CompositionRoot registrations; AppState swallows subscriber exceptions unlogged; RED was compile failure
Task 10: fix round 1/5 dispatched (fix base 09d1cc9) — shortcut-removal failure after update not shown
Task 10: fix round 1/5 (1 addressed, 0 open — shortcut notice after update; commits 09d1cc9..5bcde3c)
Task 10: minor (deferred): _shortcutsFailed never cleared on later successful update
Task 10: complete (commits 7aa299b..5bcde3c, review clean)
Task 10b: dispatched (base 5bcde3c)
Task 10b: minor (deferred, FLAG FOR FINAL REVIEW TRIAGE): scan-all-windows probe can take ~6 s on a freshly frozen CC → sample gap > 5 s → policy.Reset() clears restart history (undermines 3-in-5-min cap); fix idea: measure the gap from the end of the previous probe, or short-circuit same-thread windows
Task 10b: minor (deferred): hung fatal dialog only caught as Unresponsive; misleading adoption test comment; TestWindow style nits; wall-clock _launchedAt across sleep
Task 10b: complete (commits 5bcde3c..677abeb, review clean)
Task 11: dispatched (base 677abeb)
Task 11 note for Task 13: CC serializes payload with JsonConvert.SerializeObject defaults → enums (SessionType, SessionPhase, Flag) arrive as NUMBERS; -1 means unavailable for GapAhead/GapBehind/LapTimeBest.
Task 11: ⚠️ AtomicFile API / IPreLaunchStep shapes — compile + suite green (controller checked suite counts in prior tasks; shapes from Task 2/7).
Task 11: minor (deferred): restore path uses File.Copy/Move not AtomicFile (byte-exact; document exemption); backups wiped → PitChief's own file recorded as original; restore then delete-backup not crash-atomic (harmless); BridgeLaunchStep test doesn't cover missing keys; order test compares constants
Task 11: complete (commits 677abeb..fcffc11, review clean)
Task 12: dispatched (base fcffc11)
Task 12: minor (deferred, FLAG FOR FINAL REVIEW TRIAGE): unknown StartAsync behaviour when IPv6 loopback is disabled (friends' PCs) — may fail broker start entirely
Task 12: minor (deferred): ct not observed in StartAsync; ObjectDisposedException swallowed by preferred-port catch; IPv4-only free-port probe/TOCTOU, no range check; no test that a free preferred port is honoured; per-message GetInvocationList allocation, silent handler exceptions; 'pitchief-internal' magic id; PublishAsync vs DisposeAsync race; undisposed CTS in tests
Task 12: complete (commits fcffc11..69b36c1, review clean)
Task 13: dispatched (base 69b36c1)
Task 13: ⚠️ fixtures byte-identical to M0 10/11/12.json and csproj glob present — verified by controller (cmp).
Task 13: minor (deferred): ~31 Clone() + dictionary per message (clone telemetry element once); duplicated reader guards; helper names Double/String shadow System types; null-topic branch untested; Newtonsoft writes NaN as string "NaN" so whole-frame drop on bare NaN is theoretical
Task 13: complete (commits 69b36c1..f9b12a9, review clean)
Task 14: dispatched (base f9b12a9)
Task 14: ⚠️ Read-rights OpenExisting on the real region — verified live in M0 (probe used the same call). ⚠️ licence years / suite — accepted.
Task 14: minor (deferred): no torn-read mitigation (spurious/duplicate radio entry possible); var types not validated; negative TypeSize nulls whole snapshot; Phrases compacted (LastPhraseIndex not mappable); throwing Added subscriber stops remaining notifications; dedupe key uses VoiceName not Voice enum (finer); test gaps (numVars>1000, throwing subscriber, concurrency)
Task 14: complete (commits f9b12a9..5ee3532, review clean)
Task 15: dispatched (base 5ee3532)
Task 15: ⚠️ SessionNumberOfLaps for timed races (0 vs sentinel) — data question; verify in the final smoke / M4.
Task 15: minor (deferred): lap jump >1 or decrease counted as one lap (guard lap == prev+1); NewSession marker never consulted (reset only by start change; docs/test names overstate); missing tests (no-FuelLeft end-to-end, SessionNumberOfLaps=0 fallback, null CompletedLaps, non-default reserve); missing XML docs; implementation before tests
Task 15: complete (commits 5ee3532..822b518, review clean)
Task 16: dispatched (base 822b518)
Task 16: ⚠️ stale RaceState.CrewChief after region disappears — heartbeat correct; UI (Task 18) should use heartbeat/stats for "CC online".
Task 16: minor (deferred, FLAG FOR FINAL REVIEW TRIAGE): consumer-loop fault skips broker dispose and silently stops the bridge
Task 16: minor (deferred): tiny maxHz kills consumer (CancelAfter range); dispose-during-start race; swallowed processing exceptions not counted; InSession rule duplicated; tick count stored twice; every shm poll publishes even if unchanged; wake-up path test timing-dependent; unbounded queue; BridgeStats inside BridgeService.cs
Task 16: complete (commits 822b518..7232ad8, review clean)
Task 17: dispatched (base 7232ad8)
Task 17: ⚠️ AppPaths.RecordingsFolder exists (Task 2) — controller verified.
Task 17: minor (deferred): double lock per input on hot path; unknown Kind ends replay (skip instead); cancellation test uses real 50 ms timeout; weak <2 s assertion; theoretical FileStream leak
Task 17: fix round 1/5 dispatched (fix base da846ac) — silent recorder fault, unbounded growth
Task 17: fix round 1/5 (1 addressed, 0 open — recorder fault surfaced; commits da846ac..8cb381b)
Task 17: minor (deferred): stale Fault possible if StartAsync without awaiting StopAsync; payload built briefly after channel completion; overwritten _writer ref on fault→Start
Task 17: complete (commits 7232ad8..8cb381b, review clean)
- Ruling R24: TelemetryWatch.Update(bool crewChiefRunning, CrewChiefSharedSnapshot? shm, long mqttMessagesTotal) — captures the MQTT total as a baseline when crewChiefRunning turns true (each launch/restart passes through a non-Running state), warns when running, UpdateStatus == 2 for > 15 s and total == baseline (R11) — plan signature took lastMqttAt — cost if wrong: a CC restart that never leaves Running wouldn't rebaseline.
Task 18: dispatched (base 8cb381b)
Task 18: implementer DONE_WITH_CONCERNS (ed468de). Smoke (no game): broker 127.0.0.1:1883, mqtt json rewritten, CC TCP-connected, shm online with UpdateStatus=2 and ticks rising WITHOUT a game (contradicts M0 first-launch observation), radio test published but no phrase observed (no game).
Task 18: review dispatched (base 8cb381b, head ed468de)
- Ruling R25: the no-telemetry signal is shown as neutral info, not a warning — Start shows "Czekam na telemetrię z gry…" and Diagnostics shows the checklist under an info style; TelemetryWatch semantics (R24) unchanged; suppressed entirely when the broker failed (broker error takes precedence) — Task 18 smoke showed CC reports UpdateStatus = 2 without any game, so R24 cannot distinguish "game not started yet" from "telemetry misconfigured" — cost if wrong: a real misconfiguration is less prominent.
- Ruling R26: replay runs in an exclusive replay mode on the live BridgeService: BridgeService gains BeginReplay()/EndReplay() — BeginReplay resets RaceStateBuilder (Reset) and clears RadioLog (new Clear()), pauses live inputs (broker messages and shm poll are ignored, not forwarded to the recorder) until EndReplay; while replay mode is active AppController refuses Start/Restart/TakeOver of CrewChief (Start button disabled with a message); EndReplay (also on error/cancel) resumes live input — reviewer showed dedup against the live RadioLog and live/replay mixing — cost if wrong: replayed state stays visible until new live data arrives.
Task 18: minor (deferred): CheckTts disk read every tick; StartRecordingAsync doesn't dispose on failure, same-second filename clash; misnamed broker-error test, CompositionRoot fallback untested; Diagnostics.razor 351 lines mixed; SharedMemoryReader not disposed; per-operation helpers created in UI classes
Task 18: fix round 1/5 dispatched (fix base ed468de) — replay isolation (R26), no-telemetry info (R25), async handler catches
Task 18: fix round 1/5 (3 addressed, 0 open — replay isolation R26, neutral info R25, handler catches; commits ed468de..b3891ed)
Task 18: minor (deferred): IsReplaying check/enqueue race (harmless); heartbeat Update(null) on UI thread overlap; supervisor callers outside AppController (update installer) not guarded during replay
Task 18: complete (commits 8cb381b..b3891ed, review clean)
FINAL REVIEW: dispatched (merge base 709b739)
FINAL REVIEW: With fixes. Critical: sample-gap measured before probe → restart history wiped. Important: watchdog relaunch can start a 2nd CC; shortcut replacement only on onboarding; first-run dead end without profiles; IPv6 listener can fail broker start. Triage: 10b flag must-fix, 12 flag fix, 16 flag acceptable, Task 10 profile list reload should-fix, others acceptable.
- Ruling R27: final fix wave = Critical #1 + Important #1-4 + Minor #2 (don't remove CC shortcuts if creating PitChief's failed) + Minor #5 (one profile write per launch or unique backup names); first-run: when no profiles exist, Start offers "Uruchom CrewChief, aby utworzył profil" (plain visible CrewChiefV4.exe start, unsupervised) and the profile list reloads when the window is activated / page becomes visible; shortcut replacement offered once on Start (AppSettings.ShortcutsAsked) — cost if wrong: one extra prompt for users who never want it.
FINAL FIX WAVE: dispatched (fix base b3891ed)
FINAL FIX WAVE: re-review clean (commits b3891ed..de82380, 7 findings addressed). Suite 393/393 at de82380 (controller verified).
Remaining minors: fatal dialog after a hung window seen only as hang; sleep inside a probe not detected as gap.
OPEN (needs user): in-game smoke of Task 18 Step 5 (msgs/s, SessionKey, spotter phrases in radio log, CC speaks "Radio check", 3-lap record/replay, no watchdog restart after leaving the game, CC reconnects to the broker after PitChief adopts it); real CC window stays hidden after full start (9b/10b); tray/exit prompt manual check.

## Smoke test 2026-10-31 (AC) — see docs/superpowers/spikes/2026-10-31-smoke-ac.md
- Ruling R28: an Unresponsive CC window counts as hung only when the heartbeat is not advancing (TickExpected false, or TickCount not increased since the previous sample, or null); FatalDialog stays immediate; 45 s startup grace stays — live test: CC UI froze >10 s during AC session load while tickCount kept rising and the watchdog killed a working CC — cost if wrong: a CC whose UI stays frozen forever while its engine ticks is never auto-restarted.
- R28 fix b17dbe7, review Approved; minors: frozen-heartbeat test restart also explained by tick-stall rule; fatal-dialog test not inside grace; no test for decreasing/null counter mid-run.
