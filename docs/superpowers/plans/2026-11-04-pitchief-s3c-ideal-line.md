# PitChief S3c: linia idealna wyliczona z toru — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Z krawędzi toru wyliczyć linię najmniejszej krzywizny i jej profil prędkości (osiągi auta z telemetrii kierowcy) i pokazać ją jako wzorzec B „Idealna” w Telemetrii: mapa z „duchem” w odtwarzaczu, wykresy, mini-sektory, trener.

**Architecture:** Nowa przestrzeń `PitChief.Telemetry.Ideal`: `CarPerformance` (profil osiągów z okrążeń gracza), `MinCurvatureLine` (linia w granicach toru), `SpeedProfile` (prędkość z elipsą przyczepności), `IdealLapBuilder` (wynik jako `ComparableLap` na siatce gracza, z kanałami pedałów) i `IdealLineService` (dane toru + okrążenia auta z magazynu, pamięć podręczna). UI: zakładka `#ref-tab-ideal` na stronie Telemetria, wynik z `IIdealLineService` zamiast z `ReferenceCatalog`.

**Tech Stack:** .NET 10, Blazor (BlazorWebView), SQLite, xUnit + bUnit. Bez nowych pakietów.

**Spec:** `docs/superpowers/specs/2026-11-04-pitchief-s3c-ideal-line-design.md`. Kontekst: `docs/HANDOFF.md` (sekcja „S3 in short”), S3: `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md`.

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Gałąź `feat/s3c-ideal-line` od `feat/map-player` (odtwarzacz nie jest jeszcze w `master`).
- Siatka okrążeń: `RecordedLap.PointCount` = 500, punkt `i` na `i * L / 500` (L z okrążenia A, `TrackLengthOf`).
- Liczby ze spec: krok linii **5 m**; margines **1,0 m**; dziura w krawędziach > **3 %** toru → brak linii; zbieżność < **1 cm** albo **2000** przejść; przedziały prędkości **20 km/h**; percentyl **98** (prędkość maks. **99**); `Measured` od **3** okrążeń; szacunkowe: boczne **1,2 g**, hamowanie **1,0 g**, przyspieszenie **0,4 g** (liniowo do 0 przy prędkości maks., domyślnie **250 km/h**); Brake = 1 przy a_x < −**0,3 g**; g = **9,81 m/s²**.
- Linia idealna nigdy poza krawędziami minus margines; żaden wyjątek z obliczeń nie dociera do UI (log + zakładka wyłączona).
- Teksty PL + EN; testy UI w kolekcji `"UI"`; testy nie dotykają prawdziwych `Documents`, `%APPDATA%`, rejestru ani instalacji gier (plik Monzy tylko w ręcznym sprawdzeniu).
- `git add` z jawnymi ścieżkami; nigdy `spikes/` ani `.superpowers/`; commity kończą się `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; bez push.
- **Po każdym zakończonym zadaniu zaktualizuj `docs/HANDOFF.md`** i zatwierdź go razem z zadaniem.

## Review Focus

1. **Krawędzie z korytarza LMU z dziurami i nierówną szerokością** — NaN uzupełnione, linia w granicach, dziura > 3 % → brak; test w Task 2.
2. **Linia odniesienia AC (linia AI) nie jest środkiem toru** — szerokości lewa/prawa różne; linia liczona względem nich, nie środka; test w Task 2 (asymetryczne szerokości).
3. **Profil osiągów z okrążeń z wyjazdami poza tor / szumem X/Z** — wygładzanie i 98. percentyl nie dają absurdalnych g (np. > 3 g); test w Task 1 (szpilka w danych).
4. **Okrążenie A innej długości niż linia odniesienia** (2391 m SimHub vs 2394 m plik) — dystans idealnej linii przeskalowany do L z A; ostatni punkt < czas okrążenia; test w Task 4.
5. **Brak okrążeń tym autem / nowa gra** — `Estimated`, linia działa; test w Task 4.

---

## Struktura plików

**Nowe:** `src/PitChief.Telemetry/Ideal/` — `CarPerformance.cs`, `MinCurvatureLine.cs`, `SpeedProfile.cs`, `IdealLapBuilder.cs`, `IdealLineService.cs`; testy `tests/PitChief.Tests/Ideal/*`.

**Zmieniane:** `src/PitChief.Telemetry/Comparison/ComparableLap.cs` (`ComparableSource.Ideal`), `ReferenceCatalog.cs` (`ReferenceTab.Ideal`), `src/PitChief.UI/Pages/TelemetryPage.razor`, `Resources/Strings*.resx`, `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`, `tests/PitChief.Tests/Fakes/FakeTelemetry.cs`, `tests/PitChief.Tests/UI/TelemetryRacingLineTests.cs`.

---

### Task 1: Profil osiągów auta

**Files:** `src/PitChief.Telemetry/Ideal/CarPerformance.cs`; test `tests/PitChief.Tests/Ideal/CarPerformanceTests.cs`

**Interfaces:**
- Produces:
  - `enum PerformanceSource { Measured, Estimated }`
  - `sealed record PerformanceBin(double FromKmh, double LateralG, double BrakingG, double AccelerationG)`
  - `sealed record CarPerformance(IReadOnlyList<PerformanceBin> Bins, double TopSpeedKmh, PerformanceSource Source, int Laps)` z metodami `double Lateral(double speedMs)`, `double Braking(double speedMs)`, `double Acceleration(double speedMs)` (m/s², liniowo między przedziałami, poza zakresem skrajny) i `static CarPerformance Estimated { get; }`.
  - `static class CarPerformanceBuilder { const int MinLaps = 3; const double BinKmh = 20; CarPerformance Build(IReadOnlyList<IReadOnlyList<LapPoint>> laps); }` — a_x = Δv/Δt (±2 punkty), a_y = v²·κ (κ z X/Z ±2 punkty), percentyle jak w Global Constraints; wartości obcięte do **3 g** (szum).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Lateral_braking_and_acceleration_are_recovered_from_laps()   // 3 syntetyczne okrążenia: okrąg R=100 m przy 25 m/s (a_y 6,25 m/s²), hamowanie 8 m/s², przyspieszanie 3 m/s² → ±5 %, Source Measured, Laps 3
[Fact] public void Fewer_than_three_laps_are_estimated()                       // 2 okrążenia → Source Estimated, Lateral = 1,2 g
[Fact] public void Spikes_in_positions_do_not_give_absurd_grip()               // pojedynczy skok X o 20 m → LateralG ≤ 3   (Review Focus 3)
[Fact] public void Bins_without_data_take_their_neighbours()                   // brak danych 100–140 km/h → interpolacja
```

- [ ] **Step 2: Run, expect FAIL** (`dotnet test tests/PitChief.Tests --filter "FullyQualifiedName~Ideal."`). **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: car performance profile from telemetry` (+ `docs/HANDOFF.md`)

---

### Task 2: Linia najmniejszej krzywizny

**Files:** `src/PitChief.Telemetry/Ideal/MinCurvatureLine.cs`; test `tests/PitChief.Tests/Ideal/MinCurvatureLineTests.cs`

**Interfaces:**
- Consumes: `TrackGeometry`, `TrackPoint`, `EdgePoint`.
- Produces:
  - `sealed record IdealPath(IReadOnlyList<(double X, double Z)> Points, IReadOnlyList<double> Curvature, IReadOnlyList<double> ArcLength, IReadOnlyList<double> ReferenceDistance, double Length)` — punkt i: pozycja, krzywizna (1/m, znak = kierunek), długość łuku od startu, dystans na linii odniesienia (do mapowania na siatkę A).
  - `static class MinCurvatureLine { const double Spacing = 5; const double Margin = 1.0; const double MaxGapShare = 0.03; const int MaxPasses = 2000; IdealPath? Solve(TrackGeometry track); }` — przepróbkowanie co 5 m, szerokości = odległość linii od krawędzi (Left/Right), NaN uzupełnione liniowo, minimalizacja Σ|p_{i−1}−2p_i+p_{i+1}|² metodą po punktach (minimum zamknięte w α_i, obcięte do granic).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void On_a_circle_the_line_takes_the_outside()            // okrąg R=300, szerokość ±6 → promień linii ≈ 305 (±0,2) wszędzie
[Fact] public void A_hairpin_is_taken_outside_inside_outside()         // prosta–nawrót 180°–prosta: na szczycie przy wewnętrznej krawędzi (≤ margines+0,3), na wejściu i wyjściu po zewnętrznej
[Fact] public void The_line_never_leaves_the_track()                   // losowy kręty tor → każdy punkt w granicach minus margines
[Fact] public void Asymmetric_widths_are_honoured()                    // linia odniesienia przy prawej krawędzi (szer. L 10, P 1) → linia może iść w lewo do 9 m, w prawo nie   (Review Focus 2)
[Fact] public void Short_edge_gaps_are_filled_and_long_ones_give_null() // NaN na 1 % → linia; na 5 % → null   (Review Focus 1)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: minimum curvature racing line within the track edges` (+ `docs/HANDOFF.md`)

---

### Task 3: Profil prędkości

**Files:** `src/PitChief.Telemetry/Ideal/SpeedProfile.cs`; test `tests/PitChief.Tests/Ideal/SpeedProfileTests.cs`

**Interfaces:**
- Consumes: `IdealPath`, `CarPerformance`.
- Produces:
  - `sealed record SpeedTrace(IReadOnlyList<double> Speed, IReadOnlyList<double> Time, IReadOnlyList<double> LongitudinalAcceleration, double LapTime)` — m/s, s, m/s² w punktach `IdealPath`.
  - `static class SpeedProfile { SpeedTrace Compute(IdealPath path, CarPerformance car); }` — algorytm ze spec §2.4 (granica w zakręcie iteracyjnie, przejście do przodu/tyłu z elipsą, dwa obiegi zamkniętej pętli).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void On_a_circle_the_speed_is_the_grip_limit()            // R=300, a_y 1,2 g → v = √(1,2·9,81·300) wszędzie (±1 %), LapTime = 2πR / v
[Fact] public void Braking_ends_before_the_hairpin_apex_and_throttle_follows_it()  // minimum prędkości na szczycie, a_x < 0 przed, > 0 po
[Fact] public void Braking_in_a_corner_is_weaker_than_on_a_straight()   // elipsa: |a_x| przy a_y ≈ a_y,max mniejsze niż na prostej
[Fact] public void Speed_never_exceeds_the_top_speed()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: speed profile with a friction ellipse` (+ `docs/HANDOFF.md`)

---

### Task 4: Linia idealna jako okrążenie i serwis

**Files:** `src/PitChief.Telemetry/Ideal/IdealLapBuilder.cs`, `IdealLineService.cs`, `src/PitChief.Telemetry/Comparison/ComparableLap.cs`; `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs`, `tests/PitChief.Tests/Fakes/FakeTelemetry.cs`; testy `tests/PitChief.Tests/Ideal/IdealLapBuilderTests.cs`, `IdealLineServiceTests.cs`

**Interfaces:**
- Consumes: Tasks 1–3, `ITrackDataService.GetAsync`, `ITelemetryStore` (`GetSessionsAsync`, `GetLapsAsync`, `GetPointsAsync`).
- Produces:
  - `ComparableSource.Ideal`.
  - `sealed record IdealSummary(double LapTime, PerformanceSource Performance, int PerformanceLaps)`
  - `sealed record IdealLap(ComparableLap Lap, IdealSummary Summary)`
  - `static class IdealLapBuilder { const double BrakeG = 0.3; IdealLap Build(IdealPath path, SpeedTrace speed, CarPerformance car, double trackLength, string carName); }` — punkty na siatce i·L/500 (dystans = `ReferenceDistance` przeskalowany do L), X/Z/prędkość (km/h)/czas interpolowane, Brake/Throttle wg Global Constraints, Gear/Steering NaN; `Lap.Source = Ideal`, `DriverName = "Ideal"`, `LapTimeSeconds = speed.LapTime`.
  - `enum IdealUnavailable { NoEdges, EdgeGap, NotALoop, Failed }`; `sealed record IdealResult(IdealLap? Ideal, IdealUnavailable? Reason)`.
  - `interface IIdealLineService { Task<IdealResult> GetAsync(StoredSession session, double trackLength, CancellationToken ct); }`; `sealed class IdealLineService(ITrackDataService track, ITelemetryStore store, ILogger<IdealLineService> logger) : IIdealLineService` — okrążenia auta: sesje `Game` + `Car` (≤ **10** sesji × **20** najszybszych, nie `Partial`, nie pit); pamięć podręczna wg (gra, tor, auto, liczba punktów krawędzi + długość, liczba okrążeń profilu, L); wyjątki → log + `Failed`.
  - DI: `AddSingleton<IIdealLineService, IdealLineService>()`; testy UI: `FakeIdealLineService` (`Result`), `UiTestContext.IdealLine`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Ideal_lap_sits_on_the_players_grid()                 // L = 2391, linia odniesienia 2394 → 500 punktów, Distance[i] = i·L/500, Time rosnące, Points[^1].Time < LapTime   (Review Focus 4)
[Fact] public void Pedals_follow_the_speed_profile()                    // Brake = 1 tam, gdzie a_x < −0,3 g; Throttle = 1 przy przyspieszaniu; Gear NaN
[Fact] public async Task Service_builds_once_and_marks_estimated_without_laps()   // brak okrążeń auta → Summary.Performance Estimated; drugie wywołanie: 0 odczytów punktów   (Review Focus 5)
[Fact] public async Task No_edges_give_no_ideal_line()                  // TrackData.None → Reason NoEdges
[Fact] public async Task A_failure_is_logged_not_thrown()               // magazyn rzuca → Reason Failed, wpis w logu
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green; host builds (`-o` do katalogu tymczasowego, jeśli PitChief działa).**
- [ ] **Step 5: Commit** `feat: ideal lap from the track and the car's performance` (+ `docs/HANDOFF.md`)

---

### Task 5: Zakładka „Idealna” w Telemetrii

**Files:** `src/PitChief.Telemetry/Comparison/ReferenceCatalog.cs` (`ReferenceTab.Ideal`), `src/PitChief.UI/Pages/TelemetryPage.razor`, `Resources/Strings*.resx`; test `tests/PitChief.Tests/UI/TelemetryRacingLineTests.cs`

**Interfaces:**
- Consumes: `IIdealLineService` (wynik pobierany przy wyborze A, w tle; zakładka wyłączona, dopóki brak wyniku).
- Produces: `#ref-tab-ideal` (tekst `RefTabIdeal`; wyłączona z `RefTabIdealEmpty` przy `NoEdges` / `EdgeGap` / `NotALoop` / `Failed`), `#ideal-summary` (`IdealSummary`: „Idealna {czas} · potencjał {różnica} s · osiągi auta: zmierzone ({n} okr.)” / „szacunkowe”), etykieta B „Idealna”; porównanie jak dla innych wzorców (mapa z duchem, wykresy, mini-sektory, trener).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Ideal_tab_is_disabled_without_track_edges()          // FakeIdealLineService: Reason NoEdges → disabled + title
[Fact] public void Ideal_tab_compares_with_the_ideal_lap()              // Result z okrążeniem → klik → #ideal-summary z „szacunkowe”, .line-b na mapie, etykieta B „Idealna”
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.** Wizualnie: podgląd mapy z prawdziwym okrążeniem Monzy i linią idealną z prawdziwego `fast_lane.ai` (tymczasowy test bUnit + headless Edge, niezatwierdzany); zanotuj czas teoretyczny (oczekiwane 56–62 s przy najlepszym gracza 62,1 s).
- [ ] **Step 5: Commit** `feat: ideal line tab on the Telemetry page` (+ `docs/HANDOFF.md`)

---

### Task 6: Test w grze i raport

**Files:** `docs/superpowers/spikes/2026-11-xx-smoke-s3c.md`, `docs/HANDOFF.md`

- [ ] **Step 1:** Zbuduj; zgoda użytkownika na zamknięcie i ponowne uruchomienie PitChief; AC Monza: zakładka „Idealna” (czas, potencjał, zmierzone/szacunkowe), linia na mapie i duch w odtwarzaczu, trener względem idealnej.
- [ ] **Step 2:** Raport + poprawki znalezionych problemów (TDD).
- [ ] **Step 3: Commit** `test: S3c smoke results` (+ `docs/HANDOFF.md`); pytanie o scalenie (`feat/map-player` i `feat/s3c-ideal-line`).
