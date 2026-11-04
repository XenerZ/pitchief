# PitChief S4a: własny spotter i inżynier z nagranych fraz — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** PitChief sam mówi w słuchawkach: spotter („lewa”, „prawa”, „trzy szeroko”, „czysto”) i inżynier (paliwo, odstępy, pozycja, czasy, flagi) — wyłącznie z gotowych nagrań (paczka głosu), bez syntezy na żywo; CrewChiefa można wyciszyć przełącznikiem.

**Architecture:** Czysta logika w `PitChief.Telemetry/Radio` (`MotionTracker`, `Spotter`, `Engineer`) daje `RadioCall` (typ w `PitChief.Core/Radio`). Nowy projekt `PitChief.Voice`: `PhrasePack` (manifest + gramatyka liczb PL/EN → lista klipów), `RadioQueue` (priorytety, przerwania, wygaśnięcie, czekanie na spokojną jazdę), `IAudioOutput` + `NAudioOutput`, `RadioService` (subskrybuje `IRaceStateStream` i `IFieldService`, gra kolejkę). Narzędzie `tools/PitChief.PhraseGen` generuje paczkę Piperem raz, u dewelopera; wynik `assets/voice/{pl,en}/` jest w repozytorium. Ustawienia: nowa sekcja „Głos” (`VoiceSection.razor`).

**Tech Stack:** .NET 10, WPF + Blazor (BlazorWebView), xUnit + bUnit. Nowy pakiet: **NAudio** (odtwarzanie) — tylko po zgodzie użytkownika. Piper (piper.exe + głos .onnx) — tylko w narzędziu, tylko po zgodzie.

