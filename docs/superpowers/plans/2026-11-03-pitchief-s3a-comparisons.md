# PitChief S3a: porównania — linia jazdy z rywalami, mini-sektory, porównanie sektorów — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Na stronie Telemetria okrążenie gracza (A) porównuje się z jego najlepszym, z najlepszym okrążeniem wybranego rywala albo z najszybszym zapisanym okrążeniem (B): mapa z dwiema liniami, znacznikami hamowania/minimum/gazu, pasem 20 mini-sektorów, zoomem i kursorem wspólnym z wykresami; tabela mini-sektorów i zakrętów z komentarzami; porównanie sektorów do 4 kierowców na żywo (Wyniki) i dla zapisanych sesji (Telemetria).

**Architecture:** Nowa przestrzeń `PitChief.Telemetry.Comparison`: `ComparableLap` (każde okrążenie na siatce 500 punktów `LapPoint`), `FieldLapResampler` (ścieżka rywala → siatka), `SpeedMarkers` (hamowanie/minimum/gaz z samej prędkości), `MiniSectors` (20 odcinków), `ReferenceCatalog` (wzorce B z bazy) i `SectorComparison` (tabela sektorów kierowców). `LapAnalyzer` dla par bez kanałów gazu/hamulca bierze znaczniki z prędkości. UI: nowy komponent `RacingLineMap` (SVG, zoom/przesuw przez `viewBox`), `LapComparisonPanel` wydzielony ze strony Telemetria, karta/zakładka `SectorComparisonTable`.

**Tech Stack:** .NET 10, Blazor (BlazorWebView), uPlot (`wwwroot/js/charts.js`), SQLite, xUnit + bUnit. Bez nowych pakietów.

**Spec:** `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md` (§2, §3, §5, §6, §7 pkt 1). Kontekst projektu: `docs/HANDOFF.md`. Decyzje S2: `docs/superpowers/spikes/2026-11-03-s2-decisions.md`.

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- A = zawsze okrążenie gracza. Wzorce B (S3a): **Moje** (dowolne okrążenie gracza, domyślnie najlepsze = „Rekord”), **Rywale** (najlepsze nadające się okrążenie każdego rywala z zapisanych sesji, rozwijane do każdego jego okrążenia), **Najszybsze** (najszybsze nadające się okrążenie kogokolwiek).
- Wzorce z tego samego toru (`game` + `track`) i auta co A; auto porównywane po nazwie znormalizowanej (`CarNames.Same`: małe litery, bez przedrostka `ks_`, `_` → spacja, pojedyncze spacje); gdy żaden rywal nie pasuje — wszyscy rywale toru, każdy z podpisem swojego auta.
- Okrążenie rywala nadaje się do porównania: nie `Partial`, czas znany, pokrycie siatki ≥ 0,85 (`TelemetryService.AnalysisCoverage`); bez współrzędnych — tylko wykresy i tabela, bez mapy.
- Siatka: `RecordedLap.PointCount` = 500 punktów; kanały rywala `Throttle`, `Brake`, `Gear`, `Steering` = NaN; dziura w ścieżce dłuższa niż 3 % toru → NaN w tym miejscu.
- `SpeedMarkers`: hamowanie = ostatnie maksimum prędkości przed szczytem, od którego spadek przekracza **5 km/h**; minimum = najniższa prędkość w zakręcie; gaz = pierwszy punkt po minimum, od którego prędkość rośnie trwale o **≥ 3 km/h**.
- Mini-sektory: **20** równych odcinków dystansu; suma różnic = różnica czasu okrążenia.
- Mapa: A pomarańczowa, B niebieska; znaczniki ▼ hamowanie, ● minimum, ▲ gaz; klik zakrętu/mini-sektora → zoom ±**150 m**; kółko = zoom wokół kursora; przeciąganie = przesuw; RESET; kursor wspólny z wykresami; zoom mapy → ten sam zakres dystansu na wykresach.
- Porównanie sektorów: do **4** kierowców, domyślnie gracz, najszybszy w sesji, auto przed i za graczem; najlepsze S1/S2/S3, teoretycznie najlepsze (suma najlepszych sektorów, tylko gdy wszystkie 3 znane), najlepsze okrążenie, **5** ostatnich okrążeń; różnica do gracza; kolory fiolet/zielony/żółty jak w Wynikach; na żywo ≤ 4×/s.
- Okrążenia `Partial`, `InLap`, `OutLap` nie liczą się do najlepszych.
- Teksty PL + EN; testy UI w kolekcji `"UI"`; testy nie dotykają prawdziwych `Documents`, `%APPDATA%`, SimHub, instalacji gier.
- `git add` z jawnymi ścieżkami; nigdy `spikes/` ani `.superpowers/`; gałąź `feat/s3a-comparisons` od `master`.
- **Po każdym zakończonym zadaniu zaktualizuj `docs/HANDOFF.md`** (co się zmieniło, stan, następny krok) i zatwierdź go razem z zadaniem.

