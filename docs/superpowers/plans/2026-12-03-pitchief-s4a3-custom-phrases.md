# S4a3 — Voice-specific phrases Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Own voices get their own phrases (follow-ups after chosen moments, asides in quiet moments), said at random by a per-voice chattiness level.

**Architecture:** The phrases live in the voice's `voice.json` and are generated into its pack under ids `custom/<n>` by the existing VoiceGenJob/VoiceGenService. A pure `VoicePersonality` decides follow-ups and asides; RadioService asks it after every call it finished saying and on every idle loop turn, and resolves own phrases in the active voice's pack only. Settings → Voice gets an editor per own voice.

**Tech Stack:** .NET 10, Blazor (bUnit), xUnit; existing PitChief.Voice / PitChief.Core / PitChief.UI.

**Spec:** `docs/superpowers/specs/2026-12-03-pitchief-s4a3-custom-phrases-design.md`

Branch: `feat/s4a3-custom-phrases` (from `fix/voicegen-answers`, which is not merged yet).

## Global Constraints

- Chattiness table (spec §5): Off 0 % / never / —; Rarely 15 % / 6 min / 60 s; Sometimes 35 % / 3 min / 40 s; Often 60 % / 90 s / 25 s. Default Sometimes. One table in code (`Chattiness` → `ChattinessRules`).
- Follow-up: priority Normal, life 3 s from the end of the base call. Aside: in a session, own engineer on, queue empty, nothing played for 20 s, calm.
- Own phrases resolve in the active voice's pack only, never the built-in pack.
- Text 1–200 characters (trimmed); at most 50 phrases per voice; ids `custom/<n>`, n never reused in a voice; a follow-up needs ≥ 1 moment.
- `voice.json` without the new fields reads as no phrases, Sometimes.
- Tests never touch real AppData, Python, audio or the network. Polish and English UI texts. Full suite green and Host build with 0 warnings before every commit. Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; explicit `git add` paths.

## Review Focus

1. A follow-up queued while a spotter call waits or the driver is mid-corner must be dropped, never said after its 3 s.
2. Editing a phrase's text while its voice is generating must regenerate that phrase (hash) and never leave the old recording answering for the new text.
3. Deleting a phrase removes its recording and manifest entry in every language folder; deleting the whole voice still works.
4. Switching the active voice or the radio language mid-session: only the new voice's phrases of the new language are said; no phrase of the old voice.
5. An aside must not start while a call is playing or within 20 s after one; two own phrases are never closer than the level's minimum gap.

---

### Task 1: Phrase data in the voice (`VoiceLibrary`)

**Files:** Create `src/PitChief.Voice/CustomPhrases.cs`; modify `src/PitChief.Voice/VoiceLibrary.cs`; test `tests/PitChief.Tests/Voice/CustomPhrasesTests.cs`.

**Interfaces — Produces:**
- `public enum Chattiness { Off, Rarely, Sometimes, Often }` (JSON camelCase strings).
- `public enum PhraseMoment { RaceStart, PersonalBest, LastLap, Finish, YellowFlag, BlueFlag, BlackFlag, LowFuel, ClearAfterFight, PositionGained, PositionLost }`.
- `public enum CustomPhraseKind { FollowUp, Aside }`.
- `public sealed record CustomPhrase(string Id, string Text, CustomPhraseKind Kind, IReadOnlyList<PhraseMoment> Moments, string Language)`.
- `VoiceInfo` gains `public Chattiness Chattiness { get; init; } = Chattiness.Sometimes;` and `public IReadOnlyList<CustomPhrase> CustomPhrases { get; init; } = [];`.
- `VoiceLibrary.SavePhrases(string voiceId, Chattiness chattiness, IReadOnlyList<CustomPhrase> phrases) -> VoiceInfo`: validates (throws `ArgumentException` with a clear message), gives new phrases (Id empty) the next `custom/<n>`, deletes recordings and `phrases.json` entries of removed phrases in every language folder of the voice, writes `voice.json` atomically, raises `Changed`. Not for the built-in voice (`InvalidOperationException`).
- `public const int MaxPhrases = 50; public const int MaxPhraseLength = 200;`

- [ ] **Step 1: Write failing tests** — `Old_voice_json_reads_as_no_phrases_and_sometimes`, `Saved_phrases_round_trip_with_new_ids`, `Ids_are_never_reused_after_a_delete` (save 1,2; delete 2; add → `custom/3`), `Deleting_a_phrase_removes_its_recording_and_manifest_entry` (pl and en folders with `custom__2__1.wav` and its manifest entry), `Text_is_trimmed_and_limited` (empty / 201 characters / 51 phrases rejected), `A_follow_up_needs_a_moment`, `The_built_in_voice_has_no_phrases`.
- [ ] **Step 2: Run** `dotnet test tests/PitChief.Tests --filter FullyQualifiedName~CustomPhrasesTests` → FAIL (types missing).
- [ ] **Step 3: Implement.** The manifest edit reads `phrases.json` as JSON, drops entries whose `id` is a removed phrase, writes through a `.tmp` + move like VoiceGenJob.
- [ ] **Step 4: Run** → PASS; full suite green.
- [ ] **Step 5: Commit** `feat: own phrases and chattiness in voice.json`.

