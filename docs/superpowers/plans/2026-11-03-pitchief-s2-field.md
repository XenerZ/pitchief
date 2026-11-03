# PitChief S2: dane całego pola — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Każde okrążenie każdego kierowcy (czas, sektory, linia z prędkością) trafia do bazy; strona **Wyniki** pokazuje całe pole na żywo z sektorami w kolorach; strona **Na żywo** ma tabelę wszystkich rywali; w Diagnostyce da się usunąć stare dane rywali.

**Architecture:** `PitChief.Telemetry.Field` dostaje zegar sektorów (granice sektorów uczone z przejść gracza, czasy rywali liczone z przecięć tych granic — AC ich nie podaje), rejestrator okrążeń rywali i usługę `FieldService`, która subskrybuje `IRaceStateStream`, zapisuje okrążenia rywali i buduje widok wyników. `SqliteTelemetryStore` przechodzi na schemat v3 (tabele `drivers`, `field_laps`, sektory gracza w `laps`) z kopią pliku przed migracją. UI dostaje stronę `/standings` i komponent tabeli rywali na Na żywo.

**Tech Stack:** .NET 10, SQLite (`Microsoft.Data.Sqlite`), Blazor (BlazorWebView), xUnit + bUnit. Bez nowych pakietów.

**Spec:** `docs/superpowers/specs/2026-11-02-pitchief-simhub-design.md` (§5.2, §5.3, §6 Wyniki i Na żywo, §7, §8; etap S2 w §9). Ustalenia z danych: `docs/superpowers/spikes/2026-11-02-simhub-api.md`. Decyzje S1: `docs/superpowers/spikes/2026-11-03-s1-decisions.md`.

## Global Constraints

- `net10.0-windows`, `Nullable` enable, `TreatWarningsAsErrors` true; kompozycja tylko w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Okrążenia gracza zostają w `laps` (pełne kanały); rekord, odniesienia i retencja gracza **nie zmieniają zachowania**. Rywale — osobno: `drivers` + `field_laps`. Gracz nie jest zapisywany do `field_laps`.
- Schemat bazy: wersja **3**. Migracja 2 → 3: przed nią kopia pliku `sessions.db` → `sessions.db.v2.bak` (raz, nie nadpisywana); migracja w jednej transakcji; nieudana — baza nietknięta, `TelemetryStoreProblem.MigrationFailed`, zapis wyłączony do restartu.
- Ścieżka okrążenia rywala: surowe próbki (dystans m, czas s od startu okrążenia, X, Z, prędkość m/s) jako float32 LE, bez przepróbkowania (spec §5.2).
- Koniec okrążenia rywala: `Lap` rośnie o 1. Czas okrążenia: `LastLap`, jeśli zmienił się na tej granicy i różni od czasu zegara przejść o ≤ 0,5 s; w przeciwnym razie czas z przejść (interpolacja momentu przecięcia linii z `PacketTime`).
- Sektory przyjmowane z gry tylko, gdy ich suma zgadza się z czasem okrążenia co do 0,1 s; inaczej liczone z przecięć granic (gdy znane) albo null.
- Flagi okrążenia rywala: `OutLap` (w alei serwisowej na początku), `InLap` (w alei na końcu), `Partial` (dołączył w trakcie, pokrycie dystansu < 80 % albo skok pozycji > 15 % toru).
- Kolory sektorów: fiolet = najlepszy sektor sesji (wszyscy kierowcy, w tym gracz), zielony = najlepszy własny kierowcy, żółty = wolniej.
- Odświeżanie stron: Wyniki i tabela rywali co najwyżej 4 razy na sekundę.
- Teksty PL + EN; testy UI w kolekcji `"UI"`; testy nie dotykają prawdziwych `Documents`, `%APPDATA%`, SimHub.
- `git add` z jawnymi ścieżkami; nigdy `spikes/` (katalog roboczy) ani `.superpowers/`; gałąź `feat/s2-field` od `master`.