## Odstępstwa od specu (świadome)

- Spec §2.2 „auto, gdy brak — klasa”: gracz nie ma zapisanej klasy auta (tylko rywale), a nazwy aut gracza i rywali
  mają różny format (AC: „Mazda MX5 Cup” vs `ks_mazda_mx5_cup`; LMU: nazwa malowania). Dlatego porównanie po nazwie
  znormalizowanej, a bez dopasowania — wszyscy rywale toru z podpisem auta.
- Spec §3.1 „SimHub < 30 Hz → dopisek”: dla zapisanych okrążeń częstotliwość z chwili nagrania nie jest znana; rywale
  zawsze mają ~10 próbek/s z leaderboardu. Zamiast tego dopisek przy B-rywalu („linia rywala z ~10 próbek/s —
  przybliżona”).
- Wykres prędkości A/B i wykres różnicy czasu już istnieją (`LapCharts`): S3a dokłada tylko synchronizację zakresu i
  kursora z mapą.

## Review Focus

1. **Ścieżka rywala z dziurami** (zastój leaderboardu AC, rywal na chwilę zniknął) — siatka ma NaN w dziurze, linia na mapie przerwana, delta i tabela działają; test w Task 1.
2. **Okrążenie B przechodzące przez linię mety** (próbki 0 m i pełna długość toru, LMU licznik przed linią) — siatka zaczyna się od 0 i kończy na długości toru, czas końcowy = czas okrążenia; test w Task 1.
3. **Dużo danych rywali** (50 kierowców × wiele sesji) — lista wzorców bez ścieżek, ścieżka czytana dopiero dla wybranego B; test w Task 4 (liczba odczytów ścieżek).
4. **Zmiana A lub B przy przybliżonej mapie** — zoom i kursor wracają do całego toru; test w Task 6.
5. **Kierowca bez sektorów** (AC przed pierwszym pełnym okrążeniem gracza, okrążenie bez sektorów z gry) — „—” w komórce, teoretycznie najlepsze tylko z trzech znanych sektorów, bez wyjątków; test w Task 7.

---

## Struktura plików

**Nowe:** `src/PitChief.Telemetry/Comparison/` — `ComparableLap.cs`, `FieldLapResampler.cs`, `CarNames.cs`, `SpeedMarkers.cs`, `MiniSectors.cs`, `ReferenceCatalog.cs`, `SectorComparison.cs`; `src/PitChief.UI/Components/RacingLineMap.razor`, `LapComparisonPanel.razor`, `SectorComparisonTable.razor`; testy `tests/PitChief.Tests/Comparison/*`, `tests/PitChief.Tests/UI/RacingLineMapTests.cs`, `LapComparisonPanelTests.cs`, `SectorComparisonTableTests.cs`.

**Zmieniane:** `src/PitChief.Telemetry/Analysis/LapAnalyzer.cs`, `Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`, `src/PitChief.UI/Pages/TelemetryPage.razor`, `Pages/Standings.razor`, `wwwroot/js/charts.js`, `Components/LapCharts.razor`, `wwwroot/app.css`, `Resources/Strings*.resx`, `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`, `tests/PitChief.Tests/Fakes/FakeTelemetry.cs`.

---

### Task 1: `ComparableLap` i przeliczanie okrążenia rywala na siatkę

**Files:** `src/PitChief.Telemetry/Comparison/ComparableLap.cs`, `FieldLapResampler.cs`; test `tests/PitChief.Tests/Comparison/FieldLapResamplerTests.cs`

