# PitChief — handoff for the next AI model

Read this first. **Update it after every finished task** (what changed, the state, the next step): the user wants any
model to be able to pick the work up from this file alone. Last updated: 2026-12-02, after S4c (CrewChief removed from PitChief) was merged to `master`.

## What PitChief is

A Windows companion app for sim racing (AC = Assetto Corsa, LMU = Le Mans Ultimate). All live data comes from
**SimHub** (web API on port 8888; works with the Free licence at 10 Hz and the paid one at 60 Hz). The radio (spotter and
race engineer) is PitChief's own (S4a, S4a2). **Since S4c PitChief has nothing to do with CrewChief V4** (no start,
watchdog, updates, profiles, shared memory); only its phrase ids and recorded-phrase catalogue live on as data. UI in **Polish and
English**. The user writes in Polish; answer in Polish.

- Repo: `E:\GRY\PitChief` (git, no remote of its own; public GitHub repo `XenerZ/pitchief` created 2026-12-04, **push only when the user asks, with `tools/push-public.ps1`** — it pushes a copy whose author e-mail is the GitHub noreply address; never push the local repo directly). CrewChief install: `E:\GRY\CrewChief`. SimHub:
  `D:\Programy\SimHub`.
- Stack: .NET 10, WPF host + BlazorWebView UI, xUnit + bUnit (UI tests in collection `"UI"`), SQLite.
- Data: `%APPDATA%\PitChief\sessions.db` (schema v4; older copies `sessions.db.v2.bak`, `.v3.bak`), logs `%APPDATA%\PitChief\logs\pitchief-YYYYMMDD.log`,
  raw SimHub recordings `%LOCALAPPDATA%\PitChief\recordings\`.

## Projects (src/)

| Project | What it holds |
|---|---|
| PitChief.Core | Neutral race model `Core/Race` (SessionInfo, PlayerTelemetry, DriverState, SectorTimes, SimSnapshot), IClock, AppSettings, phrase ids |
| PitChief.SimHub | SimHubParser (GetGamedata + GetLeaderboarddata → SimSnapshot), SimHubSource (polling), rate detector, prune |
| PitChief.Bridge | BridgeService (queue, 100 ms session tick, replay, recording .pcrec), RaceStateBuilder/RaceState, SessionTracker |
| PitChief.Telemetry | Player laps (LapRecorder, analysis, corners), Storage (SqliteTelemetryStore), **Field** (rivals, S2) |
| PitChief.UI | Blazor pages (Start = own spotter card, Live, Standings, Telemetry, Settings = Voice + PitChief, Diagnostics), components, resx strings |
| PitChief.Voice | Own radio (RadioService, spotter, engineer, phrase packs), own voices (VoiceLibrary, Chatterbox engine, installer, generation service) |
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
- **S4a** (own spotter + engineer from recorded phrases instead of CrewChief's voice): done, tested in game by the user (sides fixed after the first test), **merged to `master`** (ff864a8, 2026-11-10). Spec `docs/superpowers/specs/2026-11-04-pitchief-s4-spotter-design.md` (§9 = later user decisions), plan `docs/superpowers/plans/2026-11-04-pitchief-s4a-spotter-engineer.md` (addendum at the end), in-game checklist `docs/superpowers/spikes/2026-11-05-smoke-s4a.md`, ledger + final review `docs/superpowers/spikes/2026-11-04-s4a-decisions.md`. Branch deleted.
- **S4a2** (own voices from a sample, Chatterbox): merged to `master` (185eed2, 2026-12-02) before its sample test and final review (user's choice). See Current work.
- **S4c** (CrewChief removed from PitChief, user decision 2026-12-02 "odłączamy crewchiefa od aplikacji całkowicie"): done, checked in the running app by the user, **merged to `master`** (94d92b2, 2026-12-02), suite 790/790, solution builds with 0 warnings. Branch deleted. Next: S4b (voice conversation), more engineer rules from the catalogue.

## Current work

- **2026-12-04, GitHub repo, installer and in-app updates.** Repo `XenerZ/pitchief` (the user asked for private "for now", then public, and public at once if updates conflict with private: an unauthenticated update check cannot read a private repo). `Directory.Build.props` holds `<Version>` (0.1.0; tag `v<Version>`). Installer: `tools/installer/PitChief.iss` (Inno Setup 6, per-user, the `AppId` GUID must never change, a silent run starts PitChief again) built by `tools/installer/build.ps1` (self-contained `dotnet publish`, then `artifacts\PitChief-Setup-<ver>.exe`; `-Release` creates the GitHub release with `gh`). Updates: `PitChief.UI/Updates/UpdateService` (GET `/releases/latest`; accepts only `https://github.com/<repo>/releases/download/...` assets named `PitChief-Setup-<ver>.exe` that carry a `sha256:` digest; downloads to `%LOCALAPPDATA%\PitChief\updates`, verifies the hash, then `App.RunInstallerAndExit` runs it `/SILENT /CLOSEAPPLICATIONS` and exits); `AppSettings.CheckUpdates` (default on); UI: `UpdateBanner` (all pages) and `UpdateSection` (Settings → PitChief). The setup is **not code-signed** (SmartScreen warns). The installer was built but **not run** (its silent mode starts PitChief, which the agent must not do). Release v0.1.0 is published (digest checked against the API). `gh` is the portable copy `E:\GRY\gh-cli\app\bin\gh.exe` (outside the repo, not on PATH; login kept in `E:\GRY\gh-cli\config`, so set `$env:GH_CONFIG_DIR` first). New release: raise `<Version>`, commit, `tools\installeruild.ps1 -Release` (run `tools/push-public.ps1` first so the tag lands on a pushed commit).