**Spec:** `docs/superpowers/specs/2026-11-04-pitchief-s4-spotter-design.md` (ten plan = etap S4a, §8). Kontekst: `docs/HANDOFF.md`.

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Gałąź `feat/s4a-radio` od `master` (ae082b4 lub nowszy).
- **W czasie jazdy nic nie jest syntezowane**: S4a nie uruchamia Pipera ani żadnego procesu pomocniczego; gra tylko pliki z `assets/voice/<język>/`.
- Liczby ze spec: spotter — promień **15 m**; obok = wzdłuż < **4,5 m** i w bok **1–6 m**; koniec = > **5,5 m** przez **0,3 s**; „czysto” tylko po nakładaniu > **0,5 s**; „wciąż …” co **3 s**; cisza w alei, < **30 km/h**, przez **2 s** od początku sesji; doliczanie ruchu rywala najwyżej **0,3 s**; kierunek gracza z ruchu ≥ **1 m**. Inżynier — paliwo przy **5, 2, 1** okr. zapasu (raz na stint); odstępy co **2** okrążenia albo zmiana > **0,5 s**; pozycja po **3 s** spokoju; „spokojna jazda” = boczne < **0,3 g** przez **1 s**. Kolejka — spotter wygasa po **1 s**, zwykłe po **8 s**, pilne po **15 s**; **40 ms** ciszy między klipami komunikatu.
- Paczka: WAV mono 16 bit, częstotliwość z manifestu (Piper: 22 050 Hz); manifest `phrases.json`; lista źródłowa `assets/voice/phrases.<język>.txt` (`id<TAB>tekst`, UTF-8).
- Teksty UI PL + EN (resx); testy UI w kolekcji `"UI"`; testy nie grają dźwięku (fałszywy `IAudioOutput`), nie dotykają prawdziwych `Documents`, `%APPDATA%`, `%LOCALAPPDATA%`, rejestru, SimHuba, CrewChiefa ani gier.
- Pobrania (NuGet NAudio, Piper, głosy) **tylko za zgodą użytkownika**, z nazwą, źródłem i rozmiarem w pytaniu.
- `git add` z jawnymi ścieżkami; nigdy `spikes/` ani `.superpowers/`; commity kończą się `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; bez push. Zamknięcie/restart działającego PitChiefa tylko za zgodą (build do osobnego katalogu: `-p:OutDir=<temp>/hostbuild/`).
- **Po każdym zakończonym zadaniu zaktualizuj `docs/HANDOFF.md`** i zatwierdź go razem z zadaniem.

### Decyzje planu (wobec spec)

- „Wyjście z zakrętu” (§4.2) = **tylko boczne przyspieszenie z toru jazdy gracza** (< 0,3 g przez 1 s). Działa w każdej grze bez mapy toru; zakręty z `CornerDetector` nie są potrzebne. Koszt pomyłki: komunikat w długim, łagodnym łuku.
- Paliwo (§3.2 wymienia 1–30 okrążeń): S4a nagrywa tylko frazy, których używa inżynier (5, 2, 1). Więcej liczb — w S4b, jeśli rozmowa ich potrzebuje.
- Kary: SimHub w naszym modelu nie ma kar; S4a obsługuje **czarną flagę** zamiast „kary”. Reszta: zielona (start wyścigu, raz), żółta, niebieska, szachownica; ostatnie okrążenie liczone z `TotalLaps` (nie z białej flagi). Pozycja mówiona samą frazą `pos_<n>` („jesteś trzeci”).
- Przełącznik CrewChiefa (§4.5): CrewChief nadal uruchamia się z PitChiefem (jest heartbeatem i „spotterem” ze współdzieloną pamięcią do S4c), ale gdy „CrewChief mówi” jest wyłączony, `SpotterLaunchStep` ustawia w profilu `messages_volume` = 0 (fakt z HANDOFF: przy 0 CrewChief milczy) i zapamiętuje poprzednią wartość w `AppSettings.CrewChiefVolumeBeforeMute`; włączenie przywraca ją przy następnym starcie.
- Strona osi auta: świat gier jest lewoskrętny (Y w górę), więc prawa strona kierunku (hx, hz) to **(hz, −hx)**. Jedna stała `Spotter.SideSign = +1`; sprawdzenie w grze (Task 11) i ewentualna zmiana na −1 dla gry, w której wyjdzie odwrotnie (`Spotter.SideSignFor(game)`).

## Review Focus

1. **Rywal z danymi tylko co ~100 ms (AC powtarza tę samą pozycję w kolejnych pakietach)** — prędkość rywala liczona tylko ze zmian pozycji, doliczanie ≤ 0,3 s; bez migotania „lewa/czysto” na prostej przy równej jeździe obok; test w Task 4.
2. **Auto rywala w alei serwisowej obok toru / auto zatrzymane na poboczu** — rywal z `InPitLane` lub `SpeedMs` ≈ 0 przy graczu > 30 km/h nie wywołuje „lewa”, gdy gracz jedzie torem obok alei (np. prosta startowa); test w Task 4.
3. **Restart sesji / powrót z alei / teleport do boksu** — skok pozycji gracza > 50 m zeruje stan spottera i `MotionTracker` (bez „czysto” po teleporcie); test w Task 3/4.
4. **Brak pliku lub uszkodzony WAV w paczce** — komunikat pominięty, log raz na id, reszta działa; test w Task 2 i Task 8.
5. **Urządzenie audio znika w trakcie (odłączone słuchawki)** — `NAudioOutput` nie rzuca do `RadioService`; ponowna próba co 5 s; test na fałszywym wyjściu w Task 8.

---

## Struktura plików

**Nowe:**
- `src/PitChief.Core/Radio/RadioCall.cs`, `src/PitChief.Core/Radio/PhraseIds.cs`
- `src/PitChief.Telemetry/Radio/MotionTracker.cs`, `Spotter.cs`, `Engineer.cs`
- `src/PitChief.Voice/PitChief.Voice.csproj`, `PhrasePack.cs`, `NumberGrammar.cs`, `RadioQueue.cs`, `IAudioOutput.cs`, `NAudioOutput.cs`, `RadioService.cs`
- `tools/PitChief.PhraseGen/PitChief.PhraseGen.csproj`, `Program.cs`, `PhraseList.cs`
- `assets/voice/phrases.pl.txt`, `assets/voice/phrases.en.txt`, `assets/voice/pl/*`, `assets/voice/en/*`
- `src/PitChief.UI/Components/VoiceSection.razor`
- testy: `tests/PitChief.Tests/Radio/*`, `tests/PitChief.Tests/Voice/*`, `tests/PitChief.Tests/UI/VoiceSectionTests.cs`, `tests/PitChief.Tests/Fakes/FakeAudioOutput.cs`

**Zmieniane:** `PitChief.sln`, `src/PitChief.Core/AppSettings.cs`, `src/PitChief.Bridge/Spotter/SpotterLaunchStep.cs`, `src/PitChief.Host/CompositionRoot.cs`, `src/PitChief.Host/App.xaml.cs`, `src/PitChief.Host/PitChief.Host.csproj` (kopiowanie `assets/voice`), `src/PitChief.UI/Pages/SettingsPage.razor`, `src/PitChief.UI/Resources/Strings*.resx`, `tests/PitChief.Tests/PitChief.Tests.csproj`, `tests/PitChief.Tests/UI/UiTestContext.cs`.

---

### Task 1: Komunikat radiowy i identyfikatory fraz

**Files:** `src/PitChief.Core/Radio/RadioCall.cs`, `src/PitChief.Core/Radio/PhraseIds.cs`; test `tests/PitChief.Tests/Radio/RadioCallTests.cs`

**Interfaces:**
- Produces:
  - `enum RadioPriority { Normal = 0, Urgent = 1, Spotter = 2 }`
  - `abstract record RadioPart` z `sealed record Phrase(string Id)`, `sealed record Seconds(double Value)` (odstęp), `sealed record Ordinal(int Value)` (pozycja), `sealed record LapTime(double Seconds)` — części komunikatu w kolejności mówienia.
  - `sealed record RadioCall(IReadOnlyList<RadioPart> Parts, RadioPriority Priority, DateTimeOffset At)` z `string Key` (części złączone tekstowo, np. `"eng_gap_ahead|s:1.2|unit"`, bez `At` — do odrzucania duplikatów) i `DateTimeOffset ExpiresAt` (`At` + 1 s / 15 s / 8 s wg priorytetu).
  - `static class PhraseIds` — stałe: `SpotLeft = "spot_left"`, `SpotRight`, `SpotThreeWide`, `SpotStillLeft`, `SpotStillRight`, `SpotClear`, `SpotClearLeft`, `SpotClearRight`, `EngGreen`, `EngYellow`, `EngBlue`, `EngBlack`, `EngChequered`, `EngLastLap`, `EngBestLap`, `EngGapAhead`, `EngGapBehind`, `EngFuel5`, `EngFuel2`, `EngFuel1`, oraz `static IReadOnlyList<string> All` (refleksja po stałych).

- [ ] **Step 1: Write failing tests** — `Calls_with_the_same_parts_have_the_same_key` (dwa wywołania z różnym `At`, ten sam `Key`), `Gap_values_differ_in_the_key` (1.2 vs 1.3), `Expiry_follows_the_priority` (Spotter +1 s, Urgent +15 s, Normal +8 s), `All_lists_every_phrase_id` (zawiera `spot_left`, `eng_fuel_1`; bez duplikatów).
- [ ] **Step 2: Run** `dotnet test tests/PitChief.Tests --filter FullyQualifiedName~Radio.RadioCallTests` → FAIL (brak typów).
- [ ] **Step 3: Implement** typy z Interfaces w `PitChief.Core.Radio`.
- [ ] **Step 4: Run** ten sam filtr → PASS; potem cały `dotnet test tests/PitChief.Tests` → zielony.
- [ ] **Step 5: Commit** `feat: radio call and phrase ids` (pliki z Files + HANDOFF).

### Task 2: Projekt `PitChief.Voice`, paczka fraz i gramatyka liczb

**Files:** `src/PitChief.Voice/PitChief.Voice.csproj` (ref. `PitChief.Core`, `Microsoft.Extensions.Logging.Abstractions`; `InternalsVisibleTo PitChief.Tests`), `NumberGrammar.cs`, `PhrasePack.cs`; `PitChief.sln`; `tests/PitChief.Tests/PitChief.Tests.csproj` (ref. Voice); testy `tests/PitChief.Tests/Voice/NumberGrammarTests.cs`, `PhrasePackTests.cs`

**Interfaces:**
- Consumes: Task 1 (`RadioCall`, `RadioPart`).
- Produces:
  - `static class NumberGrammar { IReadOnlyList<string> Clips(RadioPart part, string language); }` — id klipów dla części liczbowej:
    - `Seconds`: wartość < 10 → zaokrąglona do 0,1 → `gap_<d>_<t>` (np. `gap_1_2`; 0,0 → `gap_0_1`) + `unit_s_few`; 10–60 → zaokrąglona do 1 → `num_<n>` + jednostka: PL — `unit_s_one` dla 1, `unit_s_few` dla końcówek 2–4 poza 12–14, inaczej `unit_s_many`; EN — `unit_s_one` dla 1, inaczej `unit_s_few`; > 60 → pusta lista.
    - `Ordinal`: 1–40 → `pos_<n>`; inaczej pusta.
    - `LapTime`: zaokrąglony do 0,1; minuty > 0 → `lt_m_<m>` (0–9); sekundy → `lt_s_<ss>` (dwie cyfry, `lt_s_05`); dziesiąte → `lt_t_<t>`; ≥ 10 min → pusta.
  - `sealed record PhraseClip(string Id, string Text, string File, int DurationMs)`
  - `sealed class PhrasePack { static PhrasePack Load(string folder, ILogger logger); static PhrasePack Empty; string Language; int SampleRate; bool IsComplete; IReadOnlyList<string> Missing; IReadOnlyList<PhraseClip>? Resolve(RadioCall call); }` — `Load` czyta `phrases.json` (`{ "version":1, "language":"pl", "voice":"…", "sampleRate":22050, "phrases":[{ "id","text","file","durationMs","hash" }] }`); plik z manifestu, którego brak → id w `Missing`. `Resolve` → null (i log **raz na id**), gdy jakiegokolwiek klipu brak; komunikat nigdy nie jest mówiony w połowie. Brak folderu/zepsuty JSON → `Empty` z logiem, bez wyjątku.
  - `static class PhraseCatalog { IEnumerable<string> RequiredIds(); }` — `PhraseIds.All` + wszystkie id z `NumberGrammar` (gap_0_1…gap_9_9, num_10…num_60, unit_s_*, pos_1…pos_40, lt_m_1…lt_m_9, lt_s_00…lt_s_59, lt_t_0…lt_t_9).

- [ ] **Step 1: Write failing tests**

```csharp
[Theory]
[InlineData(1.0, "pl", "gap_1_0,unit_s_few")]
[InlineData(0.04, "pl", "gap_0_1,unit_s_few")]
[InlineData(12.0, "pl", "num_12,unit_s_many")]
[InlineData(22.0, "pl", "num_22,unit_s_few")]
[InlineData(25.4, "pl", "num_25,unit_s_many")]
[InlineData(21.0, "pl", "num_21,unit_s_many")]
[InlineData(12.0, "en", "num_12,unit_s_few")]
[InlineData(75.0, "pl", "")]
public void Seconds_pick_the_right_clips(double value, string language, string expected)

[Fact] public void Lap_time_is_minutes_seconds_and_tenths()     // 83.44 → lt_m_1, lt_s_23, lt_t_4; 59.96 → lt_m_1, lt_s_00, lt_t_0; 45.0 → lt_s_45, lt_t_0
[Fact] public void Positions_beyond_forty_are_not_spoken()
[Fact] public void Resolve_expands_a_call_into_clips_in_order()  // paczka testowa w katalogu tymczasowym: eng_gap_ahead + Seconds(1.2) → [eng_gap_ahead, gap_1_2, unit_s_few]
[Fact] public void A_missing_file_skips_the_whole_call_and_logs_once()   // Review Focus 4: dwa Resolve → null, jeden wpis w LogSink
[Fact] public void A_missing_or_broken_manifest_gives_an_empty_pack()
```

- [ ] **Step 2: Run** `--filter FullyQualifiedName~Voice` → FAIL (brak projektu/typów).
- [ ] **Step 3: Implement** projekt i typy (pomocnik testowy: `TestSupport/VoicePackFolder.cs` tworzy w `Path.GetTempPath()` manifest + puste WAV z nagłówkiem 44 B).
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: voice project, phrase pack and number grammar`.

### Task 3: Listy fraz, `PhraseGen` i paczki głosu PL/EN

**Files:** `assets/voice/phrases.pl.txt`, `assets/voice/phrases.en.txt`, `tools/PitChief.PhraseGen/*` (konsola, ref. `PitChief.Voice`; w `PitChief.sln` w folderze `tools`); `assets/voice/pl/*`, `assets/voice/en/*`; `src/PitChief.Host/PitChief.Host.csproj` (`<None Include="..\..\assets\voice\**" LinkBase="voice" CopyToOutputDirectory="PreserveNewest" />`); test `tests/PitChief.Tests/Voice/PhraseListTests.cs`

**Interfaces:**
- Consumes: `PhraseCatalog.RequiredIds()` (Task 2).
- Produces: `static class PhraseList { IReadOnlyList<(string Id, string Text)> Read(string path); }` (w `PitChief.Voice`, używany przez narzędzie i testy); paczki w `assets/voice/<język>/` z `phrases.json`; w wyjściu Hosta: `voice/<język>/…`.

Teksty PL (wzór, pełna lista wg `RequiredIds`): `spot_left` „lewa”, `spot_right` „prawa”, `spot_three_wide` „trzy szeroko”, `spot_still_left` „wciąż lewa”, `spot_still_right` „wciąż prawa”, `spot_clear` „czysto”, `spot_clear_left` „czysto z lewej”, `spot_clear_right` „czysto z prawej”, `eng_green` „zielone, zielone, zielone”, `eng_yellow` „żółta flaga”, `eng_blue` „niebieska flaga, przepuść”, `eng_black` „czarna flaga”, `eng_chequered` „meta, dobra robota”, `eng_last_lap` „ostatnie okrążenie”, `eng_best_lap` „najlepsze okrążenie”, `eng_gap_ahead` „do auta przed tobą”, `eng_gap_behind` „auto za tobą”, `eng_fuel_5` „paliwa na pięć okrążeń”, `eng_fuel_2` „paliwa na dwa okrążenia”, `eng_fuel_1` „paliwa na jedno okrążenie, zjedź do boksu”, `gap_1_2` „jeden przecinek dwa”, `num_22` „dwadzieścia dwie”, `unit_s_one` „sekunda”, `unit_s_few` „sekundy”, `unit_s_many` „sekund”, `pos_3` „jesteś trzeci”, `lt_m_1` „jeden”, `lt_s_05` „zero pięć”, `lt_t_4` „i cztery”. EN analogicznie („left”, „car left”… „one point two”, „seconds”, „P three”).

- [ ] **Step 1: Write failing test** — `Every_required_phrase_is_in_both_lists` (dla `pl` i `en`: `RequiredIds() ⊆ ids z listy`, brak duplikatów, brak pustych tekstów). Test czytają z katalogu repozytorium (ścieżka od `AppContext.BaseDirectory` w górę do `PitChief.sln`).
- [ ] **Step 2: Run** `--filter FullyQualifiedName~PhraseListTests` → FAIL (brak list).
- [ ] **Step 3: Write** obie listy (wszystkie liczebniki rozpisane, odmiana: `num_n` w rodzaju żeńskim — „dwie”, „dwadzieścia dwie” — bo „sekundy”), `PhraseList.Read`, narzędzie: `PitChief.PhraseGen <język> <piper.exe> <głos.onnx> [--only id1,id2]` → dla każdej frazy uruchamia Pipera (`--model … --output_file …`, tekst na stdin), pomija frazy, których `hash` (SHA-256 z tekstu + nazwy głosu) się nie zmienił, mierzy długość z nagłówka WAV, zapisuje `phrases.json`. `--only` służy do próbek.
- [ ] **Step 4: Run** → `Every_required_phrase_is_in_both_lists` PASS.
- [ ] **Step 5: STOP — zgoda użytkownika.** Zapytaj o pobranie Pipera (wydanie Windows z `github.com/rhasspy/piper/releases`, ~20 MB) i 3 polskich głosów (`pl_PL-gosia-medium`, `pl_PL-darkman-medium`, `pl_PL-mc_speech-medium`, ~60 MB każdy, `huggingface.co/rhasspy/piper-voices`) oraz 1 angielskiego (`en_GB-alan-medium`), do katalogu w scratchpadzie (nie w repo). Bez zgody: zadanie kończy się na Step 4, paczki dołącza się później.
- [ ] **Step 6: Próbki** — `--only spot_left,spot_clear,eng_gap_ahead,gap_1_2,unit_s_few,eng_fuel_1` dla każdego głosu PL do `spikes/voice-samples/<głos>/`; wyślij użytkownikowi (SendUserFile), użytkownik wybiera głos (i angielski).
- [ ] **Step 7: Generuj** pełne paczki do `assets/voice/pl` i `assets/voice/en`; dopisz test `Every_pack_matches_its_list` (dla `pl` i `en`: manifest ma te same id co lista, każdy plik istnieje i ma ≥ 44 B) i uruchom `PhraseListTests` → PASS; sprawdź, że Host kopiuje `voice/` do wyjścia (`dotnet build src/PitChief.Host -p:OutDir=<temp>/hostbuild/` → `voice/pl/phrases.json` istnieje).
- [ ] **Step 8: Commit** `feat: phrase lists, phrase generator and voice packs` (listy, narzędzie, `assets/voice/**`, csproj, sln, test, HANDOFF z nazwą wybranego głosu).

### Task 4: Ruch gracza (`MotionTracker`)

**Files:** `src/PitChief.Telemetry/Radio/MotionTracker.cs`; test `tests/PitChief.Tests/Radio/MotionTrackerTests.cs`

**Interfaces:**
- Produces: `sealed class MotionTracker { void Reset(); MotionSample? Update(double x, double z, double speedMs, DateTimeOffset at); }`, `sealed record MotionSample(double HeadingX, double HeadingZ, double LateralG, bool Calm, bool Teleported)` — kierunek jednostkowy z ruchu ≥ 1 m (do tego czasu null), `LateralG` = |v²·κ|/9,81 z trzech ostatnich punktów odległych ≥ 1 m, `Calm` = `LateralG` < 0,3 przez ≥ 1 s, `Teleported` = skok > 50 m między próbkami (wtedy stan od nowa, wynik `Teleported = true`, kierunek null do następnego ruchu ≥ 1 m → wynik null).

- [ ] **Step 1: Write failing tests** — `Heading_follows_a_straight_run` (ruch +Z → (0,1)), `Lateral_g_on_a_circle` (R 100 m, 25 m/s → 0,64 g ±5 %), `Calm_after_one_second_straight` (0,9 s → false, 1,1 s → true), `A_jump_of_more_than_50_m_resets` (Review Focus 3).
- [ ] **Step 2: Run** `--filter FullyQualifiedName~MotionTrackerTests` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: player motion tracker for the radio`.

### Task 5: Spotter

**Files:** `src/PitChief.Telemetry/Radio/Spotter.cs`; testy `tests/PitChief.Tests/Radio/SpotterTests.cs`, `SpotterRecordingTests.cs`

**Interfaces:**
- Consumes: `MotionTracker`/`MotionSample` (Task 4), `RadioCall`, `PhraseIds` (Task 1), `RaceState` (`Player`, `Drivers`, `Info`, `Snapshot.PacketTime ?? Snapshot.ReceivedAt`).
- Produces: `sealed class Spotter { const double Radius = 15, Alongside = 4.5, SideMin = 1, SideMax = 6, ClearDistance = 5.5; static readonly TimeSpan ClearHold = 0.3 s, MinOverlap = 0.5 s, StillEvery = 3 s, SessionQuiet = 2 s, MaxExtrapolation = 0.3 s; const double MinSpeedKmh = 30; static int SideSignFor(string game) => +1; IReadOnlyList<RadioCall> Update(RaceState state); void Reset(); }`.

Zachowanie (wszystko z Global Constraints): rywal = `DriverState` z X/Z, nie gracz, nie `InPitLane`, nie `Retired`/`Finished`; jego prędkość = zmiana pozycji / czas między **różnymi** pozycjami (powtórzona pozycja nie zeruje prędkości); pozycja rywala doliczona o min(teraz − czas ostatniej zmiany, 0,3 s) × prędkość. Rywal z prędkością < 3 m/s, gdy gracz > 30 km/h — pomijany (Review Focus 2). Strona: rzut na (hz, −hx) × `SideSignFor`. Stan per strona: brak → zaczyna się nakładanie → `spot_left`/`spot_right` (gdy po drugiej stronie też — `spot_three_wide` zamiast); co 3 s `spot_still_*`; koniec (żaden rywal po tej stronie bliżej niż 5,5 m przez 0,3 s) → `spot_clear_left/right` (gdy obie strony kończą się w tej samej aktualizacji — `spot_clear`), tylko po nakładaniu > 0,5 s. Cisza: gracz w alei, < 30 km/h, < 2 s od pierwszej próbki sesji (nowa `Session` → `Reset`), `Teleported` → `Reset` bez komunikatów.

- [ ] **Step 1: Write failing tests** (scenki z `RaceState` budowanymi w pomocniku `RadioScenes`, zegar z `PacketTime`):

```csharp
[Fact] public void A_car_alongside_on_the_left_gives_left_then_clear()
[Fact] public void Cars_on_both_sides_give_three_wide()
[Fact] public void A_long_overlap_repeats_still_left_every_three_seconds()
[Fact] public void A_brief_touch_under_half_a_second_says_no_clear()
[Fact] public void An_overtake_from_behind_says_right_once()
[Fact] public void Silent_in_the_pit_lane_below_30_kmh_and_at_session_start()
[Fact] public void Repeated_leaderboard_positions_do_not_flicker_clear()          // Review Focus 1: rywal obok przy 50 m/s, pozycja zmienia się co 3. próbkę (próbki co 33 ms) → dokładnie jedno spot_left, zero spot_clear przez 5 s
[Fact] public void A_parked_car_or_a_car_in_the_pit_lane_beside_the_track_is_ignored()   // Review Focus 2
[Fact] public void A_teleport_resets_without_clear()                                // Review Focus 3
```

`SpotterRecordingTests`: `Lmu_field_recording_calls_only_with_a_car_close` — odtwórz `lmu-field.pcrec` przez `RaceStateBuilder` (jak w istniejących testach nagrań, `TestSupport/SimHubRecording.cs`), dla każdego `spot_left/right/three_wide` sprawdź, że w tej próbce jakiś rywal był ≤ 8 m od gracza; to samo dla `ac-field.pcrec`.

- [ ] **Step 2: Run** `--filter FullyQualifiedName~Spotter` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: own spotter from SimHub positions`.

### Task 6: Inżynier

**Files:** `src/PitChief.Telemetry/Radio/Engineer.cs`; test `tests/PitChief.Tests/Radio/EngineerTests.cs`

**Interfaces:**
- Consumes: Task 1; `RaceState` (`Fuel.LapsOfFuel`, `Player.CompletedLaps`, `Player.Position`, `Player.LastLapTime`, `Player.BestLapTime`, `Player.InPitLane`, `Info.Flag`, `Info.Kind`, `Info.TotalLaps`, `Session`), `StandingsView` (wiersze z `GapToPlayer`; auto przed = najmniejsze ujemne, za = najmniejsze dodatnie).
- Produces: `sealed class Engineer { IReadOnlyList<RadioCall> Update(RaceState state, StandingsView standings, DateTimeOffset now); void Reset(); }`.

Reguły: paliwo — przy przejściu `LapsOfFuel` poniżej 5 / 2 / 1 jedno `eng_fuel_5/2/1` (2 i 1 `Urgent`), każde raz na stint (stint kończy się, gdy `LapsOfFuel` wzrośnie o ≥ 1 — tankowanie); odstępy — po ukończeniu okrążenia, co 2 okrążenia albo gdy odstęp przed/za zmienił się o > 0,5 s od ostatnio podanego: `eng_gap_ahead` + `Seconds`, `eng_gap_behind` + `Seconds` (tylko w wyścigu; brak auta → nic); pozycja — zmiana utrzymana 3 s → `Ordinal(pos)` (tylko wyścig, nie przy pierwszej znanej pozycji); najlepsze okrążenie — nowy `BestLapTime` mniejszy od poprzedniego → `eng_best_lap` + `LapTime`; ostatnie okrążenie — wyścig na okrążenia, `CompletedLaps == TotalLaps − 1` → `eng_last_lap` raz; flagi — zmiana `Info.Flag`: `Green` w wyścigu (raz na sesję) → `eng_green` (`Urgent`), `Yellow` → `eng_yellow`, `Blue` → `eng_blue`, `Black` → `eng_black` (te trzy `Urgent`), `Chequered` → `eng_chequered`. Nowa sesja → `Reset`. W alei: tylko paliwo.

- [ ] **Step 1: Write failing tests** — `Fuel_warnings_once_per_stint_at_five_two_and_one`, `Refuelling_starts_a_new_stint`, `Gaps_every_second_lap_or_on_half_a_second_change`, `Position_change_waits_three_seconds`, `New_best_lap_says_its_time`, `Last_lap_of_a_lap_race_once`, `Green_once_and_flags_on_change`, `No_gaps_or_positions_outside_a_race`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~EngineerTests` → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: race engineer rules`.

### Task 7: Kolejka radiowa

**Files:** `src/PitChief.Voice/RadioQueue.cs`; test `tests/PitChief.Tests/Voice/RadioQueueTests.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `sealed class RadioQueue { void Enqueue(RadioCall call); RadioCall? Next(DateTimeOffset now, bool calm); bool ShouldInterrupt(RadioPriority playing); int Count; void Clear(); }` — `Next` zwraca najwyższy priorytet, w nim najstarszy; pomija i usuwa wygasłe; `Normal` tylko gdy `calm`; `Enqueue` odrzuca komunikat o `Key` już czekającym; `ShouldInterrupt` = czeka coś o priorytecie wyższym niż grany.

- [ ] **Step 1: Write failing tests** — `Higher_priority_first_then_oldest`, `Expired_calls_are_dropped`, `Normal_calls_wait_for_calm_driving`, `Urgent_calls_do_not_wait_for_calm`, `A_waiting_duplicate_is_ignored`, `A_waiting_spotter_call_interrupts_the_engineer`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: radio queue with priorities and expiry`.

### Task 8: Wyjście audio i `RadioService`

**Files:** `src/PitChief.Voice/IAudioOutput.cs`, `NAudioOutput.cs`, `RadioService.cs`; `src/PitChief.Core/AppSettings.cs`; `tests/PitChief.Tests/Fakes/FakeAudioOutput.cs`; test `tests/PitChief.Tests/Voice/RadioServiceTests.cs`

**Interfaces:**
- Consumes: Tasks 2, 4–7; `IRaceStateStream` (`Subscribe(onState, maxHz: 0)` — każdy stan), `IFieldService.Current`, `AppSettingsStore`, `TimeProvider`.
- Produces:
  - `AppSettings`: `bool OwnSpotter = true`, `bool OwnEngineer = true`, `bool CrewChiefVoice = false`, `string? AudioDevice` (null = domyślne), `double RadioVolume = 0.8`, `string? VoiceLanguage` (null = język UI), `double? CrewChiefVolumeBeforeMute` — dopisane do `Equals`/`GetHashCode`.
  - `interface IAudioOutput { IReadOnlyList<AudioDevice> Devices(); Task PlayAsync(string wavFile, string? deviceId, double volume, CancellationToken ct); }` (`sealed record AudioDevice(string Id, string Name)`); rzuca `AudioUnavailableException`, gdy urządzenia brak.
  - `NAudioOutput : IAudioOutput` — `WaveOutEvent` + `WaveFileReader`, urządzenie po nazwie (indeks z `WaveOutEvent.GetCapabilities`), brak → domyślne, brak domyślnego → `AudioUnavailableException`.
  - `sealed class RadioService : IAsyncDisposable { Task StartAsync(CancellationToken ct); Task TestAsync(CancellationToken ct); string PackStatus { get; } /* "ok" | "incomplete" | "missing" */ event Action? Changed; }` — w wątku tła: stan → `Spotter.Update` (gdy `OwnSpotter`) i `Engineer.Update` (gdy `OwnEngineer`, z `IFieldService.Current`) → `RadioQueue.Enqueue`; pętla odtwarzania: `Next(now, calm)` → `PhrasePack.Resolve` → klipy po kolei z 40 ms przerwy, przed każdym klipem `ShouldInterrupt` (przerwany komunikat nie wraca); `AudioUnavailableException` → log raz, ponowna próba po 5 s (komunikaty w tym czasie wygasają same); powtórka nagrania (`DeliveringReplay`) też mówi (to przydatne do testów w domu). `TestAsync` gra `spot_left`, pauza 0,5 s, `spot_clear`. Paczka wczytana z `<AppContext.BaseDirectory>/voice/<język>` przy starcie i przy zmianie języka.

- [ ] **Step 1: Write failing tests** (fałszywe: `FakeAudioOutput` zapisuje listę granych plików, może rzucać; `FakeRaceStateStream`; nowy `TestSupport/ManualTimeProvider.cs` z ustawianym `GetUtcNow` i `Advance`). Testy nie czekają na wątek tła: `RadioService` ma `internal void OnState(RaceState)` (to, co robi subskrypcja) i `internal Task StepAsync(CancellationToken)` (jeden obrót pętli odtwarzania: następny komunikat z kolejki, wszystkie jego klipy); pętla w tle tylko woła `StepAsync` co 20 ms.
  - `A_car_alongside_plays_left_from_the_pack`
  - `A_spotter_call_cuts_the_engineer_after_the_current_clip`
  - `Own_spotter_off_says_nothing_from_the_spotter`
  - `A_lost_audio_device_is_retried_not_thrown` (Review Focus 5)
  - `A_missing_pack_reports_missing_and_stays_silent` (Review Focus 4)
  - `Test_plays_left_then_clear`
- [ ] **Step 2: Run** `--filter FullyQualifiedName~RadioServiceTests` → FAIL.
- [ ] **Step 3: STOP — zgoda użytkownika** na pakiet NuGet **NAudio** (nuget.org, ~0,5 MB; wersja stabilna ≥ 2.2.1). Bez zgody: `NAudioOutput` nie powstaje, zadanie kończy się na reszcie (testy używają fałszywego wyjścia), Task 9 rejestruje `NullAudioOutput` z logiem.
- [ ] **Step 4: Implement**; **Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Commit** `feat: radio service plays recorded phrases`.

### Task 9: Wpięcie w aplikację i wyciszenie CrewChiefa

**Files:** `src/PitChief.Host/CompositionRoot.cs`, `src/PitChief.Host/App.xaml.cs`, `src/PitChief.Host/PitChief.Host.csproj` (ref. Voice), `src/PitChief.Bridge/Spotter/SpotterLaunchStep.cs`; `tests/PitChief.Tests/UI/UiTestContext.cs`; testy `tests/PitChief.Tests/Bridge/SpotterLaunchStepTests.cs` (dopisane)

**Interfaces:**
- Consumes: Task 8.
- Produces: `RadioService` jako singleton (zależności: `IRaceStateStream`, `IFieldService`, `AppSettingsStore`, `IAudioOutput`, `TimeProvider`, logger), startowany w `App.xaml.cs` po `IFieldService` w tym samym wzorze try/catch (błąd nie blokuje startu); `SpotterLaunchStep(ProfileStore, ControllerDataStore?, AppSettingsStore? settings = null)`: gdy `CrewChiefVoice == false` → nadpisuje `messages_volume` = 0 i zapisuje dotychczasową wartość (jeśli ≠ 0) w `CrewChiefVolumeBeforeMute`; gdy `true` i `CrewChiefVolumeBeforeMute` ma wartość → przywraca ją i czyści pole. `ManagedKeys` bez zmian (głośność nie jest „zarządzana” na stałe).

- [ ] **Step 1: Write failing tests** — `Crew_chief_voice_off_mutes_and_remembers_the_volume`, `Crew_chief_voice_on_restores_the_volume_once` (profil i ustawienia w katalogu tymczasowym). Kontener sprawdza `ValidateOnBuild` przy starcie Hosta — Step 4 uruchamia zbudowany Host tylko jeśli PitChief nie działa; inaczej sprawdzenie przy restarcie w Task 11.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS; cały zestaw zielony; `dotnet build src/PitChief.Host -p:OutDir=<temp>/hostbuild/` → 0 ostrzeżeń.
- [ ] **Step 5: Commit** `feat: wire the radio into the app; mute CrewChief when asked`.

### Task 10: Ustawienia — sekcja „Głos”

**Files:** `src/PitChief.UI/Components/VoiceSection.razor`, `src/PitChief.UI/Pages/SettingsPage.razor` (grupa `VoiceGroup` obok `PitChiefGroup`), `src/PitChief.UI/Resources/Strings.resx` + `Strings.pl.resx`; test `tests/PitChief.Tests/UI/VoiceSectionTests.cs`

**Interfaces:**
- Consumes: `AppSettingsStore`, `RadioService` (`PackStatus`, `TestAsync`, `Changed`), `IAudioOutput.Devices()`, `AppState.Supervisor` (czy CrewChief działa).
- Produces: elementy z id: `#voice-own-spotter`, `#voice-own-engineer`, `#voice-crewchief` (checkboxy), `#voice-device` (select: „Domyślne” + urządzenia), `#voice-volume` (range 0–100), `#voice-language` (Polski/English/„jak interfejs”), `#voice-test` (przycisk), `#voice-pack-status` (komunikat przy `incomplete`/`missing`), `#voice-both-warning` (gdy `OwnSpotter` i `CrewChiefVoice` naraz), `#voice-crewchief-note` („zmiana działa przy następnym starcie CrewChiefa”). Zapis natychmiastowy jak w `PitChiefSection` (bez szkicu).