**Interfaces:**
- Produces:
  - `enum ComparableSource { PlayerLap, FieldLap }` (S3b dopisze `Optimal`, `AiLine`)
  - `sealed record ComparableLap(ComparableSource Source, long SourceId, long SessionId, string DriverName, string Car, string? CarClass, int Number, double LapTimeSeconds, SectorTimes Sectors, bool Valid, IReadOnlyList<LapPoint> Points)` z `bool HasMap` (≥ 2 punkty z X i Z) i `double Coverage` (udział punktów z czasem)
  - `static class FieldLapResampler { IReadOnlyList<LapPoint> Resample(IReadOnlyList<FieldSample> path, double lapTimeSeconds, double trackLength); }` — siatka `RecordedLap.PointCount` punktów `i * trackLength / (PointCount - 1)`; czas, prędkość (m/s → km/h), X, Z liniowo po dystansie; początek 0 m z czasem 0, koniec na długości toru z czasem okrążenia; próbki z NaN dystansu/czasu pomijane; dziura > 3 % toru → NaN.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Constant_speed_path_maps_onto_the_grid()            // 3000 m, 50 m/s co 10 m → Points[250].Time ≈ 30, SpeedKmh ≈ 180, Throttle NaN, 500 punktów
[Fact] public void Grid_starts_at_zero_and_ends_at_the_lap_time()     // ścieżka od 5 m do 2995 m → Points[0].Time == 0, Points[^1].Time == lapTime   (Review Focus 2)
[Fact] public void Hole_longer_than_three_percent_becomes_nan()       // brak próbek 1000–1200 m (6,7 %) → Time/X NaN w środku dziury, wokół liczby   (Review Focus 1)
[Fact] public async Task Ac_and_lmu_rival_laps_resample_to_their_lap_time()  // FieldRecorder na ac-field i lmu-field → każde pełne okrążenie: |Points[^1].Time − LapTimeSeconds| ≤ 0.05, Coverage ≥ 0.85
```

- [ ] **Step 2: Run, expect FAIL** (`dotnet test tests/PitChief.Tests --filter FieldLapResamplerTests` — brak typów). **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: comparable laps and rival lap resampling` (+ `docs/HANDOFF.md`)

---

### Task 2: Okrążenia rywali z toru w magazynie i dopasowanie aut

**Files:** `src/PitChief.Telemetry/Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`, `src/PitChief.Telemetry/Comparison/CarNames.cs`; fake w `tests/PitChief.Tests/Fakes/FakeTelemetry.cs` (i dwa sztuczne magazyny w `TelemetryServiceTests.cs`); testy `tests/PitChief.Tests/Telemetry/SqliteTelemetryStoreTests.cs`, `tests/PitChief.Tests/Comparison/CarNamesTests.cs`