- **2026-12-03, S4a3 (voice-specific phrases), branch `feat/s4a3-custom-phrases` from `fix/voicegen-answers` — implemented, not merged, not tried in game yet.** Own voices get own phrases in `voice.json` (`CustomPhrases`, `Chattiness`, `NextPhraseNumber`; ids `custom/<n>`, never reused): follow-ups after moments (race start, personal best, last lap, finish, yellow/blue/black flag, low fuel, clear after a fight, position gained/lost — all mapped from calls the radio actually said) and asides in quiet moments (in a session, own engineer on, queue empty, 20 s since the last call, calm). Chattiness Off/Rarely/Sometimes/Often = follow-up chance 0/15/35/60 %, aside mean never/6 min/3 min/90 s, min gap —/60/40/25 s (`ChattinessRules`). Pieces: `CustomPhrases.cs`, `VoiceLibrary.SavePhrases` (validation, removes recordings of removed or edited phrases), `RadioCall.Life` (own phrases live 3 s), `VoiceGenJob` extra phrases after the rules, `VoiceGenService.SavePhrasesAsync` (restarts the voice's job, re-queues its languages, reloads the radio), `VoicePersonality` (pure logic, injected random), RadioService (follow-up only after a call said whole, own phrases resolve in the active voice only, own phrases dropped when the voice changes), Settings → Voice → „Własne frazy” (`CustomPhrasesEditor.razor`: chattiness saved at once without waking the engine, ▶ preview). Spec/plan in `docs/superpowers/specs|plans/2026-12-03-pitchief-s4a3-custom-phrases*`, ledger `.superpowers/sdd/2026-12-03-pitchief-s4a3-custom-phrases/progress.md` (rulings, final review: 3 Important fixed, 5 Minor deferred: position carried between sessions, orphan .wav after deleting during generation, engine restart on save during generation, ▶ overlapping the radio, half-done delete on a locked file). Suite 857/857. Next: user closes PitChief, Host rebuilt, the user adds phrases to „Makłowicz”, listens with ▶, drives at „Często”; then merge `fix/voicegen-answers` + this branch to `master` with the user's OK.
- **2026-12-04, Settings tabs on top:** `Głos`/`PitChief` group buttons are now a tab bar above the settings (underline accent on the selected one); the body takes the full width. CSS only (`.settings-grid/.settings-groups/.settings-group` in app.css), class names unchanged; the narrow-window media block was removed as no longer needed.
- **2026-12-04, UI restyle (unslop) on `feat/ui-unslop`** (branched from `feat/s4a3-custom-phrases`; spec `docs/superpowers/specs/2026-12-04-pitchief-ui-unslop-design.md`, plan `docs/superpowers/plans/2026-12-04-pitchief-ui-unslop.md`). The "Liquid Glass" look is gone: graphite surfaces (`#0f0f10` sidebar, `#141415` page, `#19191b` cards, `#232325` raised), flat amber accent `#FFB21E`, Segoe UI Variable + Cascadia Mono, timing figures in mono with tabular digits, radius 12 (cards) / 8 (controls) / 4 (tags), 4 px grid, no blur, glow, hue gradient, uppercase labels or pills. Tokens are in `glass.css` (`--bg --surface-0/1/2 --line --ink/-2/-3 --accent --on-accent --ok --bad --r-card --r-ctl --ease`; the file keeps its name and `.glass` / `.glass-lite` are now flat surfaces). Removed: `.scene`, `.blob`, the status orb (`.orb*`, `OrbGlyph.razor`) — the Start card now shows an on-air bar `#own-spotter-onair` (`on` / `off` / `bad`). `Theme.Background` and `MainWindow.xaml` use `#141415`. `--ink-3` is `#8e8e94` (spec said `#85858b`, which is 4.29:1 on `#232325`). Chart / racing-line colours were left as they were. Guards: `StyleGuardTests` (flat stylesheets, mono digits, contrast 4.5:1). Suite 872/872, Host builds with 0 warnings. **Not seen in the running app** (the agent cannot start PitChief): the user must look at Start, Na żywo, Wyniki, Telemetria, Ustawienia and Diagnostyka. Known: the UI suite is intermittently flaky (about one run in three, a different test each time — file lock in `Records_a_session_to_the_recordings_folder`, stale bUnit handler id in Telemetry tests); reruns pass. After the first look (2026-12-04): Telemetry session rows overflowed (the list is a flex column with a max-height and the new `min-height: 36px` on buttons let them shrink below their content) — fixed with `flex-shrink: 0` on every `button` (`Buttons_in_scrolling_lists_keep_their_height`); the sessions meta column is now mono. The rest of Telemetry was not seen by the agent. Settings → Voice: the per-voice buttons (pause/resume, generate PL/EN, own phrases, delete) now sit under one "⋮" button (`.voice-menu-toggle`, `aria-haspopup="menu"`) that opens a popover menu (`.menu`, items `.menu-item`, same class names as before; click-away backdrop `.menu-backdrop`, Escape closes; delete asks inside the menu). New string `VoiceMore` (PL "Więcej"). Telemetry lap rows wrap their flags (fix after the second look). Own phrases editor: a follow-up phrase's moments are now a multi-select — an empty field (`.moment-field`, `role=combobox`, placeholder "Wybierz momenty") that opens a list (`.moment-list`, `role=listbox`, options `.moment-option[data-moment]`); picking adds a chip (`.moment-chip` with `.moment-chip-remove`) to the field and highlights the option (`.selected`, `aria-selected`, accent bar + check); the list stays open for more picks, closes on click-away (`.menu-backdrop`) or Escape. The checkboxes (`.phrase-moment`) are gone. New strings `PhraseMoments`, `MomentsPlaceholder`. The own-phrases panel has a title row with an "X" (`.phrases-close`, `CustomPhrasesEditor.OnClose`) and stands out as a raised surface with an accent top edge. Closing discards unsaved edits (the component is removed). Not merged.
- **2026-12-04, audit fixes on `feat/s4a3-custom-phrases`.** A repo audit (ponytail-audit) found and these were fixed with a failing test first: (1) a Pause that came while a phrase was finishing was overwritten back to "generating" for good — `VoiceGenService.Set` no longer sets "generating" on a paused job (`A_pause_while_a_phrase_finishes_stays_paused`); (2) `RadioService.NotifyPackChanged` (generation thread, every 30 s) could interleave with `Reload` (voice switch) and bring the old voice back until restart — both now run under `_loadGate` (`A_pack_reload_racing_a_voice_switch_never_brings_the_old_voice_back`, a 300-round stress test). Checked and **not** a bug: saving phrases while the edited phrase is being generated ends "done" with the new text, no "failed" (`Editing_the_phrase_being_generated_ends_with_its_new_text` kept as a guard). Still open: the user saw no „jeszcze ok. X min” in the voice list after the S4a3 build; generation runs (~10 s/phrase, log 2026-12-04) and the UI test `A_generating_voice_shows_the_time_left` passes, so the cause is not found — remaining time is null only from a job (re)start until its first new phrase (engine start + model load can take a minute). Not done from the audit by choice: AtomicFile for the four hand-written `.tmp` writes, a `.bad` copy of a corrupt `pitchief.json`, removing the stale worktree `.claude/worktrees/pitchief-s4a2-documentation-f587cc` (122 MB). Suite 861/861.
- **2026-12-04, tempo and tone of own phrases on `feat/phrase-delivery`** (branched from `feat/ui-unslop`). Every own phrase has two sliders in the phrases editor: **Tempo** (`CustomPhrase.Speed`, 0.75–1.25, default 1.0) and **Ton** (`CustomPhrase.Expression`, Chatterbox `exaggeration`, 0.25–1.25, default 0.5 = what the voice is loaded with; the user chose expression over pitch). `voice.json` keeps them as `speed` / `expression`; older files read as the defaults. `VoiceLibrary.SavePhrases` refuses values out of range (NaN too) and removes the recording when text, speed or expression changed (`CustomPhrase.SoundsDifferentFrom`). `IVoiceEngine.SayAsync` takes `speed, expression`; `VoiceGenJob` gets the own phrases as `CustomPhrase` and hashes a non-default delivery into the manifest hash (the default delivery keeps the old hash, so no pack is generated again — `The_default_delivery_keeps_the_hash_of_packs_made_before_it`). `voicegen.py` passes `exaggeration` to `generate` and stretches the result with `librosa.effects.time_stretch` when speed ≠ 1 (pitch kept; librosa 0.11 is already in the engine). **Python side not run by the agent** (tests never start Python; only a syntax check) — the user hears it after a Host build. Suite 886/886. Not merged.
- **2026-12-04, own phrases cut short / unnatural (fix on `feat/phrase-delivery`).** The user's „Fiu Fiu Fiu, Jazda” (expression 1.1) came out 660 ms and sounded off. Cause 1: `SpeechTrim.KeepFirstUtterance` keeps speech only up to the first 0.35 s pause (it is there to drop Chatterbox's made-up sounds after short texts); a comma said with feeling, or slowed down, pauses longer, so the rest was dropped. Now an own phrase of several words is trimmed with `SpeechTrim.PhrasePauseSeconds` = 0.8 s (catalogue phrases and one-word own phrases keep 0.35 s). Cause 2 (unnatural): Chatterbox gets unstable above about 0.8 exaggeration, so `CustomPhrase.MaxExpression` is now 0.8; `SavePhrases` clamps speed and expression into range (NaN → default) instead of refusing, so a phrase saved with 1.1 still saves (the editor shows it at 0.8; saving it generates it again). Not proven on real audio (the raw file is not kept; the agent cannot run the engine): the user must save that phrase again and listen. Suite 888/888.
- **2026-12-04, voice packages: share and import (`feat/phrase-delivery`).** Spec `docs/superpowers/specs/2026-12-04-pitchief-voice-package-design.md`. ⋮ menu → **Udostępnij** (own voice with a language whose state is "done"; consent checkbox `.voice-share-consent` → Save dialog via new `IFilePicker.SaveFile` → `VoiceLibrary.ExportPackage(id, languages, file)` on a background thread). Under the list `#voice-import` → `VoiceLibrary.ImportPackage(file)`; status in `#voice-package-status`. Format in `VoicePackageFile`: `PCVOICE`+1 · HMAC-SHA256 · IV · AES-256-CBC of entries (name, int64 length, bytes); keys by HKDF from a secret in the code — **not DRM**, a decompiled PitChief opens packages (`shortcut:` comment says so). Import checks HMAC before decrypting, allows only `voice.json`, `<xx>/phrases.json`, `<xx>/<[A-Za-z0-9_-]+>.wav`, paths inside the staging folder `voices\.import-<guid>`, ≤ 20 000 entries / 4 GB, needs a name and a language; staging is moved into place only when complete. **The sample is never exported**: an imported voice has `SampleFile` "" → `VoiceInfo.CanGenerate` false: `VoiceGenService.Enqueue` ignores it, the menu offers no generation, the phrases editor is read-only (chattiness still saves), `SavePhrases` refuses changed/added/removed phrase texts or delivery for it (checked before any recording is removed — the test caught the first version deleting first). Suite 911/911. Not seen in the app; a real 200 MB export/import not timed. Note: the fork session committed `543a5bc` (voice actions under one ⋮ menu) on this same branch. Not merged.
- **2026-12-04, cancel generating the other language (`feat/phrase-delivery`).** ⋮ menu shows `.voice-cancel-<lang>` („Anuluj generowanie angielskiego/polskiego”) while the other language is queued, generating, paused, waiting for the session or failed; confirm `.voice-cancel-yes` („Przerwij i usuń”). `VoiceGenService.CancelAsync(voiceId, language)`: removes the job from the queue, stops and awaits a running one, deletes that language's pack folder (a partial manifest would otherwise read as "done" and be shareable) and tells the radio if it was the active language. The radio language itself keeps Pause only (cancelling it would delete the voice's main pack). Tests: `Cancelling_a_language_stops_it_and_removes_what_it_made`, `Cancelling_a_queued_language_leaves_the_other_one_queued`, `Generating_the_other_language_can_be_cancelled_after_a_confirmation`. Suite 919/919. Not seen in the app.
- **2026-12-03, branch `fix/voicegen-answers` (7e72216), not merged yet.** The user's first real "add a voice" (an MP3 sample, voice "Makłowicz") failed: "The voice engine did not answer", then "sample.mp3 is used by another process", then generation stopped on `Could not find file ...\flags__black_flag__3.raw.wav`. Cause (from `%APPDATA%\PitChief\logs\pitchief-20261203.log`): a library printed `loaded PerthNet ...` on the engine's stdout, `ChatterboxEngine` took it for an answer, and from then on every answer went to the next command; a cancelled/timed-out read also left the pipe busy ("The stream is currently in use"). Fix: `voicegen.py` writes answers only to the real stdout (`PROTOCOL`; `sys.stdout` → stderr) and echoes each command's `id`; `ChatterboxEngine` numbers commands, skips lines that are not the current answer, stops the process when a command gets no answer, and `LoadVoiceAsync` restarts a crashed process like `SayAsync`; `VoiceGenJob` treats ok-without-file as a failed phrase; `VoiceGenService` marks a voice "checking" while its sample is checked (no queue/delete from the list meanwhile) and reports the sample error even when the refused voice's folder cannot be deleted. The test fake process now behaves like a Windows pipe (a cancelled read keeps waiting; a second read throws "in use"). Suite 798/798. Not yet tried for real: the user closes PitChief, the Host is rebuilt, the user adds the voice again (delete the failed "maklowicz-b9f0" from the list first).

