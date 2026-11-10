# PitChief S4a2: własne głosy z próbki — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Użytkownik dodaje głos z pliku z próbką, PitChief lokalnie (Chatterbox na GPU) generuje z niego paczkę fraz w tle, a radio mówi aktywnym głosem — z przejściem na wbudowanego Pipera, dopóki paczka nie ma potrzebnych nagrań.

**Architecture:** W `PitChief.Voice`: `SpeechTrim` (przycinanie), `VoiceLibrary` (głosy na dysku), `ChatterboxEngine` (rozmowa JSON z procesem `voicegen.py` przez `IVoiceProcess`), `VoiceGenJob` (algorytm generowania jednej paczki), `VoiceGenService` (kolejka, pauza w sesji, wznowienie), `VoiceEngineInstaller` (uv + Python 3.11 + pakiety z hashami + model). `RadioService` ładuje paczkę aktywnego głosu i wbudowaną. UI: Ustawienia → Głos (silnik, lista głosów, formularz), chip na karcie Start.

**Tech Stack:** .NET 10, Blazor (BlazorWebView), xUnit + bUnit; Python 3.11 + `chatterbox-tts==0.1.7` + `torch==2.6.0+cu124` w procesie pomocniczym (instalowany u użytkownika, nie w repo). Bez nowych pakietów NuGet.