**Interfaces:**
- Produces:
  - `sealed record TrackFieldLap(StoredDriver Driver, StoredFieldLap Lap, DateTimeOffset SessionStartedAt)`
  - `ITelemetryStore.GetTrackFieldLapsAsync(string game, string track, CancellationToken ct) : Task<IReadOnlyList<TrackFieldLap>>` — okrążenia rywali z czasem, bez `Partial`, ze wszystkich sesji toru, najszybsze najpierw, najwyżej **500**; bez ścieżek (te przez `GetFieldPathAsync`).
  - `static class CarNames { string Normalize(string? car); bool Same(string? a, string? b); }`

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Track_field_laps_come_from_every_session_of_the_track_fastest_first()   // 2 sesje Monza + 1 Spa; Partial i bez czasu pominięte
[Fact] public async Task Track_field_laps_are_capped()                                         // 520 okrążeń → 500
[Theory] [InlineData("ks_mazda_mx5_cup", "Mazda MX5 Cup", true)] [InlineData("Team WRT 2026", "Team WRT 2026", true)] [InlineData("ks_bmw_m3_e30", "Mazda MX5 Cup", false)] [InlineData(null, "Mazda MX5 Cup", false)]
public void Car_names_are_compared_normalised(string? a, string b, bool same)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (jedno zapytanie JOIN `field_laps`–`drivers`–`sessions`, `flags & 4 = 0`, `time_ms IS NOT NULL`, `ORDER BY time_ms, id LIMIT 500`). **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: rival laps of a track from the store` (+ `docs/HANDOFF.md`)

---

### Task 3: Znaczniki z prędkości i komentarze zakrętów dla rywali

**Files:** `src/PitChief.Telemetry/Comparison/SpeedMarkers.cs`, `src/PitChief.Telemetry/Analysis/LapAnalyzer.cs`; testy `tests/PitChief.Tests/Comparison/SpeedMarkersTests.cs`, `tests/PitChief.Tests/Telemetry/LapAnalyzerTests.cs`

**Interfaces:**
- Consumes: `Corner`, `CornerDetector.Wrap`.
- Produces:
  - `readonly record struct CornerMarkers(int? BrakeIndex, int ApexIndex, int? ThrottleIndex)` (indeksy siatki; `ApexIndex` = punkt najniższej prędkości w zakręcie)
  - `static class SpeedMarkers { CornerMarkers Find(IReadOnlyList<LapPoint> lap, Corner corner); }` — progi z Global Constraints.
  - `LapAnalyzer.Compare` bez zmiany podpisu: gdy A albo B nie ma kanału hamulca/gazu (wszystkie NaN), `BrakePointDiffMeters` i `ThrottlePointDiffMeters` liczone z `SpeedMarkers` obu okrążeń (te same progi komentarzy: `BrakeEarlierMeters` 8, `ThrottleLaterMeters` 8, `ApexSlowerKmh` 3).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Braking_minimum_and_throttle_are_found_from_speed()   // syntetycznie: 200 km/h do 1000 m, hamowanie do 80 km/h w 1100 m, przyspieszanie od 1130 m → indeksy ≈ 1000/1100/1130 m (±1 punkt siatki)
[Fact] public void Small_ripples_are_not_braking()                        // wahania ±3 km/h → brak BrakeIndex przed realnym hamowaniem
[Fact] public void Rival_comparison_comments_come_from_speed_markers()   // A gracz (z kanałami), B rywal (NaN) hamujący 15 m później → komentarz BrakesEarlier ≈ 15 m
[Fact] public async Task Player_and_rival_of_the_same_recording_give_close_markers() // ac-field: okrążenie rywala i gracza → |hamowanie A − B| < 40 m na każdym zakręcie
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green** (istniejące testy `LapAnalyzerTests` gracz–gracz bez zmian).
- [ ] **Step 5: Commit** `feat: braking, apex and throttle points from speed` (+ `docs/HANDOFF.md`)

---

### Task 4: Mini-sektory i katalog wzorców B

**Files:** `src/PitChief.Telemetry/Comparison/MiniSectors.cs`, `ReferenceCatalog.cs`; `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`; testy `tests/PitChief.Tests/Comparison/MiniSectorsTests.cs`, `ReferenceCatalogTests.cs`

**Interfaces:**
- Consumes: `ComparableLap`, `FieldLapResampler` (Task 1), `GetTrackFieldLapsAsync`, `CarNames` (Task 2), `ITelemetryStore` (`GetSessionsAsync`, `GetLapsAsync`, `GetPointsAsync`, `GetRecordAsync`, `GetFieldPathAsync`).
- Produces:
  - `sealed record MiniSector(int Index, double StartMeters, double EndMeters, double TimeA, double TimeB, double DiffSeconds, double? MinSpeedA, double? MinSpeedB)`
  - `static class MiniSectors { const int Count = 20; IReadOnlyList<MiniSector> Compare(IReadOnlyList<LapPoint> a, IReadOnlyList<LapPoint> b, double trackLength); }`
  - `enum ReferenceTab { Mine, Rivals, Fastest }`
  - `sealed record ReferenceOption(ReferenceTab Tab, ComparableSource Source, long SourceId, string DriverName, string Car, int Number, double LapTimeSeconds, bool SameCar, bool HasPath)`
  - `sealed record ReferenceList(IReadOnlyList<ReferenceOption> Mine, IReadOnlyList<ReferenceOption> RivalBests, IReadOnlyDictionary<string, IReadOnlyList<ReferenceOption>> RivalLaps, ReferenceOption? Fastest)` (klucz `RivalLaps` = `StoredDriver.Key`)
  - `interface IReferenceCatalog { Task<ReferenceList> ListAsync(StoredLap a, StoredSession session, CancellationToken ct); Task<ComparableLap?> LoadAsync(ReferenceOption option, double trackLength, CancellationToken ct); }`, `sealed class ReferenceCatalog(ITelemetryStore store) : IReferenceCatalog` — „Moje” jak dziś na stronie (najlepsze sesji, rekord, okrążenia sesji, najszybsze z 10 ostatnich innych sesji toru/auta); rywale: najlepsze nadające się okrążenie każdego kierowca (po `Driver.Name`), auto pasujące wg `CarNames.Same(driver.Car, session.Car)`, a gdy żaden nie pasuje — wszyscy z `SameCar = false`; „Najszybsze” = najszybsze z (rekord gracza, najlepsze rywali pasujących aut); ścieżka czytana tylko w `LoadAsync`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Mini_sector_differences_add_up_to_the_lap_difference()   // A 61,0 s, B 60,5 s (różne profile) → Σ DiffSeconds == 0.5 ±0.001; 20 odcinków po trackLength/20
[Fact] public void Mini_sector_with_nan_points_has_no_minimum_speed()
[Fact] public async Task Rival_bests_are_one_per_driver_of_the_same_car()       // SQLite w katalogu tymczasowym: 3 rywali (2 Mazda, 1 BMW), po kilka okrążeń
[Fact] public async Task Without_a_matching_car_every_rival_is_offered()        // wszyscy BMW → RivalBests z SameCar = false
[Fact] public async Task Fastest_is_the_quickest_of_player_and_rivals()
[Fact] public async Task Listing_reads_no_paths_and_loading_reads_one()         // licznik odczytów GetFieldPathAsync: ListAsync → 0, LoadAsync → 1   (Review Focus 3)
[Fact] public async Task Partial_and_unknown_time_rival_laps_are_never_offered()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement; zarejestruj `IReferenceCatalog` w kompozycji (singleton) i w `UiTestContext`.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: mini-sectors and the reference catalog` (+ `docs/HANDOFF.md`)

