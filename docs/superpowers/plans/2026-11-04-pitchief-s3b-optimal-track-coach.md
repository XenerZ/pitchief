# PitChief S3b: okrążenie optymalne, dane toru, linia AI i trener — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Na stronie Telemetria B może być też **okrążeniem optymalnym** (najszybsze mini-sektory wszystkich zapisanych okrążeń, z czasem, potencjałem i źródłem każdego mini-sektora) albo **linią AI** (mediana przejazdów rywali); mapa pokazuje **krawędzie toru** (AC z `fast_lane.ai`, inne gry z przejazdów) i przełączaną **linię AI**; nad wszystkim karta **trenera** z 3 największymi stratami i konkretną wskazówką.

**Architecture:** Nowa przestrzeń `PitChief.Telemetry.Track`: `AcTrackData` (czytnik `fast_lane.ai` i wyszukiwanie pliku toru), `AcFolder` (folder AC z ustawień albo z bibliotek Steam), `TrackModelBuilder` (korytarz toru i linia AI z przejazdów), `TrackDataService` (łączy plik gry, model z bazy i przejazdy). W `Comparison`: `OptimalLapBuilder`; `ReferenceCatalog` dostaje zakładki `Optimal` i `AiLine`. W `Analysis`: `Coach` (reguły podpowiedzi na `CompareView`-owych danych). Schemat bazy v4: tabela `track_models` (korytarz). UI: zakładki B, krawędzie i linia AI w `RacingLineMap`, nagłówek optymalnego i kolumna źródeł w tabeli mini-sektorów, karta trenera, folder AC w Ustawieniach → PitChief.

**Tech Stack:** .NET 10, Blazor (BlazorWebView), SQLite, xUnit + bUnit. Bez nowych pakietów (`Microsoft.Win32.Registry` jest w `net10.0-windows`).