**Spec:** `docs/superpowers/specs/2026-11-10-pitchief-s4a2-voice-from-sample-design.md`; wyniki testu silnika: `docs/superpowers/spikes/2026-11-10-s4a2-chatterbox-spike.md`. Kontekst: `docs/HANDOFF.md` (sekcja „S4a in short”).

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Gałąź `feat/s4a2-voices` od `master` (10b5894 lub nowszy).
- Foldery: silnik `%LOCALAPPDATA%\PitChief\voicegen`, głosy `%LOCALAPPDATA%\PitChief\voices\<id>` (nowe `AppPaths.LocalFolder`, `AppPaths.VoiceGenFolder`, `AppPaths.VoicesFolder`). Każda klasa dostaje folder w konstruktorze; testy używają `Path.GetTempPath()` — **nigdy** prawdziwego `%LOCALAPPDATA%`, `%USERPROFILE%`, sieci ani Pythona.
- Generowanie: temperatura **0,5**, CFG **0,3**, `language_id` = język paczki; zapis 16-bit PCM 24 kHz.
- Przycinanie (`SpeechTrim`): ramki **20 ms**, mowa = RMS > **0,02** (skala −1..1), zostaje od **20 ms** przed pierwszą ramką z mową do pierwszej przerwy ≥ **0,35 s**, plus **60 ms**.
- Nadzór silnika: limit odpowiedzi **120 s**; **3** restarty z rzędu → błąd silnika; **20** pominiętych zdań z rzędu → zatrzymanie; proces kończy się **5 min** po ostatnim zadaniu.
- Zadanie: manifest atomowo co **10** nagrań i na końcu/przerwaniu; pauza w sesji, wznowienie **10 s** po końcu sesji; zdarzenie „dopisano” do radia najwyżej co **30 s**.
- Instalacja: `uv` **0.13.7** (SHA-256 przypięty w kodzie), Python **3.11**, `assets/voicegen/requirements.txt` z `--require-hashes`, model `ResembleAI/chatterbox` rewizja **5bb1f6ee58e50c3b8d408bc82a6d3740c2db6e18**; wymagane wolne miejsce **10 GB** przed instalacją, **500 MB** przed generowaniem; pytanie o zgodę z rozmiarem „ok. 6 GB do pobrania, ok. 8,5 GB na dysku”.
- Próbka: WAV lub MP3, **5–60 s**; potwierdzenie zgody wymagane; kopia w folderze głosu.
- Proces silnika dostaje `HF_HOME=<voicegen>\hf`, `HOME` i `USERPROFILE`=`<voicegen>\home`, `PYTHONUTF8=1`, `PYTHONIOENCODING=utf-8` (nic do profilu użytkownika).
- Teksty UI PL + EN (resx); testy UI w kolekcji `"UI"`; `git add` z jawnymi ścieżkami; nigdy `/spikes/` ani `.superpowers/`; commity kończą się `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; bez push. Pobrania tylko za zgodą użytkownika. Zamknięcie/restart PitChiefa tylko za zgodą.
- **Po każdym zakończonym zadaniu zaktualizuj `docs/HANDOFF.md`** i zatwierdź go razem z zadaniem.

## Review Focus

1. **Ścieżki z polskimi znakami i spacjami** (`C:\Users\Bart\Nagrania\mój głos.mp3`, folder głosu „Głos ligowy”) — JSON do procesu i z powrotem bez zniekształceń; test w Task 4 (`Paths_with_polish_letters_and_spaces_round_trip`).
2. **Zamknięcie PitChiefa w trakcie generowania** — manifest nigdy nie jest uszkodzony (zapis przez plik tymczasowy + przeniesienie), po wznowieniu nagrania z manifestu są pomijane, a plik bez wpisu w manifeście jest generowany ponownie; test w Task 5 (`A_crash_between_manifest_writes_loses_nothing_but_the_last_files`).
3. **Usunięcie głosu w trakcie jego generowania / usunięcie aktywnego głosu** — zadanie najpierw zatrzymane, potem folder usunięty, radio wraca do wbudowanego; test w Task 7 (`Deleting_a_voice_that_is_generating_stops_it_first`).
4. **Start sesji w trakcie zdania / sesja „miga”** (InSession przez chwilę false) — bieżące zdanie się kończy, potem pauza; wznowienie dopiero po 10 s ciągłego braku sesji; test w Task 7 (`A_session_flicker_does_not_resume_before_ten_seconds`).
5. **Zmiana języka głosu w trakcie generowania** — zadanie dla poprzedniego języka trwa dalej, radio mówi nowym językiem z wbudowanego, dopóki nowy język nie zostanie wygenerowany; test w Task 3 (`A_language_without_a_pack_of_the_active_voice_uses_the_built_in_voice`).

---

## Struktura plików

**Nowe (`src/PitChief.Voice/`):** `SpeechTrim.cs`, `VoiceLibrary.cs` (+ `VoiceInfo`), `IVoiceProcess.cs` (+ `IVoiceProcessFactory`, `WindowsVoiceProcessFactory`), `ChatterboxEngine.cs` (+ `IVoiceEngine`), `VoiceGenJob.cs`, `VoiceGenService.cs`, `VoiceEngineInstaller.cs` (+ `IDownloader`, `ICommandRunner`, `HttpDownloader`, `ProcessCommandRunner`).
**Nowe zasoby:** `assets/voicegen/voicegen.py`, `assets/voicegen/requirements.in`, `assets/voicegen/requirements.txt` (z hashami).
**Nowe UI:** `src/PitChief.UI/Components/VoiceEngineSection.razor`, `VoiceList.razor`, `AddVoiceForm.razor`.
**Zmieniane:** `src/PitChief.Core/AppPaths.cs`, `src/PitChief.Core/AppSettings.cs` (`ActiveVoice`), `src/PitChief.Voice/PhrasePack.cs` (`TryResolve`), `src/PitChief.Voice/RadioService.cs`, `src/PitChief.UI/Components/VoiceSection.razor`, `src/PitChief.UI/Components/OwnSpotterCard.razor`, `src/PitChief.UI/Resources/Strings*.resx`, `src/PitChief.Host/CompositionRoot.cs`, `src/PitChief.Host/App.xaml.cs`, `src/PitChief.Host/PitChief.Host.csproj` (kopiowanie `assets/voicegen`), `tests/PitChief.Tests/UI/UiTestContext.cs`.
**Testy:** `tests/PitChief.Tests/Voice/SpeechTrimTests.cs`, `VoiceLibraryTests.cs`, `RadioServiceVoiceTests.cs`, `ChatterboxEngineTests.cs`, `VoiceGenJobTests.cs`, `VoiceGenServiceTests.cs`, `VoiceEngineInstallerTests.cs`, `tests/PitChief.Tests/UI/VoiceLibraryUiTests.cs`, `tests/PitChief.Tests/Fakes/FakeVoiceEngine.cs`, `FakeVoiceProcess.cs`.

---

### Task 1: Przycinanie wygenerowanych nagrań (`SpeechTrim`)

**Files:** `src/PitChief.Voice/SpeechTrim.cs`; test `tests/PitChief.Tests/Voice/SpeechTrimTests.cs`

**Interfaces:**
- Produces: `static class SpeechTrim { const double FrameSeconds = 0.02, SpeechRms = 0.02, PauseSeconds = 0.35, LeadSeconds = 0.02, TailSeconds = 0.06; static byte[] KeepFirstUtterance(byte[] wav16); }` — WAV 16-bit mono z nagłówkiem 44 B (taki jak zapisuje `voicegen.py`); zwraca nowy WAV z poprawionymi rozmiarami w nagłówku; bez mowy albo inny format → ta sama tablica.

- [ ] **Step 1: Write failing tests** (pomocnik testowy buduje WAV z odcinków: cisza / ton 0,3 amplitudy / cisza):

```csharp
[Fact] public void Silence_around_a_word_is_cut_to_the_margins()          // 0,5 s cisza, 0,5 s ton, 0,5 s cisza → 0,5 + 0,02 + 0,06 ± 0,02 s
[Fact] public void Sounds_after_a_pause_are_dropped()                     // ton 0,4 s, cisza 0,4 s, ton 0,3 s (dogadane) → ~0,4 + marginesy
[Fact] public void A_short_comma_pause_is_kept()                          // ton 0,4, cisza 0,2, ton 0,4 → całość ~1,0 + marginesy
[Fact] public void A_clip_without_speech_or_not_16_bit_is_returned_as_it_is()
```

- [ ] **Step 2: Run** `dotnet test tests/PitChief.Tests --filter FullyQualifiedName~SpeechTrimTests` → FAIL (brak typu).
- [ ] **Step 3: Implement** wg Global Constraints (RMS na ramkach, pierwsza ramka z mową, przerwa liczona w ramkach).
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: trim generated speech to the first utterance` (+ HANDOFF).