Teksty (PL / EN): `SettingsGroup_voice` „Głos” / „Voice”; `VoiceOwnSpotter` „Własny spotter” / „Own spotter”; `VoiceOwnEngineer` „Inżynier” / „Engineer”; `VoiceCrewChief` „CrewChief mówi” / „CrewChief speaks”; `VoiceDevice` „Wyjście dźwięku” / „Audio output”; `VoiceDeviceDefault` „Domyślne” / „Default”; `VoiceVolume` „Głośność” / „Volume”; `VoiceLanguage` „Język głosu” / „Voice language”; `VoiceLanguageUi` „Jak interfejs” / „Same as the app”; `VoiceTest` „Test głosu” / „Test voice”; `VoicePackIncomplete` „Paczka głosu jest niekompletna — część komunikatów będzie pominięta.” / „The voice pack is incomplete — some calls will be skipped.”; `VoicePackMissing` „Brak paczki głosu — PitChief nie będzie mówić.” / „No voice pack — PitChief will not speak.”; `VoiceBothWarning` „Własny spotter i CrewChief będą mówić jednocześnie.” / „The own spotter and CrewChief will both speak.”; `VoiceCrewChiefNote` „Zmiana zadziała przy następnym starcie CrewChiefa.” / „Takes effect the next time CrewChief starts.”