### Task 2: A call's own life (`RadioCall`)

**Files:** Modify `src/PitChief.Core/Radio/RadioCall.cs`; test `tests/PitChief.Tests/Radio/RadioQueueTests.cs` (extend).

**Interfaces — Produces:** `RadioCall` gains `public TimeSpan? Life { get; init; }`; `ExpiresAt` = `At + (Life ?? per-priority default)`.

- [ ] **Step 1: Failing test** `A_call_with_its_own_life_expires_after_it` (Normal call, Life 3 s: present at +2.9 s, gone at +3 s) and `Without_a_life_the_priority_default_applies`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS. **Step 5: Commit** `feat: radio calls can carry their own life`.

### Task 3: Generating the phrases (`VoiceGenJob`, `VoiceGenService`)

**Files:** Modify `src/PitChief.Voice/VoiceGenJob.cs`, `src/PitChief.Voice/VoiceGenService.cs`; tests `tests/PitChief.Tests/Voice/VoiceGenJobTests.cs`, `VoiceGenServiceTests.cs`.

**Interfaces — Consumes:** Task 1 `VoiceInfo.CustomPhrases`, `VoiceLibrary.SavePhrases`. **Produces:**
- `VoiceGenJob` constructor gains a last parameter `IReadOnlyList<(string Id, string Text)>? extra = null`; `Order()` = rule phrases, then `extra` (variant 1 each), then the rest. Extra phrases count in progress.
- `VoiceGenService.SavePhrasesAsync(string voiceId, Chattiness chattiness, IReadOnlyList<CustomPhrase> phrases) -> Task<VoiceInfo>`: `voices.SavePhrases`, stops a running job of that voice (as `Pause` does, then un-pauses), and `Enqueue`s every language that has phrases or a pack. The service passes the voice's phrases of the job's language as `extra`.

- [ ] **Step 1: Failing tests** — job: `Own_phrases_come_right_after_the_rule_phrases`, `An_edited_phrase_is_generated_again_and_an_unchanged_one_is_not` (hash). Service: `Saving_phrases_queues_the_voice_even_when_its_pack_is_done`, `Saving_phrases_while_the_voice_generates_restarts_the_job_with_them`, `Only_the_phrases_of_the_jobs_language_are_generated`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceGen` → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS; full suite. **Step 5: Commit** `feat: own phrases are generated with the voice`.

### Task 4: When to say them (`VoicePersonality`)

**Files:** Create `src/PitChief.Voice/VoicePersonality.cs`; test `tests/PitChief.Tests/Voice/VoicePersonalityTests.cs`.

**Interfaces — Produces:**
- `public sealed record ChattinessRules(double FollowUpChance, TimeSpan? AsideMean, TimeSpan MinGap)` with `public static ChattinessRules For(Chattiness level)` (the Global Constraints table).
- `public sealed class VoicePersonality(Func<double> random, TimeProvider time)`:
  - `void Use(VoiceInfo? voice, string language, Func<string, bool> recorded)` — the active voice (null = built-in: nothing is ever said), the radio language, and whether a phrase id has a recording in the active pack.
  - `RadioCall? AfterSaid(RadioCall said)` — maps the call to moments (spec §4 table: phrase ids `PhraseIds.EngGreen`, `EngBestLap`, `EngLastLap`, `EngChequered`, `EngYellow`, `EngBlue`, `EngBlack`, `EngFuel4/2/1`, `SpotClear/SpotClearLeft/SpotClearRight`; an `Ordinal(p)` call compared with the last `Ordinal` seen, the first one being no news), rolls the chance, picks a follow-up of that moment (not the last one picked if another exists), returns a Normal call `[Phrase(id)]` with `Life = 3 s`, `At = now`; null when the min gap since the last own phrase has not passed.
  - `RadioCall? Aside(bool idleAndCalm)` — when the next aside time has come and `idleAndCalm`, picks an aside (no repeat) and schedules the next one at `now + max(MinGap, -ln(1 - random()) × AsideMean)`; the first aside is scheduled one draw after `Use`.
  - `void Said(RadioCall call)` — records the time of any own phrase said (for the min gap).
- Random is injected (`Func<double>` in [0, 1)); RadioService uses `Random.Shared.NextDouble`.

- [ ] **Step 1: Failing tests** (fixed random, ManualTimeProvider): `Each_moment_maps_from_its_call` (theory over the table), `A_follow_up_comes_with_the_levels_chance` (random 0.34 → yes at Sometimes, 0.36 → no), `Off_says_nothing`, `The_same_phrase_is_not_picked_twice_in_a_row`, `No_follow_up_within_the_minimum_gap`, `Position_gained_and_lost_compare_with_the_last_said_position`, `The_first_position_is_no_news`, `Asides_wait_for_their_time_and_for_calm`, `Only_recorded_phrases_of_the_language_are_said`, `The_built_in_voice_has_no_personality`, `A_follow_up_lives_three_seconds`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS. **Step 5: Commit** `feat: voice personality decides follow-ups and asides`.

### Task 5: The radio says them (`RadioService`)

**Files:** Modify `src/PitChief.Voice/RadioService.cs`; test `tests/PitChief.Tests/Voice/RadioServicePersonalityTests.cs`.

**Interfaces — Consumes:** Task 2 `RadioCall.Life`, Task 4 `VoicePersonality`. **Produces:** `internal VoicePersonality Personality { get; init; }` (tests inject a fixed random); `LoadActive` calls `Personality.Use(...)` with the active pack's recorded ids; `StepAsync` calls `Personality.AfterSaid(call)` only when every clip of the call played (not cut, not interrupted) and enqueues the result; an own phrase (`custom/`) resolves via the active pack only (no built-in fallback) and calls `Personality.Said`; the loop asks `Personality.Aside(idleAndCalm)` when the queue is empty, nothing played for 20 s, `Calm`, the race state is in a session and `OwnEngineer` is on.

- [ ] **Step 1: Failing tests** (FakeAudioOutput, VoicePackFolder with `custom__1__1.wav`, fixed random): `A_follow_up_is_said_after_its_moment`, `A_cut_call_gets_no_follow_up`, `A_waiting_spotter_call_goes_before_a_follow_up_and_the_follow_up_expires`, `An_own_phrase_missing_in_the_pack_is_not_said_by_the_built_in_voice`, `An_aside_comes_when_idle_in_a_session`, `No_aside_without_the_own_engineer_or_outside_a_session`, `Switching_the_active_voice_switches_the_phrases`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS; full suite. **Step 5: Commit** `feat: the radio says the voice's own phrases`.