## Review Focus

1. **Kierowca rozłącza się i wraca (lub dołącza w trakcie)** — jego bieżące okrążenie odrzucone albo oznaczone `Partial`, żadnego sklejenia okrążeń, klucz stabilny; test w Task 4.
2. **Rywal zjeżdża do boksu i stoi** — okrążenie wjazdowe `InLap`, wyjazdowe `OutLap`, postój nie tworzy okrążenia; test w Task 4.
3. **Migracja istniejącej bazy z okrążeniami gracza** — dane gracza nietknięte, rekordy i odniesienia działają, kopia `.v2.bak` istnieje; test w Task 2.
4. **AC bez sektorów rywali, zanim gracz przejechał pełne okrążenie** — granice sektorów nieznane: sektory puste, nic się nie wysypuje; po pierwszym pełnym okrążeniu gracza sektory się pojawiają; test w Task 3.
5. **30 aut × 10 Hz przez godzinę** — zapis nie blokuje strumienia (kolejka, zapis wsadowy), widok wyników liczony co najwyżej 4×/s; test w Task 5 (przepustowość na nagraniu odtworzonym 50× szybciej).

---

## Struktura plików

**Nowe:** `src/PitChief.Telemetry/Field/` — `SectorBoundaries.cs`, `SectorClock.cs`, `FieldLap.cs`, `FieldRecorder.cs`, `FieldPathCodec.cs`, `IFieldService.cs`, `FieldService.cs`, `StandingsView.cs`; `src/PitChief.UI/Pages/Standings.razor`; `src/PitChief.UI/Components/FieldTable.razor`; `tests/PitChief.Tests/Field/*`; fixtures `tests/PitChief.Tests/Fixtures/SimHub/ac-field.pcrec`, `lmu-field.pcrec`.

**Zmieniane:** `src/PitChief.Core/Race/PlayerTelemetry.cs` (`CurrentSectorIndex`), `src/PitChief.SimHub/SimHubParser.cs` (+ `UsedFields`), `src/PitChief.Telemetry/Laps/RecordedLap.cs` + `LapRecorder.cs` (sektory gracza), `src/PitChief.Telemetry/Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`, `TelemetryStoreProblem.cs`, `src/PitChief.UI/Layout/NavMenu.razor`, `Pages/Live.razor`, `Pages/Diagnostics.razor`, `Resources/Strings*.resx`, `wwwroot/app.css`, `Host/CompositionRoot.cs`, `tests/.../UI/UiTestContext.cs`, `tests/.../Fakes/FakeTelemetry.cs` (store), spec §5.3 (opis schematu).

---

### Task 1: Sektory gracza i indeks sektora

**Files:** `src/PitChief.Core/Race/PlayerTelemetry.cs`, `src/PitChief.SimHub/SimHubParser.cs`, `src/PitChief.Telemetry/Laps/RecordedLap.cs`, `LapRecorder.cs`; testy `tests/PitChief.Tests/SimHub/SimHubParserTests.cs`, `tests/PitChief.Tests/Telemetry/LapRecorderTests.cs`