- [ ] **Step 1: Write failing tests** — `Toggles_save_at_once`, `Both_spotters_on_shows_the_warning`, `Missing_pack_is_shown`, `Test_button_plays_left_and_clear` (fałszywe wyjście), `Device_list_has_default_first`, `Texts_in_english` (zmiana kultury).
- [ ] **Step 2: Run** `--filter FullyQualifiedName~VoiceSectionTests` → FAIL. **Step 3: Implement.** **Step 4: Run** → PASS; cały zestaw zielony.
- [ ] **Step 5: Sprawdzenie wizualne** jak w S3 (bUnit markup + glass.css/app.css → `pitchief-map-preview` → zrzut Edge), w PL i EN, wąskie i szerokie okno.
- [ ] **Step 6: Commit** `feat: voice settings section`.

### Task 11: Sprawdzenie w grze i przekazanie

**Files:** `docs/superpowers/spikes/2026-11-05-smoke-s4a.md` (lista kontrolna — w `spikes/`, więc **nie** commitowana; jej treść streszczona w HANDOFF), `docs/HANDOFF.md`

- [ ] **Step 1:** Cały zestaw testów zielony; build Hosta do osobnego katalogu bez ostrzeżeń.
- [ ] **Step 2:** Lista kontrolna dla użytkownika (AC, Monza junior, wyścig z AI): lewa/prawa po właściwej stronie (jeśli odwrotnie — `SideSignFor("AssettoCorsa") = -1`, test i commit), trzy szeroko, czysto bez spóźnienia > ~0,5 s, „wciąż …” w długim nakładaniu, cisza w alei, odstępy co 2 okrążenia, paliwo (krótki zbiornik), zielone na starcie, „CrewChief mówi” wył. → CrewChief milczy po następnym starcie, test głosu w Ustawieniach, wybór urządzenia. LMU — gdy użytkownik zechce.
- [ ] **Step 3:** Restart PitChiefa z nowym buildem **tylko za zgodą** użytkownika; użytkownik testuje; poprawki z testu jako osobne commity z testem (TDD).
- [ ] **Step 4:** HANDOFF: sekcja „S4a in short (what exists now)”, fakty z testu (strona osi w AC/LMU, opóźnienie spottera), otwarte punkty; commit `docs: S4a handoff`.