- **S4c, 2026-12-02, branch `feat/s4c-no-crewchief` from `master` 185eed2** (no spec: the user asked to remove every CrewChief connection and setting, no clean-up of CrewChief itself — its profiles may stay muted (`messages_volume` 0) and its shortcuts replaced, the user does not care). Removed: projects `PitChief.Supervisor` and `PitChief.Settings`, `tools/SchemaGen`; Bridge `Spotter/` (shared-memory reader, layout, snapshot, RadioLog, launch step), `BridgeHeartbeat`, `IHeartbeatSource`, `RaceState.CrewChief`, `IBridgeInput.OnSharedMemory`; Core `CrewChiefPaths`, `GameCatalog`, `IPreLaunchStep`, `LaunchRequest`, `Input/*`, `AppPaths.BackupsFolder`; Host `Input/*` (DirectInput, key sender; `Vortice.DirectInput` package gone); UI onboarding, CrewChief hero/update/shortcut parts of Start, profile editor + buttons in Settings, RadioPreview, WaitingForTelemetry, PendingChangesBar, ShortcutReplacer, CrewChiefSession, WindowActivation, the CrewChief folder/shortcut rows, the "CrewChief voice" switch and both-spotters warning, Diagnostics shared-memory card, radio log, CrewChief log, TTS hint, sidebar heartbeat; 181 unused strings per language; CrewChief test fixtures. Kept on purpose: `AcCrewChiefExCheck` + its banner (AC's CrewChiefEx app is SimHub's source of AC opponents, not CrewChief), `CrewChiefCatalog`/phrase ids (data of the own radio), legacy comments about sessions stored from CrewChief. Behaviour changes: closing the window exits PitChief (no hide-to-tray, the tray only shows/exits); `AppSettings` is a plain record now (old keys ignored on read, dropped on save); the bridge enqueues a session tick every 100 ms (was the shared-memory poll) so `InSession` turning false is still published; `.pcrec` files with `shm`/`mqtt` events replay with those skipped (`SkippedLegacy`); Start = page head + own spotter card; Settings = Voice and PitChief groups (both pages re-render on a language switch). The user checked the app and it was merged to `master` (94d92b2). Nothing of S4a2's open items changed.
- **2026-12-02: `feat/brand-logo` and `feat/s4a2-voices` are both merged into `master`** (S4a2 merged before its Task 9 sample test and its final review, at the user's choice, so that S4c — CrewChief removal — starts from one base). Still open for S4a2: the user's voice sample test, the fresh-install size check, the final whole-branch review. The user confirmed the built-in voice works in game.
- Brand (2026-12-02, merged to `master` 14dfdea, spec `docs/superpowers/specs/2026-12-02-pitchief-logo-icon-design.md`, plan `docs/superpowers/plans/2026-12-02-pitchief-logo-icon.md`): the PitChief mark = amber tile with the race engineer's voice wave, a light racing line and a formula car seen from above (chosen by the user from mockups). Sources `assets/brand/*.svg` (`pitchief-mark.svg`, `pitchief-mark-small.svg` = wave only for 16–24 px, `pitchief-logo.svg` / `-light.svg` with the name); generated `assets/brand/pitchief.ico` (16–256 px, PNG frames) and `assets/brand/png/pitchief-{256,512,1024}.png` — regenerate after any SVG change with `powershell -ExecutionPolicy Bypass -File tools\brand\render-icons.ps1` (headless Edge, nothing downloaded; `BrandIconTests` checks the files). Used by: `ApplicationIcon` (exe, taskbar pins, shortcuts), `AppIcon` (embedded `.ico` for the window and tray; the old runtime-drawn "P" is gone), the sidebar `.mark` (inline SVG in `NavMenu.razor`). Sidebar subtitle is now "inżynier wyścigowy" / "race engineer". Windows caches exe icons: if Explorer or the Start menu still shows the old/default icon after a build, run `ie4uinit.exe -show` or sign out and in.
- S4a2 (merged to `master` 2026-12-02; was branch `feat/s4a2-voices`, Native execution of `docs/superpowers/plans/2026-11-10-pitchief-s4a2-voice-from-sample.md`; ledger `.superpowers/sdd/2026-11-10-pitchief-s4a2-voice-from-sample/progress.md`, git-ignored). Done: Task 1 (`SpeechTrim`), Task 2 (`VoiceLibrary`, `AppSettings.ActiveVoice`, `AppPaths.LocalFolder/VoiceGenFolder/VoicesFolder`), Task 3 (`RadioService` speaks `ActiveVoice` with whole-call fallback to the built-in pack; `PhrasePack.TryResolve`, `NotifyPackChanged`, `ActiveVoiceName`), Task 4 (`ChatterboxEngine` + `IVoiceProcess` + `assets/voicegen/voicegen.py`, checked on the spike env: hello cuda, voice 26.5 s, say ~6 s, `.pkuseg` lands in the engine home), Task 5 (`VoiceGenJob`), Task 6 (`VoiceEngineInstaller`: uv 0.13.7 SHA-256 checked → `uv python install 3.11` → venv → `uv pip install --require-hashes -r voicegen\requirements.txt` (cu124 index first, PyPI extra, `unsafe-best-match`) → `voicegen.py --download` → CUDA check; resumable via `install-steps.json`, done = `installed.json`; 10 GB free needed; `assets/voicegen/requirements.in/.txt` pinned with hashes), Task 7 (`VoiceGenService`: one job at a time, `voices\queue.json` survives restarts with manual pauses, no generation in a session nor 10 s after it, radio told at most every 30 s and before "done", one shared engine process released 5 min idle, Pause cancels the job and it resumes from the manifest, Delete waits for the job then clears `ActiveVoice`; wired in `CompositionRoot`/`App`, phrase lists copied to `voice\phrases.<lang>.txt`), Task 8 (Settings → Voice: `VoiceEngineSection` with size consent and uninstall confirm, `VoiceList` with active radio, progress, pause/resume, generate the other language, delete confirm, `AddVoiceForm` with consent checkbox; Start chip shows the active voice name). Task 9 in progress (real install, user's sample, in-game test). Suite 1212/1212 (Telemetry page bUnit tests flake now and then on re-render with `UnknownEventHandlerIdException`; green on rerun). Spike env (uv, Python 3.11, chatterbox) only in the session scratchpad; it wrote `%USERPROFILE%\.pkuseg` (91 MB) and `%USERPROFILE%\.local\bin\python3.11.exe` (remove both with the user's consent).
- S4a2 Task 9 findings (2026-11-10):
  - **Never start PitChief from a Claude Code shell for install tests.** The Claude desktop app is a packaged (MSIX) app: processes it starts get `%LOCALAPPDATA%`/`%APPDATA%` writes redirected to `%LOCALAPPDATA%\Packages\Claude_pzs8sxrjxfjjc\LocalCache\...`. uv then fails with "Missing expected target directory for Python minor version link" (its junction points to the real path, which does not exist inside the redirection). The user must start PitChief from the Start menu/shortcut. The agent's shell sees the same redirected view, so it cannot reliably delete real files under AppData either — give the user commands to run in their own PowerShell. Leftovers of the failed attempt are in that private copy (`...\LocalCache\Local\PitChief\voicegen`, 183 MB; also `recordings`, 33 MB — user's session recordings from agent-started runs, keep) and a registry value `HKCU\Software\Python\Astral\CPython3.11.18` pointing there (cleanup only with consent).
  - Fix 7b895c3: `uv python install 3.11 --no-bin --no-registry` (uv otherwise writes `python3.11.exe` into `%USERPROFILE%\.local\bin` and registers Python in HKCU).
  - The first real install (started by the user) succeeded but took 19 GB: `snapshot_download` fetched the whole `ResembleAI/chatterbox` repo (13 GB) and uv kept its 5.1 GB wheel cache. Fix d344eb0: `voicegen.py` downloads only `MODEL_FILES` (`ve.pt`, `t3_mtl23ls_v2.safetensors`, `s3gen.pt`, `grapheme_mtl_merged_expanded_v1.json`, `conds.pt`, `Cangjie5_TC.json`, ~3 GB, same list as `chatterbox.mtl_tts.from_pretrained`) and the installer deletes `voicegen\cache` after the packages step. Expected size now ~8.5 GB (venv 5.1 GB + model ~3 GB). Not yet verified on a fresh install.
  - Next: the user deletes `%LOCALAPPDATA%\PitChief\voicegen\cache` and `\hf` in their own PowerShell and starts PitChief (Host already rebuilt with the new `voicegen.py`); the model (~3 GB) then downloads on the first engine start. Then: the user's voice sample (path not given yet) → time to "Frazy do jazdy gotowe", listen to the rules phrases, make it active; in-game test (new voice for spotter and engineer, Piper fallback for calls the voice lacks, generation pauses in a session and resumes after it); then the final whole-branch review (fresh reviewer, plan's Review Focus) and finishing the branch.
  - The user wants replies in Polish.