### Task 2: Biblioteka głosów (`VoiceLibrary`) i aktywny głos

**Files:** `src/PitChief.Voice/VoiceLibrary.cs`, `src/PitChief.Core/AppPaths.cs`, `src/PitChief.Core/AppSettings.cs`; test `tests/PitChief.Tests/Voice/VoiceLibraryTests.cs`

**Interfaces:**
- Produces:
  - `AppPaths.LocalFolder` (`LocalApplicationData\PitChief`), `AppPaths.VoiceGenFolder` (`…\voicegen`), `AppPaths.VoicesFolder` (`…\voices`).
  - `AppSettings.ActiveVoice` (`string?`, null = wbudowany) — w `Equals`/`GetHashCode`.
  - `sealed record VoiceInfo(string Id, string Name, string Engine, DateTimeOffset Created, bool Consent, string SampleFile)`; `VoiceInfo.BuiltInId = "builtin"`.
  - `sealed class VoiceLibrary(string voicesFolder, string builtInFolder, TimeProvider time) { IReadOnlyList<VoiceInfo> List(); VoiceInfo Add(string name, string sampleFile, bool consent); void Delete(string id); string PackFolder(string id, string language); bool HasPack(string id, string language); event Action? Changed; }` — `List()` zaczyna od wbudowanego (`Name = "Piper mc_speech"`); `Add` rzuca `ArgumentException`, gdy `consent == false`, nazwa pusta, plik nie istnieje lub rozszerzenie inne niż `.wav`/`.mp3`; id = slug nazwy (małe litery ASCII, polskie znaki → łacińskie, spacje → `-`) + `-` + 4 znaki z `Guid`; kopiuje próbkę jako `sample.<ext>`, zapisuje `voice.json`. `PackFolder(BuiltInId, lang)` = `<builtInFolder>\<lang>`. `Delete(BuiltInId)` → `InvalidOperationException`.

- [ ] **Step 1: Write failing tests** — `Built_in_voice_is_always_first`, `Adding_copies_the_sample_and_writes_voice_json`, `Consent_is_required`, `Only_wav_or_mp3_samples`, `Polish_names_give_ascii_ids` (`„Głos ligowy”` → id zaczyna się od `glos-ligowy-`), `Deleting_removes_the_folder`, `The_built_in_voice_cannot_be_deleted`, `A_broken_voice_json_is_skipped_not_thrown`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceLibraryTests` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: voice library with named voices`.

### Task 3: Radio mówi aktywnym głosem, z przejściem na wbudowany

**Files:** `src/PitChief.Voice/PhrasePack.cs`, `src/PitChief.Voice/RadioService.cs`, `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`; test `tests/PitChief.Tests/Voice/RadioServiceVoiceTests.cs`

**Interfaces:**
- Consumes: `VoiceLibrary`, `AppSettings.ActiveVoice` (Task 2).
- Produces: `PhrasePack.TryResolve(RadioCall call)` — jak `Resolve`, ale bez logu braków; konstruktor `RadioService(…, VoiceLibrary voices)` zamiast parametru `voiceFolder` (folder wbudowany idzie przez `VoiceLibrary`); `RadioService.ActiveVoiceName` (`string`); `RadioService.NotifyPackChanged()` — przeładowuje paczkę aktywnego głosu (wywołuje `VoiceGenService`); `PackStatus` dotyczy wbudowanej paczki (bez zmian znaczenia dla S4a).

Zachowanie: `Reload()` ładuje wbudowaną paczkę `PackFolder(BuiltInId, lang)` i — gdy `ActiveVoice` jest ustawiony i głos istnieje — paczkę `PackFolder(active, lang)`; nieistniejący głos → `ActiveVoice` traktowany jak null (bez zapisu). `StepAsync`: `active?.TryResolve(call) ?? builtIn.Resolve(call)`. `TestAsync` mówi aktywnym głosem, gdy ma oba klipy, inaczej wbudowanym.