**Spec:** `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md` — §4 (S3b), **§4.3a ustalenia z kroku 0** (obowiązują zamiast §4.2/§4.3 tam, gdzie się różnią), §5, §6, §7 pkt 2. Kontekst projektu: `docs/HANDOFF.md`. S3a: `docs/superpowers/plans/2026-11-03-pitchief-s3a-comparisons.md`.

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Gałąź `feat/s3b-optimal` od `feat/s3a-comparisons` (S3a jeszcze nie scalone; po scaleniu S3a — rebase na `master`).
- Siatka: `RecordedLap.PointCount` = 500 punktów, punkt `i` na dystansie `i * L / 500` (ostatni o krok przed linią), L = długość toru z okrążenia A (`TrackLengthOf`). Każdy wzorzec B to `ComparableLap` na tej siatce.
- Mini-sektory: `MiniSectors.Count` = **20**; okrążenie nadające się do optymalnego: `Valid`, pokrycie ≥ **0,85** (`TelemetryService.AnalysisCoverage`), nie `Partial`/`InLap`/`OutLap`; z tego samego toru i auta co A (`CarNames.Same`; gdy żaden rywal nie pasuje — tylko okrążenia gracza). Optymalne potrzebuje ≥ **2** okrążeń.
- `fast_lane.ai`: tylko wersja **7**, układ jak w spec §4.3a; krawędź „R” = punkt + n·extra[6], „L” = punkt − n·extra[5], n = `(-tz, tx)` znormalizowane, t = kierunek do następnego punktu. Prędkości z pliku **nie** są używane. Plik nieczytelny / inna wersja / za krótki → `null` + wpis w logu, nigdy wyjątek do UI.
- Folder AC: `AppSettings.AssettoCorsaFolder` jeśli zawiera `content/tracks`, inaczej biblioteki Steam (`HKCU\Software\Valve\Steam` → `SteamPath`, `steamapps/libraryfolders.vdf`, każdy `"path"`) → pierwszy `<lib>/steamapps/common/assettocorsa` z `content/tracks`. Gra AC = `game == "AssettoCorsa"`.
- `TrackId` → plik: dziel na `-` i `:`; kolejne podziały „tor / wariant” od najkrótszego toru: `content/tracks/<tor>/<wariant>/ai/fast_lane.ai`; bez wariantu `content/tracks/<TrackId>/ai/fast_lane.ai`.
- Korytarz z przejazdów: ≥ **3** okrążenia z mapą; linia odniesienia = mediana X i Z w każdym punkcie siatki; odchylenie boczne wzdłuż normalnej odniesienia; krawędzie = percentyl **1** i **99** odchyleń ± **0,5 m**. Linia AI z przejazdów: najszybsze nadające się okrążenie każdego rywala (auto jak A, reguła „Rywale”), ≥ **3** kierowców; w każdym punkcie mediana X, Z, czasu i prędkości; czas okrążenia = mediana czasów.
- Trener: straty A względem B ≥ **0,05 s** (zakręt: `CornerComparison.TimeLossSeconds`; mini-sektor: `DiffSeconds`), najwyżej **3**, największe najpierw, mini-sektor pomijany, gdy pokrywa się z wybranym zakrętem (wspólne > 50 % długości).
- Teksty PL + EN; testy UI w kolekcji `"UI"`; testy nie dotykają prawdziwych `Documents`, `%APPDATA%`, rejestru, SimHub ani instalacji gier (folder AC i rejestr przez wstrzyknięte funkcje, pliki w katalogu tymczasowym).
- `git add` z jawnymi ścieżkami; nigdy `spikes/` ani `.superpowers/`; commity kończą się `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; bez push.
- **Po każdym zakończonym zadaniu zaktualizuj `docs/HANDOFF.md`** (co się zmieniło, stan, następny krok) i zatwierdź go razem z zadaniem.

## Odstępstwa od specu (świadome, z kroku 0 — spec §4.3a)

- Czasowa „Linia AI” w AC też z przejazdów rywali: prędkości w `fast_lane.ai` dają 125 s zamiast ~62 s. Z pliku tylko geometria (krawędzie, linia AI na mapie).
- `track_models` bez kolumn linii AI (linia AI zależy od auta A, liczona przy porównaniu): `track_models(game, track, length_m, edges, laps_used, updated_at)`.
- Korytarz przeliczany leniwie: gdy przy porównaniu liczba okrążeń toru różni się od `laps_used` zapisanego modelu (zamiast „po każdej sesji” w `FieldService`). Skutek ten sam, bez pracy w pętli na żywo.
- Fixture `fast_lane.ai` syntetyczny (pliki gry nie trafiają do repozytorium).

## Review Focus

1. **Brak / uszkodzony `fast_lane.ai` albo folder AC nie znaleziony** — porównanie działa jak w S3a, krawędzie z przejazdów albo bez krawędzi z dopiskiem; test w Task 1 (null) i Task 5 (spadek do przejazdów).
2. **Optymalne z okrążeń z dziurami** (rywal z NaN w części siatki) — taki rywal nie jest kandydatem w mini-sektorze z dziurą, czas optymalny skończony, punkty monotoniczne w czasie; test w Task 4.
3. **Tor z jednym kierowcą / sesja tylko gracza** — „Linia AI” nieaktywna z podpowiedzią, „Optymalne” z samych okrążeń gracza; test w Task 6.
4. **Stara baza v3** — migracja do v4 z kopią `sessions.db.v3.bak`, dane nietknięte, nieudana → plik bez zmian; test w Task 3.
5. **B = optymalne / linia AI bez kanałów pedałów** — znaczniki z prędkości (`SpeedMarkers`), trener bez reguł zależnych od pedałów nie wywraca się; test w Task 8.

---

## Struktura plików

**Nowe:** `src/PitChief.Telemetry/Track/` — `TrackGeometry.cs`, `AcTrackData.cs`, `AcFolder.cs`, `TrackModelBuilder.cs`, `TrackGeometryCodec.cs`, `TrackDataService.cs`; `src/PitChief.Telemetry/Comparison/OptimalLapBuilder.cs`; `src/PitChief.Telemetry/Analysis/Coach.cs`; `src/PitChief.UI/Components/CoachCard.razor`; testy `tests/PitChief.Tests/Track/*`, `tests/PitChief.Tests/Comparison/OptimalLapBuilderTests.cs`, `tests/PitChief.Tests/Telemetry/CoachTests.cs`, `tests/PitChief.Tests/UI/CoachCardTests.cs`, pomocnik `tests/PitChief.Tests/TestSupport/FastLaneFile.cs`.

**Zmieniane:** `src/PitChief.Core/AppSettings.cs`, `src/PitChief.Telemetry/Comparison/ComparableLap.cs`, `ReferenceCatalog.cs`, `MiniSectors.cs` (`TimeAt` → `public`), `Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`, `src/PitChief.UI/Pages/TelemetryPage.razor`, `Components/RacingLineMap.razor`, `Components/PitChiefSection.razor`, `wwwroot/app.css`, `Resources/Strings*.resx`, `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`, `tests/PitChief.Tests/Fakes/FakeTelemetry.cs` (+ dwa sztuczne magazyny w `TelemetryServiceTests.cs`).

---

### Task 1: Czytnik `fast_lane.ai` i folder Assetto Corsa

**Files:** `src/PitChief.Telemetry/Track/TrackGeometry.cs`, `AcTrackData.cs`, `AcFolder.cs`, `src/PitChief.Core/AppSettings.cs`; `tests/PitChief.Tests/TestSupport/FastLaneFile.cs`; testy `tests/PitChief.Tests/Track/AcTrackDataTests.cs`, `AcFolderTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct TrackPoint(float Distance, float X, float Z)`; `readonly record struct EdgePoint(float X, float Z)`
  - `enum TrackGeometrySource { GameFile, Laps }`
  - `sealed record TrackGeometry(IReadOnlyList<TrackPoint> Line, IReadOnlyList<EdgePoint> Left, IReadOnlyList<EdgePoint> Right, double Length, TrackGeometrySource Source)` — `Line`, `Left`, `Right` tej samej długości.
  - `static class AcTrackData { const int SupportedVersion = 7; TrackGeometry? Read(string path, ILogger? logger = null); string? FindFastLane(string acFolder, string trackId); }`
  - `static class AcFolder { string? Find(string? configured, Func<string?> steamPath, Func<string, bool> directoryExists, Func<string, string?> readText); IReadOnlyList<string> LibraryPaths(string vdf); string? SteamPathFromRegistry(); }`
  - `AppSettings.AssettoCorsaFolder : string?` (w `Equals`/`GetHashCode`).
  - Test helper `FastLaneFile.Write(string path, IReadOnlyList<(float X, float Z, float Distance)> line, float sideR, float sideL, int version = 7)`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Reads_line_and_edges_of_a_version_7_file()          // okrąg 400 pkt, sideR 9, sideL 2 → Line.Count 400, Length ≈ ostatni Distance, odległość Right[i]–Line[i] ≈ 9 i Left ≈ 2, Right na stronie (-tz, tx)
[Fact] public void Other_version_or_truncated_file_gives_null()        // version 6 → null; plik ucięty w połowie extras → null; nie istnieje → null (bez wyjątku)
[Theory] [InlineData("ks_monza66-junior", "ks_monza66/junior")] [InlineData("magione", "magione")] [InlineData("ks_monza66:junior", "ks_monza66/junior")] [InlineData("a-b-c", "a-b/c")]
public void Track_id_maps_to_the_fast_lane_folder(string trackId, string folder)   // drzewo w katalogu tymczasowym; "magione" = content/tracks/magione/ai/fast_lane.ai
[Fact] public void Configured_folder_wins_when_it_has_tracks()
[Fact] public void Steam_libraries_are_searched_when_nothing_is_configured()  // vdf z dwiema bibliotekami, AC w drugiej → ta ścieżka
[Fact] public void Missing_ac_gives_null()                                    // brak SteamPath i brak ustawienia → null
```

- [ ] **Step 2: Run, expect FAIL** (`dotnet test tests/PitChief.Tests --filter "FullyQualifiedName~Track."` — brak typów). **Step 3: Implement** (`BinaryReader`, little-endian; `libraryfolders.vdf`: każda linia `"path"  "X"`, `\\` → `\`). **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: Assetto Corsa track file reader and AC folder lookup` (+ `docs/HANDOFF.md`)

---

### Task 2: Korytarz toru i linia AI z przejazdów

**Files:** `src/PitChief.Telemetry/Track/TrackModelBuilder.cs`, `src/PitChief.Telemetry/Comparison/ComparableLap.cs`; test `tests/PitChief.Tests/Track/TrackModelBuilderTests.cs`

**Interfaces:**
- Consumes: `ComparableLap`, `LapPoint`, `FieldRecorder`, `FieldLapResampler` (w teście LMU).
- Produces:
  - `ComparableSource` + `Optimal`, `AiLine`.
  - `static class TrackModelBuilder { const int MinLapsForEdges = 3; const int MinDriversForAi = 3; const double EdgeMarginMeters = 0.5; TrackGeometry? Corridor(IReadOnlyList<IReadOnlyList<LapPoint>> laps, double trackLength); ComparableLap? AiReference(IReadOnlyList<ComparableLap> rivalBests, double trackLength); }`
  - `Corridor`: `Source = Laps`, `Line` = mediana (dystans siatki), `Left`/`Right` jak w Global Constraints; punkt siatki z < 3 lapami z pozycją → NaN w krawędziach.
  - `AiReference`: `ComparableLap(Source: AiLine, SourceId: 0, SessionId: 0, DriverName: "AI", Car: car pierwszego, CarClass: null, Number: 0, LapTimeSeconds: mediana, Sectors: SectorTimes.Empty, Valid: true, Points)`; kanały pedałów NaN; jeden lap na kierowcę (`DriverName`).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Corridor_edges_enclose_the_driven_lines()           // 9 okręgów R±k·0,75 m (k = −4..4) → krawędzie ≈ R±(3 + 0,5) (±0,3 m), Line ≈ R
[Fact] public void Corridor_needs_three_laps_with_positions()           // 2 okrążenia → null; 3 bez X/Z → null
[Fact] public void Ai_reference_is_the_median_of_one_lap_per_driver()   // 3 kierowców (80, 82, 90 s) + drugi lap pierwszego (79 s) → LapTimeSeconds 82, Source AiLine, Points[i].Time monotoniczne
[Fact] public void Ai_reference_needs_three_drivers()                   // 2 kierowców → null
[Fact] public async Task Lmu_rivals_corridor_covers_the_field()         // lmu-field: pełne okrążenia rywali przez FieldRecorder + Resample → ≥ 98 % punktów wszystkich okrążeń między krawędziami (spec §6)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: track corridor and AI line learned from laps` (+ `docs/HANDOFF.md`)

---

### Task 3: Schemat v4 — `track_models`

**Files:** `src/PitChief.Telemetry/Track/TrackGeometryCodec.cs`, `Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`; fake w `tests/PitChief.Tests/Fakes/FakeTelemetry.cs` i dwa sztuczne magazyny w `TelemetryServiceTests.cs`; testy `tests/PitChief.Tests/Telemetry/SqliteTelemetryStoreTests.cs`, `tests/PitChief.Tests/Track/TrackGeometryCodecTests.cs`

**Interfaces:**
- Produces:
  - `sealed record TrackModel(double Length, TrackGeometry Corridor, int LapsUsed, DateTimeOffset UpdatedAt)`
  - `ITelemetryStore.GetTrackModelAsync(string game, string track, CancellationToken ct) : Task<TrackModel?>`; `SaveTrackModelAsync(string game, string track, TrackModel model, CancellationToken ct) : Task`
  - `static class TrackGeometryCodec { byte[] Encode(TrackGeometry g); TrackGeometry? Decode(ReadOnlySpan<byte> blob, double length, TrackGeometrySource source); }` — float32 LE: `int n`, n × (dist, x, z), n × (x, z) lewa, n × (x, z) prawa; zły rozmiar → null.
  - `SqliteTelemetryStore.SchemaVersion = 4`; tabela `track_models(game TEXT NOT NULL, track TEXT NOT NULL, length_m REAL NOT NULL, edges BLOB NOT NULL, laps_used INTEGER NOT NULL, updated_at INTEGER NOT NULL, PRIMARY KEY (game, track))` w `Schema` (CREATE IF NOT EXISTS — migracja v3 → v4 przez istniejące `Migrate`).
  - `FakeTelemetryStore.TrackModels : Dictionary<(string Game, string Track), TrackModel>`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Geometry_roundtrips_through_the_codec()              // NaN zachowane; za krótki blob → null
[Fact] public async Task Track_model_roundtrips_and_is_replaced()
[Fact] public async Task V3_database_migrates_to_v4_with_a_backup()     // baza v3 z okrążeniem → v4, plik .v3.bak, okrążenie i track_cars nietknięte   (Review Focus 4)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green** (istniejące testy migracji v1/v2 → teraz do v4).
- [ ] **Step 5: Commit** `feat: track models in the database (schema v4)` (+ `docs/HANDOFF.md`)

---

### Task 4: Okrążenie optymalne

**Files:** `src/PitChief.Telemetry/Comparison/OptimalLapBuilder.cs`, `MiniSectors.cs`; test `tests/PitChief.Tests/Comparison/OptimalLapBuilderTests.cs`

**Interfaces:**
- Consumes: `ComparableLap`, `MiniSectors.TimeAt` (→ `public`), `MiniSectors.Count`.
- Produces:
  - `sealed record OptimalSource(int Sector, string DriverName, int LapNumber, ComparableSource Source, double SectorSeconds)`
  - `sealed record OptimalLap(ComparableLap Lap, IReadOnlyList<OptimalSource> Sources)` — `Lap.Source = Optimal`, `DriverName` = "Optimal", `LapTimeSeconds` = suma `SectorSeconds`, `Sectors = SectorTimes.Empty`.
  - `static class OptimalLapBuilder { const int MinLaps = 2; OptimalLap? Build(IReadOnlyList<ComparableLap> laps, double trackLength); }` — tylko `Valid` i `Coverage ≥ 0.85`; w mini-sektorze kandydat tylko, gdy oba jego końce mają czas (`TimeAt` skończony); punkty siatki z mini-sektora k z najlepszego źródła, czas przesunięty: `t = start_k(opt) + (p.Time − TimeAt(src, start_k))`; mini-sektor bez kandydata → `null` (całe optymalne).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Optimal_time_is_the_sum_of_the_best_mini_sectors()   // 2 okrążenia, każde szybsze w co drugim mini-sektorze → czas = suma minimów, Sources na przemian
[Fact] public void Optimal_points_are_continuous_in_time()              // Points[i].Time niemalejące, Points[^1].Time < LapTimeSeconds
[Fact] public void Lap_with_a_hole_is_not_used_where_the_hole_is()      // rywal z NaN w mini-sektorze 7 i najszybszy wszędzie → sektor 7 od drugiego   (Review Focus 2)
[Fact] public void Fewer_than_two_suitable_laps_give_null()             // 1 ważne + 1 nieważne → null
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: optimal lap from the best mini-sectors` (+ `docs/HANDOFF.md`)

---

### Task 5: Dane toru dla porównania (`TrackDataService`)

**Files:** `src/PitChief.Telemetry/Track/TrackDataService.cs`; `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`; test `tests/PitChief.Tests/Track/TrackDataServiceTests.cs`

**Interfaces:**
- Consumes: `AcFolder`, `AcTrackData`, `TrackModelBuilder`, `ITelemetryStore` (`GetSessionsAsync`, `GetLapsAsync`, `GetPointsAsync`, `GetTrackFieldLapsAsync`, `GetFieldPathAsync`, `Get/SaveTrackModelAsync`), `FieldLapResampler`, `AppSettingsStore`.
- Produces:
  - `sealed record TrackData(TrackGeometry? Edges, IReadOnlyList<TrackPoint>? AiLine, bool EdgesNeedMoreLaps)` — `Edges`: plik gry (AC), inaczej korytarz; `AiLine`: linia z pliku gry (AC), inaczej `null` (mapa rysuje wtedy linię wzorca „Linia AI”, jeśli istnieje).
  - `interface ITrackDataService { Task<TrackData> GetAsync(StoredSession session, double trackLength, CancellationToken ct); }`
  - `sealed class TrackDataService(ITelemetryStore store, AppSettingsStore settings, Func<string?> steamPath, ILogger<TrackDataService> logger) : ITrackDataService` — plik AC czytany raz na ścieżkę (pamięć); korytarz: okrążenia toru (gracz: wszystkie sesje `game`+`track`, nie `Partial`, ≤ **10** sesji × **20** najszybszych; rywale: `GetTrackFieldLapsAsync`, ≤ **5** na kierowcę, ścieżki → `Resample`), przeliczany, gdy ich liczba ≠ `LapsUsed` albo długość różni się > 1 %; zapis przez `SaveTrackModelAsync`; błąd magazynu / pliku → log + `TrackData(null, null, false)`.
  - DI: `services.AddSingleton<ITrackDataService>(sp => new TrackDataService(..., AcFolder.SteamPathFromRegistry, ...))`; w `UiTestContext` fake `FakeTrackDataService` (właściwość `Data`).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Ac_session_takes_edges_and_ai_line_from_the_game_file()   // folder AC w katalogu tymczasowym (ustawienie), FastLaneFile → Edges.Source GameFile, AiLine != null
[Fact] public async Task Broken_game_file_falls_back_to_laps()                     // uszkodzony plik → Edges.Source Laps (3 okrążenia w fake) + wpis w logu   (Review Focus 1)
[Fact] public async Task Corridor_is_saved_and_reused_until_new_laps_arrive()      // 2. wywołanie bez nowych okrążeń: 0 odczytów ścieżek; nowe okrążenie → przeliczony, LapsUsed + 1
[Fact] public async Task Too_few_laps_say_edges_need_more_laps()                   // 2 okrążenia, gra LMU → Edges null, EdgesNeedMoreLaps true
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: track data for comparisons (game file or learned corridor)` (+ `docs/HANDOFF.md`)

---

### Task 6: Wzorce B „Optymalne” i „Linia AI”

**Files:** `src/PitChief.Telemetry/Comparison/ReferenceCatalog.cs`, `ComparableLap.cs`; test `tests/PitChief.Tests/Comparison/ReferenceCatalogTests.cs`

**Interfaces:**
- Consumes: `OptimalLapBuilder`, `TrackModelBuilder.AiReference`, istniejące `ListAsync`/`LoadAsync`.
- Produces:
  - `ReferenceTab` + `Optimal`, `AiLine`.
  - `ReferenceList` + `ReferenceOption? Optimal`, `ReferenceOption? AiLine` (ostatnie parametry rekordu, `Empty` z null). `Optimal` gdy kandydatów (Mine ważne + rywale tego samego auta, najlepsze ≤ **5** na kierowcę) ≥ 2; `AiLine` gdy ≥ 3 kierowców rywali tego samego auta. Czas w opcji: `NaN` do wczytania (UI pokazuje „—” do czasu porównania).
  - `ReferenceOption` + `IReadOnlyList<ReferenceOption> Parts { get; init; }` (kandydaci optymalnego / najlepsze okrążenia kierowców dla AI).
  - `ComparableLap` + `IReadOnlyList<OptimalSource>? SectorSources { get; init; }`.
  - `LoadAsync` dla `Optimal`: wczytuje `Parts` (istniejące gałęzie), `OptimalLapBuilder.Build`, zwraca `optimal.Lap with { SectorSources = optimal.Sources }`; dla `AiLine`: `Parts` → `TrackModelBuilder.AiReference`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Optimal_is_offered_with_two_suitable_laps_and_loads_their_best_sectors()  // 2 okrążenia gracza → Optimal != null; LoadAsync → Source Optimal, SectorSources.Count 20
[Fact] public async Task Ai_line_needs_three_rivals_of_the_same_car()                              // 2 rywali → AiLine null; 3 → LoadAsync Source AiLine   (Review Focus 3)
[Fact] public async Task Player_only_track_offers_optimal_but_no_ai_line()                         // tylko okrążenia gracza   (Review Focus 3)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: optimal and AI line references` (+ `docs/HANDOFF.md`)

---

### Task 7: UI — zakładki, krawędzie, linia AI, optymalne, folder AC

**Files:** `src/PitChief.UI/Pages/TelemetryPage.razor`, `Components/RacingLineMap.razor`, `Components/PitChiefSection.razor`, `wwwroot/app.css`, `Resources/Strings*.resx`; testy `tests/PitChief.Tests/UI/TelemetryRacingLineTests.cs`, `RacingLineMapTests.cs`, `SettingsExtrasTests.cs`

**Interfaces:**
- Consumes: `ITrackDataService`, `ReferenceList.Optimal/AiLine`, `ComparableLap.SectorSources`.
- Produces:
  - Zakładki `#ref-tab-optimal`, `#ref-tab-ai` (nieaktywne z podpowiedzią `RefTabOptimalEmpty` / `RefTabAiEmpty`).
  - `RacingLineMap` + `[Parameter] TrackGeometry? Edges`, `[Parameter] IReadOnlyList<TrackPoint>? AiLine`, `[Parameter] string? EdgesNote`: krawędzie `polyline.track-edge` (dwie) i wypełnienie toru między nimi zamiast `.track-ribbon`, gdy są; linia AI `polyline.line-ai` (przerywana) przełączana przyciskiem `#map-ai-toggle` (domyślnie wyłączona; bez linii AI przycisku brak); `EdgesNote` jako `p.hint#map-edges-note`. Gdy B to „Linia AI”, a pliku gry brak, `AiLine` = punkty B.
  - B = optymalne: nagłówek `#optimal-summary` „Optymalne 1:01,234 · potencjał −0,712 s” (względem najlepszego ważnego okrążenia gracza z `Mine`); tabela mini-sektorów z kolumną `.mini-sector-source` („Frison, okr. 3”).
  - Ustawienia → PitChief: wiersz `#pc-ac-folder` (ścieżka albo „wykryty automatycznie”/„nie znaleziono”, przycisk zmiany przez `IFolderPicker`; folder bez `content/tracks` → `#pc-ac-folder-error`).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Optimal_tab_shows_the_summary_and_mini_sector_sources()   // fake: 2 okrążenia gracza → klik #ref-tab-optimal → #optimal-summary, 20 × .mini-sector-source
[Fact] public void Ai_tab_is_disabled_without_three_rivals()
[Fact] public void Map_draws_track_edges_instead_of_the_ribbon()             // RacingLineMap z Edges → 2 × .track-edge, 0 × .track-ribbon
[Fact] public void Ai_line_is_toggled_from_the_map()                         // z AiLine: brak .line-ai; klik #map-ai-toggle → 1 × .line-ai
[Fact] public void Edges_note_is_shown_when_more_laps_are_needed()
[Fact] public void Ac_folder_setting_rejects_a_folder_without_tracks()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (dane toru pobierane w `CompareAsync` w tym samym `Task.Run`, błąd → bez krawędzi; `TrackGeometry` mapowana tą samą `TrackProjection`, projekcja liczona z A, B i krawędzi). **Step 4: Run, expect PASS; full suite green.** Wizualnie: podgląd mapy z prawdziwym okrążeniem (markup bUnit + `glass.css` + `app.css`, headless Edge) — krawędzie, linia AI, czytelność.
- [ ] **Step 5: Commit** `feat: optimal and AI line on the Telemetry page, track edges on the map` (+ `docs/HANDOFF.md`)

---

### Task 8: Trener

**Files:** `src/PitChief.Telemetry/Analysis/Coach.cs`, `src/PitChief.UI/Components/CoachCard.razor`, `Pages/TelemetryPage.razor`, `Resources/Strings*.resx`, `wwwroot/app.css`; testy `tests/PitChief.Tests/Telemetry/CoachTests.cs`, `tests/PitChief.Tests/UI/CoachCardTests.cs`

**Interfaces:**
- Consumes: `LapComparison` (`Corners`: `CornerComparison` z `TimeLossSeconds`, `BrakePointDiffMeters`, `ThrottlePointDiffMeters`, `ApexSpeedDiffKmh` — ujemne = A wolniej), `MiniSector`, `CornerMarkers` A/B, punkty A i B (X/Z).
- Produces:
  - `enum CoachRule { BrakeLater, CarryApexSpeed, ThrottleEarlier, DifferentLine, LostOnStraight }`
  - `sealed record CoachHint(int? CornerNumber, int? MiniSector, double LossSeconds, CoachRule Rule, double Amount, double FromMeters, double ToMeters)` — `Amount`: metry (hamowanie / gaz / linia) albo km/h (szczyt).
  - `static class Coach { const double MinLossSeconds = 0.05; const double LineGapMeters = 1.5; IReadOnlyList<CoachHint> Hints(LapComparison comparison, IReadOnlyList<MiniSector> sectors, IReadOnlyList<LapPoint> a, IReadOnlyList<LapPoint> b, IReadOnlyList<(CornerMarkers A, CornerMarkers? B)> markers); }` — reguła = największa z przyczyn zakrętu: hamowanie ≥ 8 m wcześniej → `BrakeLater`; `ApexSpeedDiffKmh` ≤ −3 → `CarryApexSpeed`; gaz ≥ 8 m później → `ThrottleEarlier`; inaczej największa odległość linii A–B na wejściu (od hamowania B do szczytu) ≥ `LineGapMeters` → `DifferentLine`; mini-sektor bez zakrętu → `LostOnStraight`.
  - `CoachCard` (`[Parameter] IReadOnlyList<CoachHint> Hints`, `OnPick : EventCallback<(double From, double To)>`), na górze porównania: `#coach-card .coach-hint` (tekst z `Coach*` w resx, np. „Z3: hamuj ~12 m później — B hamuje przy ▮ (−0,21 s)”); klik → zakres mapy/wykresów.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Brake_rule_wins_when_braking_earlier_costs_the_most()
[Fact] public void Losses_below_five_hundredths_are_not_hints()
[Fact] public void At_most_three_hints_largest_first()
[Fact] public void Mini_sector_covered_by_a_hinted_corner_is_not_repeated()
[Fact] public void Different_line_is_measured_between_the_lines()        // B 3 m szerzej na wejściu, pedały i szczyt równe → DifferentLine, Amount ≈ 3
[Fact] public void Optimal_b_without_pedals_gives_speed_based_hints()    // B z NaN pedałów → bez wyjątku, reguły z SpeedMarkers   (Review Focus 5)
[Fact] public void Clicking_a_hint_zooms_to_its_corner()                 // CoachCard → OnPick z (FromMeters, ToMeters)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: coach card with the three largest losses` (+ `docs/HANDOFF.md`)

---

### Task 9: Test w grze z użytkownikiem i raport

**Files:** `docs/superpowers/spikes/2026-11-xx-smoke-s3b.md`, `docs/HANDOFF.md`

- [ ] **Step 1:** Zbuduj, poproś o zgodę na zamknięcie i ponowne uruchomienie PitChief; AC Monza 66 junior: B = Optymalne (czas, potencjał, źródła), B = Linia AI, krawędzie z pliku, przełącznik linii AI, trener (3 wskazówki, klik → zoom), Ustawienia → folder AC. LMU, jeśli użytkownik zechce: krawędzie z przejazdów i dopisek przy < 3 okrążeniach.
- [ ] **Step 2:** Raport (tabela sprawdzeń, wyniki, znalezione problemy); poprawki znalezionych problemów TDD jak w S3a.
- [ ] **Step 3: Commit** `test: S3b smoke results` (+ `docs/HANDOFF.md`); pytanie o scalenie.

---

### Task 10: Mapa linii jazdy na górze, na całą szerokość (prośba użytkownika 2026-11-04; wykonywane jako pierwsze)

**Files:** `src/PitChief.UI/Pages/TelemetryPage.razor`, `wwwroot/app.css`; test `tests/PitChief.Tests/UI/TelemetryRacingLineTests.cs`

**Interfaces:**
- Produces: w widoku porównania `#racing-line-card` jest pierwszą kartą (przed `#lap-charts`), poza `.telemetry-grid`, z klasą `wide` (`grid-column: 1 / -1`, szerokość 100 %); mapa w tej karcie: `max-height: 78vh`. Pod nią wykresy, potem siatka z mini-sektorami i zakrętami (bez zmian).

- [ ] **Step 1: Write failing test**

```csharp
[Fact] public void Racing_line_card_is_first_and_spans_the_full_width()   // pierwsza .card po pasku wzorców = #racing-line-card, ma klasę wide, nie leży w .telemetry-grid
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.** Wizualnie: podgląd strony (headless Edge).
- [ ] **Step 5: Commit** `feat: racing line map on top at full width` (+ `docs/HANDOFF.md`)