---

## Zmiana planu po decyzjach użytkownika (2026-11-04) — spec §9

Zastępuje Task 3 Step 5–8 i uzupełnia Tasks 1, 2, 6:

### Task 3b: Katalog fraz z CrewChiefa
- `PitChief.PhraseGen import <folder sounds/voice CrewChiefa>` → `assets/voice/phrases.en.txt` (wiersze `id<TAB>tekst`;
  powtórzone id = warianty; unikalne teksty z `subtitles.csv`, kategorie z spec §9) + nasze liczby (EN).
- `PhraseIds` przechodzą na id CrewChiefa: `spotter/car_left`, `spotter/car_right`, `spotter/in_the_middle`,
  `spotter/still_there` (zastępuje „wciąż lewa/prawa”), `spotter/clear`, `spotter/clear_left`, `spotter/clear_right`,
  `lap_counter/green_green_green`, `flags/yellow_flag`, `flags/blue_flag`, `flags/black_flag`,
  `lap_counter/finished_race`, `lap_counter/last_lap`, `lap_times/personal_best`, `timings/gap_in_front_is_now`,
  `timings/gap_behind_is_now`, `fuel/four_laps_fuel`, `fuel/two_laps_fuel`, `fuel/one_lap_fuel`; pozycje
  `position/p<n>` (1–40) zamiast `pos_<n>`.
- `PhraseList`: powtórzone id dozwolone (warianty); test: brak powtórzonej pary (id, tekst).
- `PhrasePack`: wiele klipów na id (pliki `<id z / → __>__<n>.wav`), `Resolve` losuje wariant (`Random` wstrzykiwany).
- Engineer: progi paliwa 4/2/1.

### Task 3c: Tłumaczenie PL
- `assets/voice/phrases.pl.txt` — każdy wiersz EN przetłumaczony (te same id, ta sama liczba wariantów), liczby PL
  bez zmian. Test: każde id EN ma tłumaczenie PL.

### Task 3d: Paczki w repozytorium
- `PitChief.PhraseGen <język> <piper> <głos> --rules` generuje tylko id z `PhraseCatalog.RequiredIds()` (wszystkie
  warianty) → `assets/voice/{pl,en}/`; głos PL `pl_PL-mc_speech-medium`, EN `en_GB-alan-medium`. Host kopiuje
  `voice/`. Test `Every_pack_matches_its_list` dla id reguł.