- [ ] **Step 1: Write failing tests** — `The_active_voice_says_the_call`, `A_call_the_active_voice_cannot_say_whole_comes_from_the_built_in_voice` (aktywny ma `spot_left`, nie ma `gap_1_2` → cały komunikat odstępu z wbudowanego, oba klipy z wbudowanego), `A_missing_active_voice_falls_back_without_logging_each_call`, `A_language_without_a_pack_of_the_active_voice_uses_the_built_in_voice` (Review Focus 5), `NotifyPackChanged_picks_up_new_recordings`. Istniejące `RadioServiceTests` i testy UI dostosować do nowego konstruktora (wbudowany folder przez `VoiceLibrary` w katalogu tymczasowym).
- [ ] **Step 2: Run** `--filter FullyQualifiedName~RadioService` → FAIL.
- [ ] **Step 3: Implement**; `CompositionRoot`: `VoiceLibrary(AppPaths.VoicesFolder, Path.Combine(AppContext.BaseDirectory, "voice"), TimeProvider.System)` jako singleton, wstrzyknięty do `RadioService`.
- [ ] **Step 4: Run** → PASS; cały zestaw zielony; `dotnet build src/PitChief.Host -p:OutDir=<temp>/hostbuild/` → 0 ostrzeżeń.
- [ ] **Step 5: Commit** `feat: radio speaks the active voice, built-in fallback per call`.

### Task 4: Silnik Chatterbox — proces i protokół

**Files:** `assets/voicegen/voicegen.py`, `src/PitChief.Voice/IVoiceProcess.cs`, `src/PitChief.Voice/ChatterboxEngine.cs`, `src/PitChief.Host/PitChief.Host.csproj` (`<None Include="..\..\assets\voicegen\voicegen.py" LinkBase="voicegen" CopyToOutputDirectory="PreserveNewest" />`); testy `tests/PitChief.Tests/Voice/ChatterboxEngineTests.cs`, `tests/PitChief.Tests/Fakes/FakeVoiceProcess.cs`

**Interfaces:**
- Produces:
  - `interface IVoiceProcess : IDisposable { Task WriteLineAsync(string line, CancellationToken ct); Task<string?> ReadLineAsync(CancellationToken ct); bool HasExited { get; } void Kill(); }`
  - `interface IVoiceProcessFactory { IVoiceProcess Start(string python, string script, IReadOnlyDictionary<string, string> environment); }`; `WindowsVoiceProcessFactory` (`Process` z przekierowanym stdin/stdout/stderr UTF-8, `CreateNoWindow`, stderr do loggera).
  - `sealed record EngineHello(string Device, double VramTotalGb)`; `sealed record SayResult(bool Ok, double Seconds, string? Error)`.
  - `interface IVoiceEngine : IAsyncDisposable { Task<EngineHello> StartAsync(CancellationToken ct); Task<double> LoadVoiceAsync(string sampleFile, CancellationToken ct); Task<SayResult> SayAsync(string text, string language, string outFile, CancellationToken ct); }`
  - `sealed class ChatterboxEngine(IVoiceProcessFactory factory, string engineFolder, ILogger<ChatterboxEngine> logger, TimeProvider time) : IVoiceEngine` — python = `<engineFolder>\venv\Scripts\python.exe`, skrypt = `<AppContext.BaseDirectory>\voicegen\voicegen.py` (właściwość `ScriptPath` do nadpisania w testach); środowisko z Global Constraints; JSON przez `System.Text.Json` (polskie znaki bez escapowania nie są wymagane — ważna jest poprawność round-tripu); `SayAsync` z limitem 120 s; padnięcie procesu albo limit → `Kill`, restart, ponowne `voice` z ostatnią próbką i ponowienie zdania; 3 restarty z rzędu → `VoiceEngineFailedException`; `LoadVoiceAsync` z `ok:false` → `VoiceSampleException(message)`.
  - `voicegen.py`: polecenia `hello` / `voice` / `say` / `quit` (spec §4.2), `--download` (pobiera rewizję modelu i kończy), `say` stosuje `temperature` 0,5 / `cfg_weight` 0,3 z polecenia, zapisuje `torchaudio.save(..., encoding="PCM_S", bits_per_sample=16)`; `voice` sprawdza 5–60 s i wywołuje `prepare_conditionals` raz; każdy wyjątek → `{"ok":false,"error":...}` bez kończenia procesu.

- [ ] **Step 1: Write failing tests** (`FakeVoiceProcess` odtwarza scenariusz: lista oczekiwanych poleceń → odpowiedzi, opcjonalnie „pada po N poleceniach” albo „milczy”):