**Interfaces:**
- Produces: `PlayerTelemetry.CurrentSectorIndex : int?` (z `NewData.CurrentSectorIndex`, 1-based jak w SimHub; dopisz do `UsedFields`); `RecordedLap.Sectors : SectorTimes` (nowy parametr z wartością domyślną `SectorTimes.Empty`) — z `LastSectors` próbek po linii, przyjęte, gdy `Total` zgadza się z czasem okrążenia co do 0,1 s.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Player_current_sector_index_is_read()   // ac-track: wartość z fixture (NewData.CurrentSectorIndex)
[Fact] public void Lap_carries_its_sectors_when_they_add_up()   // granica z LastSectors (30, 30, 29.95) i czasem 89.95 → Sectors równe
[Fact] public void Stale_sectors_of_the_lap_before_are_dropped() // LastSectors sumują się do 88 przy czasie 90 → SectorTimes.Empty
[Fact] public async Task Ac_recording_laps_have_sectors()       // ac-laps: okrążenie 62.441 → (23.607, 18.897, 19.937) z dokumentu kroku 0
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (sektory czytane z próbek tuż po granicy — do 1 s po niej — bo SimHub aktualizuje je z opóźnieniem pakietu, jak `LastLapTime`). **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: player sector times on recorded laps`

---

### Task 2: Schemat v3 — kierowcy, okrążenia rywali, sektory gracza, migracja z kopią

**Files:** `src/PitChief.Telemetry/Storage/ITelemetryStore.cs`, `SqliteTelemetryStore.cs`, `TelemetryStoreProblem.cs`, `src/PitChief.Telemetry/Field/FieldLap.cs`, `FieldPathCodec.cs`; testy `tests/PitChief.Tests/Telemetry/SqliteTelemetryStoreTests.cs`, `tests/PitChief.Tests/Field/FieldPathCodecTests.cs`; fake store w `tests/PitChief.Tests/Fakes/FakeTelemetry.cs`; spec §5.3 (dopisz: rywale w `field_laps`, gracz zostaje w `laps`)

**Interfaces:**
- Produces:
  - `sealed record FieldSample(float Distance, float Time, float X, float Z, float SpeedMs)` (NaN = brak)
  - `[Flags] enum FieldLapFlags { None = 0, OutLap = 1, InLap = 2, Partial = 4 }`
  - `sealed record FieldLap(SessionKey Session, DriverState Driver, int Number, double? LapTimeSeconds, SectorTimes Sectors, bool? Valid, FieldLapFlags Flags, IReadOnlyList<FieldSample> Path)`
  - `static class FieldPathCodec { byte[] Encode(IReadOnlyList<FieldSample>); IReadOnlyList<FieldSample> Decode(ReadOnlySpan<byte>); }`
  - `sealed record StoredDriver(long Id, long SessionId, string Key, string Name, string? Number, string? Car, string? CarClass)`
  - `sealed record StoredFieldLap(long Id, long DriverId, int Number, double? LapTimeSeconds, SectorTimes Sectors, bool? Valid, FieldLapFlags Flags, DateTimeOffset RecordedAt)`
  - `StoredLap` dostaje `SectorTimes Sectors` (parametr z wartością domyślną)
  - `ITelemetryStore`: `Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct)` (jedna transakcja na wsad; sesja rozwiązywana tak samo jak dla gracza; kierowca upsert po `(session_id, driver_key)`), `Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct)`, `Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct)`, `Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct)`, `Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct)` (zwraca liczbę usuniętych okrążeń; kierowcy bez okrążeń też znikają)
  - `TelemetryStoreProblem.MigrationFailed`
- Schemat: `drivers(id PK, session_id FK sessions ON DELETE CASCADE, driver_key, name, number, car, car_class, UNIQUE(session_id, driver_key))`; `field_laps(id PK, driver_id FK drivers ON DELETE CASCADE, number, time_ms NULL, s1_ms NULL, s2_ms NULL, s3_ms NULL, valid NULL, flags, recorded_at, path BLOB)`, indeks `(driver_id, number)`; `laps` + `s1_ms`, `s2_ms`, `s3_ms` (NULL).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Migration_from_v2_keeps_player_laps_and_makes_a_backup()   // baza v2 z 3 okrążeniami i odniesieniem → v3: te same okrążenia, rekord, odniesienie; plik sessions.db.v2.bak istnieje   (Review Focus 3)
[Fact] public async Task Backup_is_made_once()
[Fact] public async Task Failed_migration_leaves_the_file_and_reports_it()   // uszkodzony v2 (tabela laps bez kolumn) → Problem == MigrationFailed, plik bez zmian
[Fact] public async Task Player_lap_sectors_round_trip()
[Fact] public async Task Field_laps_are_saved_under_the_player_session_and_drivers_upserted()
[Fact] public async Task Field_lap_path_round_trips()
[Fact] public async Task Old_field_data_is_deleted_and_player_laps_kept()
[Fact] public void Field_path_codec_round_trips_nan()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: telemetry store v3 with drivers and field laps`