---

### Task 5: Komponent `RacingLineMap`

**Files:** `src/PitChief.UI/Components/RacingLineMap.razor`, `wwwroot/app.css`, `Resources/Strings*.resx`; test `tests/PitChief.Tests/UI/RacingLineMapTests.cs`

**Interfaces:**
- Consumes: `LapPoint`, `Corner`, `CornerMarkers` (Task 3), `MiniSector` (Task 4).
- Produces: komponent z parametrami `IReadOnlyList<LapPoint> A`, `IReadOnlyList<LapPoint>? B`, `IReadOnlyList<Corner> Corners`, `IReadOnlyList<(CornerMarkers A, CornerMarkers? B)> Markers` (w kolejności `Corners`), `IReadOnlyList<MiniSector> MiniSectors`, `double? CursorDistance`, `(double From, double To)? Range` (zakres dystansu do pokazania; null = cały tor), `EventCallback<double> OnCursor` (dystans punktu A najbliższego wskaźnikowi), `EventCallback<(double From, double To)?> OnRangeChanged` (zoom/RESET). SVG: linie A (`.line-a`) i B (`.line-b`) przerwane na NaN, pas mini-sektorów (`.mini-sector` z `data-index`, kolor z `DiffSeconds`), znaczniki (`.marker.brake|apex|throttle` + `.a|.b`), numery zakrętów (`.corner-mark`), kropki kursora A/B, przycisk `.map-reset`. Zoom przez `viewBox`: klik zakrętu/mini-sektora → zakres ±150 m wokół jego środka, kółko → 0,8×/1,25× wokół wskaźnika (`@onwheel:preventDefault`), przeciąganie (`pointerdown/move/up`) → przesuw, RESET → cały tor. Zmiana `A` lub `B` → zakres i kursor czyszczone.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Draws_two_lines_markers_and_twenty_mini_sectors()
[Fact] public void Line_breaks_where_points_have_no_position()               // NaN w środku B → dwa odcinki .line-b
[Fact] public void Clicking_a_corner_zooms_to_150_m_around_it()              // OnRangeChanged z (apex−150, apex+150); viewBox mniejszy niż całość
[Fact] public void Reset_shows_the_whole_track_again()
[Fact] public void Hovering_reports_the_distance_of_the_nearest_point()
[Fact] public void New_laps_clear_zoom_and_cursor()                          // (Review Focus 4)
[Fact] public void Without_positions_shows_a_message_instead_of_the_map()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (rzut współrzędnych jak w `TrackMap.Layout` — wydziel wspólne `TrackProjection` do `Components/TrackProjection.cs`, `TrackMap` używa go bez zmiany zachowania). **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: racing line map with markers, mini-sectors and zoom` (+ `docs/HANDOFF.md`)

---

### Task 6: Linia jazdy na stronie Telemetria

**Files:** `src/PitChief.UI/Components/LapComparisonPanel.razor` (nowy, logika porównania przeniesiona ze strony), `Pages/TelemetryPage.razor`, `Components/LapCharts.razor`, `wwwroot/js/charts.js`, `wwwroot/app.css`, `Resources/Strings*.resx`; testy `tests/PitChief.Tests/UI/LapComparisonPanelTests.cs`, istniejące `TelemetryPageTests.cs`

**Interfaces:**
- Consumes: `IReferenceCatalog` (Task 4), `ILapAnalyzer`, `SpeedMarkers` (Task 3), `MiniSectors` (Task 4), `RacingLineMap` (Task 5), `LapCharts`.
- Produces:
  - `LapComparisonPanel` (parametry `StoredLap LapA`, `StoredSession Session`): pasek B z zakładkami `#ref-tab-mine`, `#ref-tab-rivals`, `#ref-tab-fastest` (nieaktywne z podpowiedzią przy braku okrążeń; rywale: lista kierowców z czasem, autem i różnicą do A, rozwijana do jego okrążeń), mapa `RacingLineMap`, wykresy `LapCharts`, tabela `#mini-sector-table` (wiersz = mini-sektor: czas A, czas B, różnica, min. prędkość A/B) i `#corner-table` (jak dziś, z komentarzami z Task 3); klik wiersza → zoom; dopisek `#rival-line-note` „linia rywala z ~10 próbek/s — przybliżona”, gdy B to rywal.
  - `charts.js`: `setRange(elementId, from, to)` (null = cały zakres) i zgłaszanie kursora do .NET: `render(..., dotnetRef)` → `dotnetRef.invokeMethodAsync('OnChartCursor', distance)` najwyżej co 50 ms. `LapCharts` dostaje `(double From, double To)? Range` i `EventCallback<double> OnCursor`.
  - Strona Telemetria: lista sesji i okrążeń jak dziś; pod nią `LapComparisonPanel`; przyciski „użyj jako odniesienia na żywo” bez zmian dla B = okrążenie gracza.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Mine_tab_defaults_to_the_record()