```csharp
[Fact] public async Task Start_says_hello_and_reports_the_device()
[Fact] public async Task Say_sends_the_text_language_file_and_settings()        // JSON ma temperature 0.5, cfg 0.3, lang "pl"
[Fact] public async Task Paths_with_polish_letters_and_spaces_round_trip()     // Review Focus 1: "C:\\Głosy\\mój głos.mp3"
[Fact] public async Task A_crashed_process_is_restarted_and_the_phrase_repeated()
[Fact] public async Task No_answer_in_120_seconds_restarts_the_process()       // ManualTimeProvider
[Fact] public async Task Three_restarts_in_a_row_fail_the_engine()
[Fact] public async Task A_bad_sample_is_reported_not_thrown_as_a_crash()
[Fact] public async Task The_engine_environment_keeps_files_out_of_the_user_profile() // HF_HOME, HOME, USERPROFILE pod engineFolder
```

- [ ] **Step 2: Run** `--filter FullyQualifiedName~ChatterboxEngineTests` → FAIL.
- [ ] **Step 3: Implement** C# i `voicegen.py` (skrypt na wzór testu ze spike'u: `ChatterboxMultilingualTTS.from_pretrained` z `local_dir`/rewizją, `prepare_conditionals`, `generate(text, language_id, temperature, cfg_weight)`).
- [ ] **Step 4: Run** → PASS; cały zestaw zielony. Ręczne sprawdzenie skryptu na środowisku ze spike'u (scratchpad sesji, jeśli jeszcze istnieje): `hello`, `voice` z próbką PL, `say "lewa"` → plik WAV 16-bit.
- [ ] **Step 5: Commit** `feat: Chatterbox engine process and protocol`.

### Task 5: Generowanie jednej paczki (`VoiceGenJob`)

**Files:** `src/PitChief.Voice/VoiceGenJob.cs`; testy `tests/PitChief.Tests/Voice/VoiceGenJobTests.cs`, `tests/PitChief.Tests/Fakes/FakeVoiceEngine.cs`

**Interfaces:**
- Consumes: `IVoiceEngine` (Task 4), `SpeechTrim` (Task 1), `PhraseList`, `PhraseCatalog.RequiredIds()`, `PhrasePack.FileName` (S4a).
- Produces:
  - `sealed record VoiceGenProgress(int Done, int Total, bool RulesReady, TimeSpan? Remaining)`.
  - `sealed class VoiceGenJob(IVoiceEngine engine, string sampleFile, string phraseListFile, string packFolder, string voiceId, string language, TimeProvider time, ILogger logger) { IReadOnlyList<(string Id, int Variant, string Text)> Order(); Task RunAsync(Func<CancellationToken, Task> waitWhilePaused, IProgress<VoiceGenProgress> progress, CancellationToken ct); }` — `Order()`: warianty id z `RequiredIds()` w kolejności listy, potem reszta listy; `RunAsync`: `LoadVoiceAsync`, potem dla każdego zdania (`waitWhilePaused` przed każdym) `SayAsync` do pliku `.raw.wav` → `SpeechTrim.KeepFirstUtterance` → zapis `FileName(id, wariant)` → wpis do manifestu (`id`, `text`, `file`, `durationMs`, `hash` = SHA-256 z `text + "\n" + voiceId + "\n0.5/0.3"`); pomija wpisy manifestu z tym samym hashem i istniejącym plikiem; manifest (format S4a, `voice` = voiceId, `sampleRate` 24000) atomowo (plik `.tmp` + `File.Move(overwrite)`) co 10 nagrań, na końcu i przy przerwaniu; `SayResult.Ok == false` → pominięte, licznik z rzędu, 20 → `VoiceGenStoppedException`; `RulesReady` = wszystkie warianty `RequiredIds()` są w manifeście.

- [ ] **Step 1: Write failing tests** (`FakeVoiceEngine` zapisuje WAV z tonem o długości zależnej od tekstu, liczy wywołania, może zwracać błąd dla wybranych tekstów):

```csharp
[Fact] public void Rule_phrases_come_first()
[Fact] public async Task Every_recording_is_trimmed_and_listed_in_the_manifest()
[Fact] public async Task A_resumed_job_skips_what_is_done()
[Fact] public async Task A_crash_between_manifest_writes_loses_nothing_but_the_last_files()   // Review Focus 2
[Fact] public async Task Progress_reports_rules_ready_after_the_rule_phrases()
[Fact] public async Task A_failed_phrase_is_skipped_and_twenty_in_a_row_stop_the_job()
[Fact] public async Task Cancelling_writes_the_manifest()
[Fact] public async Task The_job_waits_while_paused_before_each_phrase()
```

- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceGenJobTests` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: generate a voice pack phrase by phrase`.

### Task 6: Instalator silnika (`VoiceEngineInstaller`)