---

### Task 3: Granice sektorów i zegar sektorów

**Files:** `src/PitChief.Telemetry/Field/SectorBoundaries.cs`, `SectorClock.cs`; test `tests/PitChief.Tests/Field/SectorClockTests.cs`

**Interfaces:**
- Produces:
  - `SectorBoundaries`: `void Observe(PlayerTelemetry p)` — przy zmianie `CurrentSectorIndex` 1→2 i 2→3 zapamiętuje `LapDistance` (mediana z ostatnich 3 przejść), `double? S1End`, `double? S2End` (m), `bool Known`, `void Reset()` (nowa sesja / tor)
  - `SectorClock(SectorBoundaries boundaries)`: `void Observe(string driverKey, double lapDistance, DateTimeOffset at, int lap)`; `SectorTimes Current(string driverKey)` (z zakończonych sektorów bieżącego okrążenia); `SectorTimes? Completed(string driverKey, int lap)` (po zakończeniu okrążenia); moment przecięcia interpolowany liniowo między dwiema próbkami.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Boundaries_are_learned_from_player_sector_changes()
[Fact] public void Unknown_boundaries_give_empty_sectors()                    // Review Focus 4
[Fact] public void Crossings_are_interpolated_between_samples()              // granica 1000 m, próbki 990 m @ t, 1010 m @ t+0.2 → przecięcie t+0.1
[Fact] public void Three_sectors_add_up_to_the_lap_time()
[Fact] public async Task Ac_field_recording_gives_opponent_sectors()         // ac-field.pcrec: rywal z pełnym okrążeniem ma trzy sektory, suma ≈ LastLap ± 0.3 s
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement + fixtures** (`tools/SimHubCapture prune` z `--field` dla nagrania AC run 2 (`simhub-ac2*`, offset leaderboardu dopasuj po współrzędnych gracza jak w kroku 0) i LMU; bez `--player-only`; okno z co najmniej jednym pełnym okrążeniem rywali). **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `feat: sector boundaries and opponent sector clock`

---

### Task 4: Rejestrator okrążeń rywali

**Files:** `src/PitChief.Telemetry/Field/FieldRecorder.cs`; test `tests/PitChief.Tests/Field/FieldRecorderTests.cs`