### Task 6: Editor in Settings → Voice

**Files:** Create `src/PitChief.UI/Components/CustomPhrasesEditor.razor`; modify `src/PitChief.UI/Components/VoiceList.razor`, `src/PitChief.UI/Resources/Strings.resx` + `Strings.pl.resx`, `src/PitChief.Voice/RadioService.cs` (`public Task<bool> PreviewAsync(string voiceId, string phraseId, CancellationToken ct)`: plays that recording on the chosen output, false when missing); test `tests/PitChief.Tests/UI/CustomPhrasesEditorTests.cs`.

**Produces (element ids):** row button `.voice-phrases` (own voices only, not while "checking"); editor `#phrases-<voiceId>` with `#phrases-chattiness` (select), rows `.phrase-row` with `.phrase-text`, `.phrase-kind`, `.phrase-moment[data-moment=…]` checkboxes, `.phrase-state`, `.phrase-play`, `.phrase-delete`; `#phrases-add`, `#phrases-save`, `#phrases-error`.

Texts (PL / EN): „Własne frazy” / "Own phrases"; „Gadatliwość” / "Chattiness"; „Wyłączona / Rzadko / Czasem / Często” / "Off / Rarely / Sometimes / Often"; „Dopowiedzenie” / "Follow-up"; „Wtrącenie” / "Aside"; moments: „Start wyścigu, Najlepsze okrążenie, Ostatnie okrążenie, Meta, Żółta flaga, Niebieska flaga, Czarna flaga, Mało paliwa, Czysto po walce, Zyskana pozycja, Stracona pozycja” / "Race start, Personal best, Last lap, Finish, Yellow flag, Blue flag, Black flag, Low fuel, Clear after a fight, Position gained, Position lost"; „Dodaj frazę” / "Add phrase"; „Zapisz” / "Save"; states „gotowa / w kolejce / błąd: {0}” / "ready / waiting / error: {0}"; errors „Fraza nie może być pusta”, „Fraza może mieć najwyżej 200 znaków”, „Dopowiedzenie potrzebuje co najmniej jednego momentu”, „Najwyżej 50 fraz” and EN equivalents.

- [ ] **Step 1: Failing tests** — `Own_voices_have_a_phrases_button_and_the_built_in_one_has_not`, `Chattiness_is_saved_at_once`, `Adding_and_saving_a_follow_up_queues_generation`, `A_follow_up_without_a_moment_is_not_saved`, `Too_long_text_shows_the_error`, `Ready_phrases_can_be_played`, `Deleting_a_phrase_and_saving_removes_it`, `Texts_in_english`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement** (save goes through `VoiceGenService.SavePhrasesAsync`; chattiness change saves at once with the current phrases). **Step 4: Run** → PASS; full suite; visual check of the editor (bUnit markup + css in the browser pane, PL and EN). **Step 5: Commit** `feat: own phrases editor in Settings`.

### Task 7: Real check and handoff

**Files:** `docs/HANDOFF.md`.

- [ ] **Step 1:** Full suite green; Host build 0 warnings.
- [ ] **Step 2: STOP — user's OK** to close and rebuild PitChief (the user starts it). The user adds 3–4 phrases to "Makłowicz" (a follow-up for personal best, one for position gained, an aside), waits for them to generate, plays them in the editor, drives a session at "Often".
- [ ] **Step 3:** Fix what the drive shows (each fix with its failing test first).
- [ ] **Step 4:** HANDOFF section "S4a3 in short"; commit `docs: S4a3 handoff`; final whole-branch review; merge only with the user's OK.