**Files:** `src/PitChief.Voice/VoiceEngineInstaller.cs`, `assets/voicegen/requirements.in`, `assets/voicegen/requirements.txt`, `src/PitChief.Host/PitChief.Host.csproj` (kopiowanie `requirements.txt` do `voicegen\`); test `tests/PitChief.Tests/Voice/VoiceEngineInstallerTests.cs`

**Interfaces:**
- Produces:
  - `enum EngineState { Missing, Installing, Ready, Failed }`; `sealed record InstallStatus(EngineState State, string? Step, double Fraction, string? Error)`.
  - `interface IDownloader { Task DownloadAsync(Uri url, string file, IProgress<double> progress, CancellationToken ct); }` (`HttpDownloader` z `HttpClient` z DI).
  - `interface ICommandRunner { Task<int> RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, Action<string> output, CancellationToken ct); }` (`ProcessCommandRunner`).
  - `sealed class VoiceEngineInstaller(string engineFolder, string resourcesFolder, IDownloader downloader, ICommandRunner runner, Func<string, long> freeBytes, ILogger logger) { InstallStatus Status { get; } event Action? Changed; Task InstallAsync(CancellationToken ct); void Uninstall(); const long RequiredFreeBytes = 10L << 30; }` — kroki w kolejności: `uv` (pobranie zip z `https://github.com/astral-sh/uv/releases/download/0.13.7/uv-x86_64-pc-windows-msvc.zip`, SHA-256 stała `UvSha256` — wartość ustalona w Step 3 z oficjalnego pliku `.sha256` z tego wydania, rozpakowanie), `python` (`uv python install 3.11` z `UV_PYTHON_INSTALL_DIR`), `venv` (`uv venv --python 3.11`), `packages` (`uv pip install --require-hashes -r requirements.txt --index-strategy unsafe-best-match`, z `UV_CACHE_DIR` w folderze silnika), `model` (`python voicegen.py --download`), `check` (`hello` przez `ChatterboxEngine` → `device == "cuda"`, inaczej błąd „Silnik wymaga karty NVIDIA”), na końcu `installed.json` (`{"uv":"0.13.7","python":"3.11","chatterbox":"0.1.7","model":"5bb1f6…","date":…}`). Każdy ukończony krok zapisany w `install-steps.json`; ponowne `InstallAsync` zaczyna od pierwszego niezakończonego. `Status` przy starcie: `installed.json` istnieje → `Ready`.
- `requirements.in`: `chatterbox-tts==0.1.7`, `torch==2.6.0+cu124`, `torchaudio==2.6.0+cu124`, `setuptools==80.10.2`, `numpy==1.26.4`, `transformers==5.2.0`, `resemble-perth==1.0.1`; `requirements.txt` = `uv pip compile requirements.in --generate-hashes --python-version 3.11 --index-url https://download.pytorch.org/whl/cu124 --extra-index-url https://pypi.org/simple --index-strategy unsafe-best-match` (uruchomione raz u dewelopera, wynik w repo).

- [ ] **Step 1: Write failing tests** (fałszywe pobieranie i fałszywy runner zapisują, co wywołano; katalog tymczasowy):

```csharp
[Fact] public async Task Steps_run_in_order_and_end_ready()
[Fact] public async Task A_wrong_uv_hash_fails_without_unpacking()
[Fact] public async Task An_interrupted_install_resumes_at_the_first_unfinished_step()
[Fact] public async Task Not_enough_disk_space_stops_before_any_download()
[Fact] public async Task No_cuda_marks_the_install_failed_not_ready()
[Fact] public async Task Packages_are_installed_with_hashes_and_the_cache_in_the_engine_folder()
[Fact] public void An_existing_installed_json_means_ready()
[Fact] public void Uninstall_removes_the_engine_folder_and_keeps_voices()
```

- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceEngineInstallerTests` → FAIL.
- [ ] **Step 3: Implement**; wygeneruj `requirements.txt` poleceniem z Interfaces (u dewelopera, potrzebny `uv` — ze spike'u albo pobrany za zgodą; to pobiera tylko metadane indeksów), wpisz `UvSha256` z pliku `uv-x86_64-pc-windows-msvc.zip.sha256` wydania 0.13.7.
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: voice engine installer (uv, Python 3.11, pinned packages, model)`.

### Task 7: Usługa generowania (`VoiceGenService`) — kolejka, sesja, wznowienie

**Files:** `src/PitChief.Voice/VoiceGenService.cs`, `src/PitChief.Host/CompositionRoot.cs`, `src/PitChief.Host/App.xaml.cs`; test `tests/PitChief.Tests/Voice/VoiceGenServiceTests.cs`