**Interfaces:**
- Consumes: `FieldLap`, `FieldSample`, `FieldLapFlags` (Task 2), `SectorClock` (Task 3).
- Produces: `FieldRecorder(SectorBoundaries boundaries)`: `IReadOnlyList<FieldLap> OnSnapshot(SessionKey session, SimSnapshot snapshot)` — zakończone okrążenia rywali z tego snapshotu (gracz pomijany); `void Reset()`.
- Reguły: z Global Constraints (koniec okrążenia, czas, sektory, flagi). Prędkość próbki: `SpeedMs` z gry, a gdy brak (AC) — z różnicy współrzędnych przez różnicę czasu (z poprzedniej próbki, odrzucana > 120 m/s). Kierowca nieobecny w snapshocie z `FieldKnown == true` przez > 5 s → jego okrążenie w toku odrzucone; snapshot z `FieldKnown == false` niczego nie zmienia.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Lap_ends_when_the_lap_count_grows()
[Fact] public void Fresh_last_lap_time_is_used_and_stale_one_is_not()
[Fact] public void Driver_joining_mid_lap_gives_a_partial_first_lap()        // Review Focus 1
[Fact] public void Driver_leaving_and_coming_back_does_not_glue_laps()       // Review Focus 1
[Fact] public void Pit_entry_and_exit_flag_in_and_out_laps()                 // Review Focus 2
[Fact] public void Standing_in_the_pits_makes_no_lap()                        // Review Focus 2
[Fact] public void Unknown_field_changes_nothing()
[Fact] public void Speed_comes_from_coordinates_when_the_game_gives_none()
[Fact] public async Task Lmu_field_recording_gives_laps_with_game_sectors()   // lmu-field.pcrec: np. „Augusto Farfus” 2:09.641 z sektorami (36.237, 48.897, 44.507) — wartości z dokumentu kroku 0
[Fact] public async Task Ac_field_recording_gives_laps_for_every_ai_driver()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: lap recorder for the whole field`

---

### Task 5: `FieldService` — zapis i widok wyników

**Files:** `src/PitChief.Telemetry/Field/IFieldService.cs`, `FieldService.cs`, `StandingsView.cs`; `src/PitChief.Host/CompositionRoot.cs`, `tests/PitChief.Tests/UI/UiTestContext.cs` (`FakeFieldService`); test `tests/PitChief.Tests/Field/FieldServiceTests.cs`

**Interfaces:**
- Consumes: `IRaceStateStream`, `ITelemetryStore.SaveFieldLapsAsync` (Task 2), `FieldRecorder` (Task 4), `SectorClock` (Task 3).
- Produces:
  - `enum SectorShade { None, SessionBest, PersonalBest, Slower }`
  - `sealed record StandingsRow(DriverState Driver, SectorTimes CurrentSectors, SectorTimes LastSectors, SectorTimes BestSectors, (SectorShade S1, SectorShade S2, SectorShade S3) LastShades, double? Interval, int PositionsGained, IReadOnlyList<FieldLap> Laps)`
  - `sealed record StandingsView(SessionKey? Session, IReadOnlyList<StandingsRow> Rows, SectorTimes SessionBestSectors, double? SessionBestLap)` — wiersze w kolejności `Position`; `Interval` = różnica `GapToLeader` do auta przed; `PositionsGained` = `StartPosition - Position`
  - `interface IFieldService : IAsyncDisposable { StandingsView Current { get; } event Action? Changed; Task StartAsync(CancellationToken ct); }` — `Changed` najwyżej 4×/s
  - `FieldService(IRaceStateStream stream, Func<bool> isReplaying, ITelemetryStore store, IClock clock, ILogger<FieldService> logger)` — subskrypcja `maxHz: 0`; praca na własnej kolejce (jak `TelemetryService`); zapis okrążeń wsadami co 2 s lub po 50 okrążeniach; podczas odtwarzania nic nie zapisuje; nowa sesja (`SessionKey`) czyści widok i granice sektorów.
- Sektory w widoku: z gry, gdy są (LMU); z `SectorClock`, gdy nie (AC). Gracz w widoku: sektory gracza z `PlayerTelemetry`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Standings_follow_positions_with_intervals_and_gains()
[Fact] public async Task Sector_shades_mark_session_best_personal_best_and_slower()
[Fact] public async Task Field_laps_are_saved_in_batches()
[Fact] public async Task Replay_saves_nothing()
[Fact] public async Task New_session_clears_the_view()
[Fact] public async Task An_hour_of_thirty_cars_does_not_back_up_the_stream()   // lmu-field.pcrec odtworzone w pętli do 30 aut × 36 000 snapshotów; kolejka < 100 elementów, Changed ≤ 4/s   (Review Focus 5)
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement; zarejestruj w kompozycji i uruchom w `App` po `TelemetryService`.** **Step 4: Run, expect PASS; Host build 0 ostrzeżeń; full suite green.**
- [ ] **Step 5: Commit** `feat: field service with live standings`

---

### Task 6: Strona Wyniki

**Files:** `src/PitChief.UI/Pages/Standings.razor`, `Layout/NavMenu.razor`, `Resources/Strings*.resx`, `wwwroot/app.css`; test `tests/PitChief.Tests/UI/StandingsPageTests.cs`

**Interfaces:**
- Consumes: `IFieldService` (Task 5), `DiagnosticsMonitor` (stan SimHub do komunikatu „brak danych”).
- Produces: `/standings`, pozycja menu „Wyniki” (ikona flagi wyścigowej) między Na żywo a Telemetria. Tabela `#standings` z kolumnami: poz., ±, nr, kierowca, auto/klasa, okr., do lidera, interwał, ostatnie, najlepsze, S1, S2, S3 (bieżące okrążenie, a po jego zakończeniu ostatnie — w kolorach `sector-session-best`, `sector-personal-best`, `sector-slower`), boks (`W boksie` / liczba postojów), opony. Filtr klasy (select, gdy w sesji > 1 klasa). Wiersz gracza `.me`. Kliknięcie wiersza rozwija listę okrążeń kierowcy (czas, S1–S3, flagi). Bez danych — informacja jak na Na żywo. Tabela przewija się poziomo w wąskim oknie (bez wychodzenia poza kartę — lekcja z S1).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Standings_list_every_driver_in_position_order()
[Fact] public void Player_row_is_highlighted()
[Fact] public void Sectors_are_coloured_by_shade()
[Fact] public void Class_filter_appears_only_for_multiclass_sessions()
[Fact] public void Clicking_a_driver_shows_their_laps()
[Fact] public void Without_data_shows_waiting()
[Fact] public void Nav_menu_links_to_standings()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: live standings page`

---

### Task 7: Tabela wszystkich rywali na Na żywo i sprzątanie danych rywali

**Files:** `src/PitChief.UI/Components/FieldTable.razor`, `Pages/Live.razor`, `Pages/Diagnostics.razor`, `Resources/Strings*.resx`, `wwwroot/app.css`; testy `tests/PitChief.Tests/UI/LivePageTests.cs`, `DiagnosticsPageTests.cs`

**Interfaces:**
- Consumes: `IFieldService.Current` (Task 5), `ITelemetryStore.DeleteFieldDataOlderThanAsync` (Task 2).
- Produces: `FieldTable` (parametr `Compact`): **wszyscy kierowcy** (decyzja użytkownika 2026-11-03) w kolejności pozycji — poz., kierowca, odstęp do gracza (ujemny = przed), ostatnie okrążenie, boks; wiersz gracza podświetlony; na Na żywo w karcie pod paskiem delty, przewijana pionowo przy dużym polu (max ~12 widocznych wierszy, wiersz gracza przewinięty do widoku). Diagnostyka: karta „Dane rywali” z polem dni (domyślnie 30) i przyciskiem `#delete-field-data` → komunikat z liczbą usuniętych okrążeń.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Live_page_lists_every_rival_with_gaps_to_the_player()
[Fact] public void Live_rival_table_highlights_the_player()
[Fact] public void Diagnostics_deletes_old_rival_data_and_reports_the_count()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: all rivals on the Live page; delete old rival data`

---

### Task 8: Test w grze z użytkownikiem i raport

**Files:** `docs/superpowers/spikes/2026-11-xx-smoke-s2-field.md`

- [ ] **Step 1: Zbuduj i uruchom PitChief** (zamknij działającą instancję po uzgodnieniu).
- [ ] **Step 2: STOP — sesja z użytkownikiem (AC, Monza z ≥ 5 AI, 3 okrążenia + boks):**
  1. Wyniki: wszyscy kierowcy, pozycje i odstępy zgodne z grą, sektory pojawiają się po pierwszym pełnym okrążeniu gracza, kolory sensowne, rozwinięcie okrążeń kierowcy.
  2. Na żywo: tabela wszystkich rywali, odstępy, wiersz gracza.
  3. Po sesji: Diagnostyka → baza rośnie; „usuń dane rywali starsze niż 0 dni” usuwa i zgłasza liczbę.
  4. Przy okazji: test radia na Start (zaległy z S1).
- [ ] **Step 3: Raport** (tabela: sprawdzenie | wynik), commit `test: S2 field smoke results`.