[Fact] public void Rivals_tab_lists_each_driver_with_time_car_and_gap()
[Fact] public void Picking_a_rival_shows_both_lines_and_the_rival_note()
[Fact] public void Fastest_tab_picks_the_quickest_lap()
[Fact] public void Tabs_without_laps_are_disabled_with_a_hint()
[Fact] public void Mini_sector_row_click_zooms_map_and_charts()          // JSInterop: pitchiefCharts.setRange wywołane z (start, end) odcinka
[Fact] public void Chart_cursor_moves_the_map_dots()                     // OnChartCursor(1200) → kropki A/B przy 1200 m
[Fact] public void Changing_b_resets_the_zoom()                          // (Review Focus 4)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (istniejące testy `TelemetryPageTests` mają przejść po dostosowaniu selektorów — każda zmiana oczekiwań jako ruling w ledgerze). **Step 4: Run, expect PASS; full suite green; Host build 0 ostrzeżeń.**
- [ ] **Step 5: Commit** `feat: racing line comparison with rivals on the Telemetry page` (+ `docs/HANDOFF.md`)

---

### Task 7: Porównanie sektorów — na żywo i zapisane

**Files:** `src/PitChief.Telemetry/Comparison/SectorComparison.cs`, `src/PitChief.UI/Components/SectorComparisonTable.razor`, `Pages/Standings.razor`, `Components/LapComparisonPanel.razor` (karta dla zapisanej sesji), `wwwroot/app.css`, `Resources/Strings*.resx`; testy `tests/PitChief.Tests/Comparison/SectorComparisonTests.cs`, `tests/PitChief.Tests/UI/SectorComparisonTableTests.cs`, `StandingsPageTests.cs`