**Interfaces:**
- Consumes: `VoiceLibrary` (2), `RadioService.NotifyPackChanged` (3), `IVoiceEngine` (4), `VoiceGenJob` (5), `VoiceEngineInstaller.Status` (6), `IRaceStateStream`.
- Produces: `sealed class VoiceGenService(VoiceLibrary voices, Func<IVoiceEngine> engineFactory, VoiceEngineInstaller installer, IRaceStateStream race, RadioService radio, string phraseListsFolder, Func<string, long> freeBytes, TimeProvider time, ILogger<VoiceGenService> logger) : IAsyncDisposable { Task StartAsync(CancellationToken ct); Task<VoiceInfo> AddVoiceAsync(string name, string sampleFile, bool consent, string language, CancellationToken ct); void Enqueue(string voiceId, string language); void Pause(string voiceId); void Resume(string voiceId); Task DeleteVoiceAsync(string voiceId); VoiceGenState StateOf(string voiceId, string language); event Action? Changed; }`; `sealed record VoiceGenState(string Status /* "idle"|"queued"|"generating"|"paused"|"waiting-session"|"failed"|"done" */, VoiceGenProgress? Progress, string? Error)`.

Zachowanie: jedno zadanie na raz; kolejka zapisana w `<voicesFolder>\queue.json` (wznowienie po starcie PitChiefa: `StartAsync` wkłada z powrotem niedokończone zadania, pauzy ręczne zachowane); `waitWhilePaused` = pauza ręczna albo sesja (`RaceState.InSession`), a po końcu sesji dodatkowo 10 s ciągłego braku sesji; `NotifyPackChanged` aktywnego głosu najwyżej co 30 s i na końcu zadania; `DeleteVoiceAsync` anuluje i czeka na koniec zadania tego głosu, usuwa z kolejki, kasuje folder, a gdy był aktywny — `ActiveVoice = null` i `radio.Reload()`; silnik zwalniany 5 min po ostatnim zadaniu; brak gotowego silnika → zadania czekają w kolejce ze stanem „waiting-engine” w `Error`; przed startem zadania wolne miejsce < 500 MB (`freeBytes(voicesFolder)`) → stan `failed` z błędem „brak miejsca na dysku”; `AddVoiceAsync` = `voices.Add` → `engine.LoadVoiceAsync(sample)` (sprawdza 5–60 s i format) → przy `VoiceSampleException` głos jest usuwany i wyjątek idzie dalej (formularz pokazuje komunikat) → inaczej `Enqueue(id, language)`.

- [ ] **Step 1: Write failing tests** (fałszywy silnik, `FakeRaceStateStream`, `ManualTimeProvider`, katalog tymczasowy):

```csharp
[Fact] public async Task A_queued_voice_is_generated_and_reported_done()
[Fact] public async Task The_job_waits_during_a_session_and_resumes_ten_seconds_after_it()
[Fact] public async Task A_session_flicker_does_not_resume_before_ten_seconds()        // Review Focus 4
[Fact] public async Task An_unfinished_queue_resumes_after_a_restart()
[Fact] public async Task Deleting_a_voice_that_is_generating_stops_it_first()          // Review Focus 3
[Fact] public async Task The_radio_is_told_about_new_recordings_at_most_every_thirty_seconds()
[Fact] public async Task Without_a_ready_engine_jobs_wait()
[Fact] public async Task Manual_pause_survives_a_restart()
[Fact] public async Task A_sample_the_engine_rejects_is_not_added()
[Fact] public async Task Too_little_disk_space_fails_the_job_before_it_starts()
```

- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceGenServiceTests` → FAIL.
- [ ] **Step 3: Implement**; `CompositionRoot`: `VoiceEngineInstaller(AppPaths.VoiceGenFolder, Path.Combine(AppContext.BaseDirectory, "voicegen"), new HttpDownloader(http), new ProcessCommandRunner(), path => new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace, logger)`, `VoiceGenService(..., Path.Combine(AppContext.BaseDirectory, "voice"), ...)`; listy fraz `phrases.<lang>.txt` kopiowane przez Host do `voice\` (dopisać do `PitChief.Host.csproj`); `App.xaml.cs` startuje usługę po `RadioService` (try/catch jak inne).
- [ ] **Step 4: Run** → PASS; cały zestaw zielony; build Hosta bez ostrzeżeń.
- [ ] **Step 5: Commit** `feat: voice generation service with queue, session pause and resume`.

### Task 8: Ustawienia → Głos: silnik, głosy, dodawanie; chip na Start

**Files:** `src/PitChief.UI/Components/VoiceEngineSection.razor`, `VoiceList.razor`, `AddVoiceForm.razor`, `src/PitChief.UI/Components/VoiceSection.razor`, `src/PitChief.UI/Components/OwnSpotterCard.razor`, `src/PitChief.UI/Resources/Strings.resx` + `Strings.pl.resx`, `tests/PitChief.Tests/UI/UiTestContext.cs`; test `tests/PitChief.Tests/UI/VoiceLibraryUiTests.cs`

**Interfaces:**
- Consumes: `VoiceEngineInstaller` (6), `VoiceLibrary` (2), `VoiceGenService` (7), `RadioService.ActiveVoiceName` (3), `IFilePicker` (wzorzec `".wav;*.mp3"`).
- Produces (id elementów): `#engine-status`, `#engine-install` (otwiera potwierdzenie `#engine-consent` z tekstem rozmiaru i folderu; `#engine-consent-yes` uruchamia `InstallAsync`), `#engine-progress`, `#engine-uninstall`; lista `#voice-list` z wierszami `.voice-row[data-voice='<id>']` zawierającymi `input[type=radio]` (aktywny), `.voice-progress`, `.voice-pause`, `.voice-resume`, `.voice-generate-en`, `.voice-delete` (potwierdzenie `.voice-delete-yes`); formularz `#add-voice-name`, `#add-voice-file` (przycisk wyboru pliku; wybrana ścieżka w `#add-voice-file-name`), `#add-voice-consent` (checkbox), `#add-voice-submit` (aktywny tylko z nazwą, plikiem, zgodą i gotowym silnikiem), `#add-voice-error`. `VoiceSection` osadza trzy komponenty pod dotychczasowymi ustawieniami. Chip `#own-spotter-language` na karcie Start pokazuje nazwę aktywnego głosu i język.