## S4a in short (what exists now)

- **Radio = recorded phrases only.** `PitChief.Core/Radio`: `RadioCall` (parts: `Phrase`, `Seconds`, `Ordinal`, `LapTime`; priority Spotter > Urgent > Normal; expiry 1 s / 15 s / 8 s), `PhraseIds` = CrewChief message ids (`spotter/car_left`, `fuel/one_lap_fuel`, ...).
- `PitChief.Telemetry/Radio`: `MotionTracker` (heading from ≥ 1 m of movement, lateral g from points 2 m apart, calm = < 0.3 g for 1 s, teleport > 50 m), `Spotter` (15 m radius, alongside < 4.5 m along and 1–6 m aside, clear after 0.3 s beyond 5.5 m and an overlap > 0.5 s, still_there every 3 s, quiet in pit lane / < 30 km/h / 2 s after session start, rival speed only from position changes, extrapolation ≤ 0.3 s; side = `Spotter.RightOf` = right of heading (hx, hz) is (−hz, hx), checked on recorded laps), `Engineer` (fuel 4/2/1 once per stint, gaps every 2 laps or > 0.5 s change, position after 3 s, best lap, last lap, flags green/yellow/blue/black/chequered; race-only rules; pit lane: fuel only).
- New project `PitChief.Voice`: `NumberGrammar` (Polish 1 / 2–4 / 5+ seconds, gaps < 10 s as one clip, positions 1–56, lap times), `NumberTexts`, `PhraseCatalog.RequiredIds`, `PhrasePack` (manifest + variants `<id with / → __>__<n>.wav`, random variant, a call is said whole or not at all), `CrewChiefCatalog` (reads CrewChief `sounds/voice/**/subtitles.csv`, UTF-8 or Windows-1252, 25 categories), `PhraseList`, `WavTrim` (20 ms lead / 60 ms tail), `RadioQueue`, `IAudioOutput` / `NAudioOutput` (NAudio.WinMM 2.2.1, device by name) / `NullAudioOutput`, `RadioService` (subscribes to `IRaceStateStream` at full rate, re-stamps calls with its clock, playback loop every 20 ms, a higher priority cuts after the current clip, lost device logged once and retried after 5 s; `Reload()` after settings change; IDisposable + IAsyncDisposable).
- Assets (Host links each pack with its own `LinkBase="voice\<lang>"`; one shared LinkBase flattened both into `voice/`): `assets/voice/phrases.en.txt` (CrewChief catalogue 3799 lines / 1147 messages + numbers), `translations.pl.txt` (PitChief Polish translation of every line), `phrases.pl.txt` (built), packs `assets/voice/pl` (Piper `pl_PL-mc_speech-medium`, 351 recordings, 17 MB) and `en` (`en_GB-alan-medium`, 367, 18 MB) with only the ids the rules say. Host copies them to `voice/<language>/` next to PitChief.exe.
- Tool `tools/PitChief.PhraseGen`: `lists <CrewChief sounds\voice>` rebuilds the lists; `<pl|en> <piper.exe> <voice.onnx> --rules` (re)generates a pack (hash of text + voice skips unchanged clips, every clip trimmed). Piper: github.com/rhasspy/piper release 2023.11.14-2 windows; voices from huggingface.co/rhasspy/piper-voices v1.0.0.
- Start page: `OwnSpotterCard` under the CrewChief card (orb, on/off = `AppSettings.OwnSpotter`, chips engineer + voice language, test voice, warning when both spotters speak).
- Settings → **Głos** (`VoiceSection.razor`): own spotter, engineer, „CrewChief mówi” (off → `SpotterLaunchStep` sets the profile's `messages_volume` 0 and remembers the old value per profile in `AppSettings.CrewChiefVolumesBeforeMute` (-1 = the profile had none), restored to that profile and forgotten only after the profile was written), output device, volume, voice language, voice test, pack status, warning when both spotters speak.
- Still to do in S4a: the in-game check (sides, latency of clear, engineer timing). Later stages: S4a2 voice from a sample (Chatterbox, local generation of the whole catalogue), S4b conversation, S4c CrewChief removal; more engineer rules using the catalogue (tyres, penalties, pit windows, damage).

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
- **SimHub X/Z: the right of a heading (hx, hz) is (−hz, hx)** in AC and in LMU (not (hz, −hx)). Proven on recorded laps: Monza (clockwise) must turn right, COTA (anticlockwise) left (`SpotterSideTests`); the first S4a in-game test heard "left" for a car on the right.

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

- Tests: `dotnet test tests/PitChief.Tests` (790 tests after S4c, ~20 s). Must be green before every commit.
- Host build while PitChief runs: `dotnet build src/PitChief.Host -p:OutDir=<temp>/hostbuild/` (0 warnings required;
  TreatWarningsAsErrors is on).
- Run: `src/PitChief.Host/bin/Debug/net10.0-windows10.0.17763.0/PitChief.exe` (close the running one first, with OK). The user starts it; an agent-started PitChief writes AppData into the Claude app's private copy (MSIX redirection).
- Fixtures: `tests/PitChief.Tests/Fixtures/SimHub/` (`ac-laps`, `lmu-laps`, `ac-field`, `lmu-field` .pcrec = gzip,
  one RecordedEvent JSON per line; kinds `simhub`, `simhub-lb`; old `shm`/`mqtt` lines are skipped on replay). Test helper `TestSupport/SimHubRecording.cs`.
- Executor workspace (git-ignored): `.superpowers/sdd/<plan>/progress.md` = ledger of rulings per task.

## Open items

0. **S4a deferred minors (final review 2026-11-05)**: device index shift when a device caps query fails / 31-char names; Test voice can overlap race calls, audio-down fields not synchronised; no lateral hysteresis in the spotter (~6 m aside); spotter sides not reset when the player stops dead; Voice section shows the CrewChief note twice; `messages_volume` not in `SpotterLaunchStep.ManagedKeys`; spec §5 "no rival data → info in Settings" missing; `RadioService._stop` CTS not disposed. Full review: `docs/superpowers/spikes/2026-11-04-s4a-decisions.md`.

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