**Interfaces:**
- Consumes: `StandingsView`/`StandingsRow`/`SectorShade` (S2), `StoredLap.Sectors`, `GetDriversAsync`, `GetFieldLapsAsync`.
- Produces:
  - `sealed record DriverLaps(string Key, string Name, bool IsPlayer, IReadOnlyList<(int Number, double? LapTime, SectorTimes Sectors, FieldLapFlags Flags)> Laps)`
  - `sealed record SectorComparisonRow(string Key, string Name, bool IsPlayer, SectorTimes Best, double? TheoreticalBest, double? BestLap, IReadOnlyList<(int Number, double? LapTime, SectorTimes Sectors)> Last, (SectorShade S1, SectorShade S2, SectorShade S3) BestShades)`
  - `static class SectorComparison { IReadOnlyList<SectorComparisonRow> Build(IReadOnlyList<DriverLaps> drivers); IReadOnlyList<string> DefaultKeys(StandingsView view); DriverLaps FromRow(StandingsRow row); }` — najlepsze z okrążeń bez `Partial`/`InLap`/`OutLap`; `TheoreticalBest` tylko gdy 3 sektory znane; `Last` = 5 ostatnich; domyślni: gracz, najszybszy (`BestLap`), auto przed i za graczem (bez powtórzeń, najwyżej 4).
  - `SectorComparisonTable` (parametry `IReadOnlyList<SectorComparisonRow> Rows`, `string? PlayerKey`, `IReadOnlyList<(string Key, string Name)> Available`, `EventCallback<(int Slot, string Key)> OnPick`): kolumna na kierowcę (`select` do podmiany), wiersze najlepszych S1–S3, teoretycznego, najlepszego okrążenia i 5 ostatnich; pod liczbą różnica do gracza; klasy `sector-session-best|personal-best|slower`.
  - Wyniki: zakładki `#standings-tab-table` / `#standings-tab-compare`; porównanie z `IFieldService.Current` (≤ 4×/s, jak tabela).
  - Telemetria: karta `#saved-sector-comparison` dla sesji A (gracz z `GetLapsAsync`, rywale z `GetDriversAsync` + `GetFieldLapsAsync`); klik okrążenia rywala → staje się B w `LapComparisonPanel`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Best_sectors_and_theoretical_best_skip_partial_and_pit_laps()
[Fact] public void Theoretical_best_needs_all_three_sectors()                    // (Review Focus 5)
[Fact] public void Last_five_laps_newest_first()
[Fact] public void Defaults_are_player_fastest_and_the_cars_around_the_player()
[Fact] public void Table_shows_differences_to_the_player_and_dashes_for_missing() // (Review Focus 5)
[Fact] public void Standings_compare_tab_follows_the_field_service()
[Fact] public void Saved_session_card_lists_player_and_rivals_and_a_click_sets_b()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green; Host build 0 ostrzeżeń.**
- [ ] **Step 5: Commit** `feat: sector comparison live and for saved sessions` (+ `docs/HANDOFF.md`)

---

### Task 8: Test w grze z użytkownikiem i raport

**Files:** `docs/superpowers/spikes/2026-11-xx-smoke-s3a.md`, `docs/HANDOFF.md`

- [ ] **Step 1: Zbuduj i uruchom PitChief** (zamknij działającą instancję po uzgodnieniu z użytkownikiem).
- [ ] **Step 2: STOP — sesja z użytkownikiem (AC, Monza z ≥ 5 AI, 4 okrążenia):**
  1. Telemetria: A = najlepsze okrążenie gracza; B kolejno Moje / najlepsze rywala / Najszybsze — dwie linie, znaczniki, mini-sektory, zoom zakrętem i kółkiem, RESET, kursor mapa ↔ wykresy.
  2. Tabela mini-sektorów i zakrętów: komentarze z sensem (hamowanie, szczyt, gaz).
  3. Wyniki → Porównanie: 4 kierowców, podmiana, kolory; zapisana sesja w Telemetrii.
  4. Przy okazji: odstępy na Wynikach (zaległe z S2).
- [ ] **Step 3: Raport** (tabela: sprawdzenie | wynik), aktualizacja `docs/HANDOFF.md`, commit `test: S3a smoke results`.