Teksty (PL / EN, wybrane): „Silnik głosu” / „Voice engine”; „Nie zainstalowany” / „Not installed”; „Pobierz silnik” / „Download engine”; potwierdzenie: „Pobranie ok. 6 GB (PyTorch CUDA i model Chatterbox Multilingual z Hugging Face), na dysku ok. 8,5 GB w %LOCALAPPDATA%\PitChief\voicegen. Pobrać?” / „About 6 GB to download (PyTorch CUDA and the Chatterbox Multilingual model from Hugging Face), about 8.5 GB on disk in %LOCALAPPDATA%\PitChief\voicegen. Download?”; „Gotowy” / „Ready”; „Wymaga karty NVIDIA” / „Needs an NVIDIA graphics card”; „Głosy” / „Voices”; „Frazy do jazdy gotowe” / „Ready to drive”; „Wstrzymaj” / „Pause”; „Wznów” / „Resume”; „Generuj angielski” / „Generate English”; „Usuń” / „Delete”; „Dodaj głos” / „Add a voice”; „Nazwa” / „Name”; „Plik z próbką (WAV/MP3, 5–60 s)” / „Sample file (WAV/MP3, 5–60 s)”; „To mój głos albo mam zgodę osoby, której głos to jest” / „This is my voice or I have the consent of the person whose voice it is”; „Dodaj i generuj” / „Add and generate”; „Czeka na koniec sesji” / „Waiting for the session to end”.

- [ ] **Step 1: Write failing tests** — `Engine_missing_offers_download_with_size_and_consent`, `Installing_shows_progress`, `Ready_engine_enables_adding_voices`, `Add_voice_requires_name_file_and_consent`, `Adding_a_voice_queues_its_language` (przez `VoiceGenService.AddVoiceAsync`), `A_bad_sample_shows_the_error`, `Selecting_a_voice_makes_it_active`, `Voice_rows_show_progress_and_rules_ready`, `Deleting_asks_first`, `Start_card_shows_the_active_voice_name`, `Texts_in_english`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceLibraryUiTests` → FAIL.
- [ ] **Step 3: Implement**; `UiTestContext` rejestruje `VoiceLibrary` (katalog tymczasowy), instalator z fałszywym pobieraniem/runnerem, `VoiceGenService` z fałszywym silnikiem.
- [ ] **Step 4: Run** → PASS; cały zestaw zielony; sprawdzenie wizualne (bUnit markup + glass.css/app.css → podgląd w przeglądarce, PL i EN).
- [ ] **Step 5: Commit** `feat: voice engine and voice list in Settings`.

### Task 9: Prawdziwa instalacja, głos z próbki, test w grze

**Files:** `docs/superpowers/spikes/2026-11-10-smoke-s4a2.md`, `docs/HANDOFF.md`

- [ ] **Step 1:** Cały zestaw zielony; build Hosta bez ostrzeżeń.
- [ ] **Step 2: STOP — zgoda użytkownika** na restart PitChiefa i na pobranie silnika (~6 GB). Instalacja z Ustawień → Głos; zapis czasu kroków i rozmiaru w liście kontrolnej. Usunąć `%USERPROFILE%\.pkuseg` po spike'u (za zgodą).
- [ ] **Step 3:** Głos z próbki użytkownika (ścieżka od użytkownika): czas do „Frazy do jazdy gotowe”, odsłuch fraz reguł, wybór głosu jako aktywny.
- [ ] **Step 4:** W grze: spotter i inżynier nowym głosem; komunikat bez nagrań nowego głosu mówi Piper; generowanie stoi w sesji i wznawia się po niej.
- [ ] **Step 5:** HANDOFF: sekcja „S4a2 in short”, fakty z instalacji (czasy, rozmiary, problemy), otwarte punkty; commit `docs: S4a2 handoff`.
