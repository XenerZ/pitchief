# PitChief S1: SimHub jako źródło danych — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Wszystkie dane o sesji, telemetria gracza i lista wszystkich kierowców przychodzą z API WWW SimHub; ścieżka telemetrii CrewChief MQTT znika, CrewChief zostaje tylko jako spotter (start, nadzór, dziennik radia); obecne strony działają na nowym źródle przy dowolnej częstotliwości danych.

**Architecture:** Nowy projekt `PitChief.SimHub` odpytuje `/api/GetGamedata`, parsuje odpowiedź do neutralnego modelu z `PitChief.Core.Race` (`SimSnapshot` = `SessionInfo` + `PlayerTelemetry` + `DriverState[]`) i wykrywa częstotliwość danych. `PitChief.Bridge` składa z tego `RaceState` (teraz z listą kierowców); odczyt pamięci współdzielonej CrewChief zostaje jako osobna część „spotter”. `PitChief.Telemetry` (okrążenia, delta, analiza zakrętów) pracuje na `PlayerTelemetry` i dostosowuje się do gęstości próbek.

**Tech Stack:** .NET 10, `HttpClient` + `System.Text.Json` (bez nowych pakietów), SQLite (bez zmian schematu w S1), Blazor (BlazorWebView), xUnit + bUnit.

**Spec:** `docs/superpowers/specs/2026-11-02-pitchief-simhub-design.md` (§1–§4, §5.1, §6 bez Wyników, §7, §8; S2/S3 poza tym planem)

## Global Constraints

- `net10.0-windows` (Host: `net10.0-windows10.0.17763.0`), `Nullable` enable, `TreatWarningsAsErrors` true.
- `PitChief.Core.Race` nie zależy od niczego poza BCL; nic w nim nie wie o SimHub ani CrewChief.
- `PitChief.SimHub` zależy tylko od `PitChief.Core`; żadnych referencji do bibliotek SimHub (`GameReaderCommon.dll` itp.) — tylko HTTP i JSON.
- Kompozycja wyłącznie w `src/PitChief.Host/CompositionRoot.cs` (lustrzanie w `tests/PitChief.Tests/UI/UiTestContext.cs`).
- Adres SimHub domyślnie `http://127.0.0.1:8888` (`AppSettings.SimHubAddress`); timeout jednego zapytania 1 s; co najwyżej jedno zapytanie w locie.
- Odpytywanie: interwał `1 / (1,5 × wykryta częstotliwość)`, start 20 Hz; gdy SimHub nie odpowiada — co 2 s.
- Wykryta częstotliwość: mediana odstępów kolejnych różnych `PacketTime` z ostatnich 2 s, przyciągana do 10/15/20/30/60 Hz, gdy odchyłka ≤ 20%.
- „Niska częstotliwość” = wykryta < 30 Hz.
- `InSession` = dane gry (stan `Live`) nie starsze niż 2 s (`RaceStateBuilder.InSessionWindow`, bez zmian).
- Parser nigdy nie rzuca; brak lub zły typ pola → `null`.
- PitChief nie uruchamia SimHub (decyzja użytkownika) — tylko informuje.
- Testy nie dotykają prawdziwego SimHub, `Documents`, `%APPDATA%`, menu Start ani instalacji CrewChief/AC — tylko fixtures i katalogi tymczasowe; HTTP przez podstawiony `HttpMessageHandler`.
- UI: teksty PL + EN w `Resources/Strings*.resx`; testy UI w kolekcji `"UI"`; style Liquid Glass (`glass.css`, `app.css`).
- Usuwany pakiet: `MQTTnet`, `MQTTnet.Server`. Nowych pakietów nie dodajemy.
- `git add` z jawnymi ścieżkami; nigdy nie commitujemy `spikes/` ani `.superpowers/`; surowe nagrania SimHub (duże) nie trafiają do repo — tylko przycięte fixtures.
- Praca na gałęzi `feat/s1-simhub` od `master`.

## Review Focus

1. **SimHub zamknięty w trakcie jazdy** — stan `Unavailable` w ≤ 2 s, `InSession` false, okrążenie w toku odrzucone (nie zapisane jako pełne), po powrocie SimHub dane płyną dalej bez restartu PitChief; testy w Task 4 i Task 7.
2. **Restart sesji w grze** (`IsSessionRestart` albo czas okrążenia cofa się) — nowy `SessionKey`, paliwo od zera, brak „okrążenia” sklejonego z dwóch sesji; testy w Task 5 i Task 7.
3. **Kierowca dołącza/odchodzi w trakcie, gracz nieobecny na liście `Opponents`, dwaj kierowcy o tym samym nazwisku** — lista kierowców stabilna, klucze unikalne, gracz wykryty po `IsPlayer` albo nazwie; test w Task 3.
4. **Zmiana gry AC → LMU bez restartu PitChief** — nowa sesja, nowa długość toru, brak mieszania danych; test w Task 5.
5. **Wolna odpowiedź API (dłuższa niż interwał odpytywania)** — brak nakładających się zapytań i narastającej kolejki, częstotliwość liczona z `PacketTime`, nie z liczby zapytań; test w Task 4.

---

## Struktura plików

**Nowe:**
- `tools/SimHubCapture/` — konsolowe narzędzie: nagrywanie API SimHub (`capture`) i przycinanie nagrań do fixtures (`prune`).
- `src/PitChief.Core/Race/` — `SessionInfo.cs`, `PlayerTelemetry.cs`, `DriverState.cs`, `SectorTimes.cs`, `SimSnapshot.cs`, `RaceEnums.cs` (`SessionKind`, `RaceFlag`, `SimSourceState`), `ISimDataSource.cs`.
- `src/PitChief.SimHub/` — `SimHubParser.cs`, `SimHubRateDetector.cs`, `SimHubSource.cs`, `PitChief.SimHub.csproj`.
- `src/PitChief.Bridge/State/SessionTracker.cs`; `src/PitChief.Bridge/Spotter/` (przeniesione `SharedMemoryReader`, `RadioLog`, `CrewChiefSharedSnapshot`, `SpotterLaunchStep`).
- `src/PitChief.Core/AcCrewChiefExCheck.cs`.
- `src/PitChief.UI/Components/SimHubBanner.razor`.
- `tests/PitChief.Tests/Fixtures/SimHub/` — pojedyncze odpowiedzi API (`ac-*.json`, `lmu-*.json`) i przycięte nagrania (`ac-*.pcrec.gz`, `lmu-*.pcrec.gz`).
- `docs/superpowers/spikes/2026-11-xx-simhub-api.md` — wyniki kroku 0.

**Usuwane:** `src/PitChief.Bridge/Mqtt/*`, `Telemetry/TelemetryMessage*.cs`, `Telemetry/TelemetryFrame.cs`, `Config/TelemetryChannels.cs`, `Config/MqttConfigWriter.cs`, `Config/BridgeLaunchStep.cs`, `Diagnostics/TelemetryWatch.cs`, testy tych klas, `Fixtures/Mqtt/`, `Fixtures/Recordings/monza-3laps.pcrec`, `TestSupport/MonzaRecording.cs` (zastąpiony).

**Zmieniane główne:** `Bridge/State/RaceState.cs`, `RaceStateBuilder.cs`, `FuelStrategy.cs`, `BridgeService.cs`, `IBridgeInput.cs`, `Recording/*`; `Telemetry/Laps/LapRecorder.cs`, `LapResampler.cs`, `Analysis/CornerDetector.cs`, `Live/TelemetryService.cs`; `Core/AppSettings.cs`; `Host/CompositionRoot.cs`; `UI/TelemetryBridge.cs`, `DiagnosticsMonitor.cs`, `Layout/SidebarStatus.razor`, `Pages/Live.razor`, `Pages/Diagnostics.razor`, `Pages/WaitingForTelemetry.razor`, `Pages/Onboarding.razor`, `Components/PitChiefSection.razor`; `Settings` → `ProfileLaunchStep`/`ManagedKeys`.

---

### Task 1: Krok 0 — narzędzie nagrywające i nagrania z AC i LMU (z użytkownikiem)

**Files:**
- Create: `tools/SimHubCapture/SimHubCapture.csproj` (`net10.0-windows`, Exe, referencja do `PitChief.Bridge` dla `RecordedEvent`), `tools/SimHubCapture/Program.cs`; dodaj do `PitChief.sln`
- Modify: `src/PitChief.Bridge/Recording/RecordedEvent.cs` — `public const string SimHubKind = "simhub";`
- Create: `docs/superpowers/spikes/2026-11-xx-simhub-api.md`; `tests/PitChief.Tests/Fixtures/SimHub/{ac,lmu}-{track,pits,menu}.json`

**Interfaces:**
- Produces: format nagrania = linie `RecordedEvent` (JSON per linia, jak dziś `.pcrec`) z `Kind = "simhub"`, `Topic = null`, `Payload` = surowe ciało odpowiedzi `/api/GetGamedata`, `TimeMs` = ms od startu nagrania. Ten sam format zapisze `SessionRecorder` (Task 6).
- Produces: dokument wyników z odpowiedziami na pytania specu §2.3 i **mapą pól**: dla każdego pola z §3 specu ścieżka JSON i format (np. czasy jako `"hh:mm:ss.fffffff"` czy liczba), wartości dla AC i LMU.

- [ ] **Step 1: Napisz narzędzie.** `SimHubCapture capture --url http://127.0.0.1:8888 --seconds 360 --out <plik.pcrec>`: pętla GET `/api/GetGamedata` tak szybko, jak przychodzą odpowiedzi (jedno zapytanie w locie), każda odpowiedź → linia `RecordedEvent`; co 5 s na konsolę: liczba zapytań/s, liczba różnych `PacketTime`/s (pole znajdź w JSON wyszukując klucz `PacketTime` na dowolnej głębokości), średni rozmiar i czas odpowiedzi. Na końcu jednorazowo zapisuje obok `…-leaderboard.json` (`/api/GetLeaderboarddata`). `SimHubCapture snapshot --url … --out <plik.json>` zapisuje jedną odpowiedź sformatowaną.
- [ ] **Step 2: Build.** Run: `dotnet build tools/SimHubCapture` → Expected: 0 ostrzeżeń.
- [ ] **Step 3: STOP — sesja z użytkownikiem.** Poproś o: uruchomienie SimHub; AC przez Content Managera w trybie „Official” albo „AppId”, Monza z ≥ 5 autami AI, wyjazd z boksu i ≥ 3 pełne okrążenia, potem wjazd do boksu; potem to samo w LMU (dowolny tor, AI). W trakcie uruchom `capture` dla każdej gry do `%LOCALAPPDATA%\PitChief\recordings\simhub-{ac,lmu}.pcrec` oraz `snapshot` trzy razy na grę: na torze, w boksie, w menu.
- [ ] **Step 4: Spisz wyniki** w `docs/superpowers/spikes/2026-11-xx-simhub-api.md`: odpowiedzi na §2.3 (kształt JSON, `Opponents[].Coordinates` i sektory rywali w AC i LMU, rozmiar, czas odpowiedzi, **faktyczna częstotliwość na licencji Free**), mapa pól, pola gracza nieobecne w danych, to, jak wygląda odpowiedź w menu (stan „brak gry”), czy API zdradza wersję SimHub.
- [ ] **Step 5: Bramka.** Jeśli w AC albo LMU `Opponents` nie mają współrzędnych **i** żaden inny endpoint ich nie daje — STOP, przedstaw użytkownikowi wynik i zapytaj o wtyczkę SDK (spec D1). Jeśli częstotliwość lub kształt danych przeczy założeniom tego planu — zapisz `Ruling:` w ledgerze i dostosuj Task 3–4 przed ich startem.
- [ ] **Step 6: Commit** `test: SimHub API capture tool and step 0 findings` (narzędzie, `RecordedEvent.SimHubKind`, dokument, sześć plików `Fixtures/SimHub/*.json`; surowych `.pcrec` nie commitujemy)

---

### Task 2: Neutralny model danych (`PitChief.Core.Race`)

**Files:**
- Create: `src/PitChief.Core/Race/{SessionInfo,PlayerTelemetry,DriverState,SectorTimes,SimSnapshot,RaceEnums,ISimDataSource}.cs`
- Test: `tests/PitChief.Tests/Core/RaceModelTests.cs`

**Interfaces:**
- Produces (wszystkie `sealed record`, pola `init`, nullable gdy gra może nie podać):
  - `enum SessionKind { Unknown, Practice, Qualifying, Race, Other }`; `enum RaceFlag { None, Green, Yellow, Blue, White, Black, Orange, Chequered }`; `enum SimSourceState { Unavailable, NoGame, Live, FormatChanged }`
  - `SectorTimes(double? S1, double? S2, double? S3)` + `double? Total` (suma, gdy wszystkie trzy znane) + `static SectorTimes Empty`
  - `SessionInfo`: `string Game`, `string TrackId`, `string TrackName`, `double? TrackLength` (m), `SessionKind Kind`, `string SessionTypeName`, `double? TimeLeft` (s), `int? TotalLaps`, `RaceFlag Flag`, `int? SectorCount`, `bool Restarted`
  - `PlayerTelemetry`: `string? Name`, `string? CarModel`, `string? CarClass`, `double? Throttle`, `Brake`, `Clutch` (0–1), `int? Gear` (−1 wsteczny, 0 luz), `double? Rpm`, `SpeedMs`, `LapDistance` (m), `X`, `Z`, `int? CurrentLap`, `int? CompletedLaps`, `int? Position`, `double? CurrentLapTime`, `LastLapTime`, `BestLapTime` (s), `bool? LapValid`, `double? Fuel`, `FuelCapacity`, `bool? InPitLane`, `double? GapAhead`, `GapBehind` (s), `SectorTimes CurrentSectors`, `LastSectors`, `BestSectors`, `TyreReadings? Tyres`; `TyreReadings(double?[] Temperature, double?[] Pressure, double?[] Wear)` (kolejność FL, FR, RL, RR)
  - `DriverState`: `string Key`, `string Name`, `string? Number`, `string? Car`, `string? CarClass`, `bool IsPlayer`, `int? Position`, `ClassPosition`, `StartPosition`, `int? Lap`, `double? LapDistance`, `X`, `Z`, `SpeedMs`, `SectorTimes CurrentSectors`, `LastSectors`, `BestSectors`, `double? LastLap`, `BestLap`, `GapToLeader`, `GapToPlayer`, `int? LapsDown`, `bool InPit`, `InPitLane`, `int? PitStops`, `string? Tyre`, `bool Connected`, `bool Finished`
  - `SimSnapshot(DateTimeOffset ReceivedAt, DateTime? PacketTime, SessionInfo Session, PlayerTelemetry? Player, IReadOnlyList<DriverState> Drivers)`
  - `interface ISimDataSource : IAsyncDisposable { SimSourceState State { get; } double? UpdateHz { get; } TimeSpan? LastLatency { get; } event Action<SimSnapshot>? Snapshot; event Action? StateChanged; Task StartAsync(CancellationToken ct); }`
- `DriverState.Key` i wybór gracza ustala parser (Task 3), nie model.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Sector_total_needs_all_three() { Assert.Equal(90.0, new SectorTimes(30, 30, 30).Total); Assert.Null(new SectorTimes(30, null, 30).Total); }
[Fact] public void Empty_sectors_have_no_values() => Assert.Equal(new SectorTimes(null, null, null), SectorTimes.Empty);
```

- [ ] **Step 2: Run, expect FAIL (brak typów).** **Step 3: Implement.** **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `feat: game-neutral race model`

---

### Task 3: Parser odpowiedzi SimHub

**Files:**
- Create: `src/PitChief.SimHub/PitChief.SimHub.csproj` (referencja: `PitChief.Core`; `InternalsVisibleTo PitChief.Tests`), `SimHubParser.cs`; dodaj projekt do `PitChief.sln` i referencję w `tests/PitChief.Tests/PitChief.Tests.csproj`
- Test: `tests/PitChief.Tests/SimHub/SimHubParserTests.cs`

**Interfaces:**
- Consumes: mapa pól z dokumentu Task 1; model z Task 2.
- Produces:
  - `enum SimHubParseKind { Live, NoGame, Unrecognized }`
  - `sealed record SimHubParseResult(SimHubParseKind Kind, SimSnapshot? Snapshot)`
  - `static class SimHubParser { SimHubParseResult Parse(string json, DateTimeOffset receivedAt); }` — `NoGame`: odpowiedź poprawna, ale bez danych gry (kształt z fixture `*-menu.json`); `Unrecognized`: brak kluczowych pól (gra/tor/`PacketTime`) albo zły JSON; nigdy wyjątek.
- Reguły: `DriverState.Key` = `Id` z gry, gdy niepusty; inaczej `"{Name}#{CarNumber}"`; przy kolizji kluczy dopisz `~2`, `~3` w kolejności listy. Gracz: wpis z `IsPlayer == true`; gdy żadnego — wpis o nazwie równej `PlayerName`; gdy i tego brak — gracz nie ma `DriverState` (Snapshot.Player dalej z danych gracza). `LapDistance` = `TrackPositionPercent × TrackLength` (gracz: `TrackPositionMeters`, gdy jest). `X`/`Z` = elementy 0 i 2 tablicy współrzędnych. `SessionKind` z `SessionTypeName` (bez wielkości liter: zawiera „PRACT”/„TRAIN” → Practice, „QUAL” → Qualifying, „RACE” → Race, pusty → Unknown, reszta → Other). `RaceFlag` z pól `Flag_*` (priorytet: Chequered, Black, Blue, Yellow, White, Orange, Green). `GapAhead`/`GapBehind` gracza = `|GapToPlayer|` kierowcy z pozycją gracza −1 / +1. Czasy w formacie z dokumentu Task 1 → sekundy; czas zero albo ujemny → `null`.

- [ ] **Step 1: Write failing tests** (wartości oczekiwane odczytaj z fixtures i wpisz literalnie):

```csharp
[Fact] public void Ac_track_snapshot_has_session_player_and_field()
{
    var r = SimHubParser.Parse(Fixture("ac-track.json"), At);
    Assert.Equal(SimHubParseKind.Live, r.Kind);
    var s = r.Snapshot!;
    Assert.Equal(/* gra z fixture */, s.Session.Game); Assert.Equal(/* tor */, s.Session.TrackId);
    Assert.True(s.Session.TrackLength > 1000);
    Assert.NotNull(s.Player!.Throttle); Assert.NotNull(s.Player.LapDistance);
    Assert.True(s.Drivers.Count >= 6); Assert.Single(s.Drivers, d => d.IsPlayer);
    Assert.All(s.Drivers, d => Assert.False(string.IsNullOrEmpty(d.Key)));
    Assert.Equal(s.Drivers.Count, s.Drivers.Select(d => d.Key).Distinct().Count());
}
[Fact] public void Lmu_track_snapshot_has_opponent_coordinates_and_sectors() { /* jak wyżej dla lmu-track.json + Assert.Contains(s.Drivers, d => d.X is not null && d.BestSectors.S1 is not null) */ }
[Fact] public void Pit_snapshot_marks_player_in_pit_lane() => Assert.True(Parse("ac-pits.json").Player!.InPitLane);
[Theory] [InlineData("ac-menu.json")] [InlineData("lmu-menu.json")]
public void Menu_snapshot_is_no_game(string f) => Assert.Equal(SimHubParseKind.NoGame, SimHubParser.Parse(Fixture(f), At).Kind);
[Theory] [InlineData("")] [InlineData("not json")] [InlineData("{}")] [InlineData("[1,2]")]
public void Garbage_is_unrecognized(string json) => Assert.Equal(SimHubParseKind.Unrecognized, SimHubParser.Parse(json, At).Kind);
[Fact] public void Wrong_field_types_become_null()   // podmień w ac-track.json Throttle na "x", Position na {} (JsonNode) i sparsuj
[Fact] public void Duplicate_names_get_unique_keys()   // dwa wpisy Opponents z tym samym Name/CarNumber i pustym Id → klucze "N#7" i "N#7~2"
[Fact] public void Player_found_by_name_when_flag_missing()   // usuń IsPlayer ze wszystkich wpisów → gracz po PlayerName
[Fact] public void Player_gaps_come_from_neighbours()   // gracz P3, P2 GapToPlayer −1.2, P4 GapToPlayer 0.8 → GapAhead 1.2, GapBehind 0.8
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** na `JsonDocument`/`JsonElement` (bez deserializacji do klas — tolerancja na zmiany formatu). **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `feat: SimHub game data parser`

---

### Task 4: Źródło `SimHubSource` — odpytywanie, częstotliwość, stany

**Files:**
- Create: `src/PitChief.SimHub/SimHubRateDetector.cs`, `SimHubSource.cs`
- Test: `tests/PitChief.Tests/SimHub/SimHubRateDetectorTests.cs`, `SimHubSourceTests.cs`; fake: `tests/PitChief.Tests/Fakes/FakeSimHubHandler.cs` (`HttpMessageHandler` z kolejką odpowiedzi, opóźnieniem i licznikiem równoległych zapytań)

**Interfaces:**
- Consumes: `SimHubParser` (Task 3), `ISimDataSource` (Task 2), `IClock`.
- Produces:
  - `SimHubRateDetector(IClock clock)`: `bool Observe(DateTime packetTime)` (false = duplikat poprzedniego `PacketTime`), `double? Hz` (wg Global Constraints; null przed 3 różnymi pakietami)
  - `SimHubSource(HttpClient http, Func<Uri> address, IClock clock, ILogger<SimHubSource> logger, Func<TimeSpan, CancellationToken, Task>? delay = null) : ISimDataSource` — `delay` to szew testowy (domyślnie `Task.Delay`)
  - Stany: brak odpowiedzi/błąd HTTP/timeout 1 s → `Unavailable`; `NoGame` z parsera → `NoGame`; `Live` → `Live`; `Unrecognized` przy wcześniejszym `Live` w tej samej grze przez ≥ 5 s → `FormatChanged`. `Snapshot` tylko dla nowego `PacketTime`. `StateChanged` przy każdej zmianie stanu.
  - `internal Task PollOnceAsync(CancellationToken ct)` — jeden cykl (testy wołają bezpośrednio).

- [ ] **Step 1: Write failing tests**

```csharp
// Rate detector
[Fact] public void Ten_hz_packets_give_10() { /* 30 pakietów co 100 ms (FakeClock + PacketTime) */ Assert.Equal(10, d.Hz); }
[Fact] public void Sixty_hz_snaps_to_60() { /* odstępy 16/17 ms */ Assert.Equal(60, d.Hz); }
[Fact] public void Repeated_packet_time_is_a_duplicate() { Assert.True(d.Observe(t)); Assert.False(d.Observe(t)); }
// Source
[Fact] public async Task Live_response_raises_snapshot_once_per_packet()   // ta sama odpowiedź 2× → 1 zdarzenie
[Fact] public async Task Refused_connection_is_unavailable_and_retries_every_2_s()   // handler rzuca HttpRequestException; zapisane opóźnienie == 2 s
[Fact] public async Task Slow_response_never_overlaps()   // odpowiedź 1,5 s przy interwale 50 ms → handler.MaxConcurrent == 1   (Review Focus 5)
[Fact] public async Task Interval_follows_detected_rate()   // po 10 Hz → opóźnienie ≈ 66,7 ms; po 60 Hz → ≈ 11,1 ms
[Fact] public async Task Simhub_closing_mid_session_goes_unavailable_then_recovers()   // Live → wyjątek → Unavailable → Live   (Review Focus 1)
[Fact] public async Task Missing_fields_for_5_s_while_live_is_format_changed()
[Fact] public async Task Menu_response_is_no_game()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `feat: SimHub polling source with rate detection`

---

### Task 5: Stan wyścigu na nowym modelu (`RaceState`, budowniczy, sesje, paliwo)

**Files:**
- Modify: `src/PitChief.Bridge/State/RaceState.cs`, `RaceStateBuilder.cs`, `FuelStrategy.cs`
- Create: `src/PitChief.Bridge/State/SessionTracker.cs`
- Modify: `src/PitChief.Bridge/Telemetry/SessionKey.cs` — komentarz (już nie z tematu MQTT; pola bez zmian)
- Test: `tests/PitChief.Tests/Bridge/RaceStateBuilderTests.cs`, `FuelStrategyTests.cs` (przepisane), `SessionTrackerTests.cs`

**Interfaces:**
- Consumes: `SimSnapshot` (Task 2).
- Produces:
  - `RaceState(SessionKey? Session, SessionInfo? Info, PlayerTelemetry? Player, IReadOnlyList<DriverState> Drivers, FuelEstimate Fuel, DateTimeOffset? LastTelemetryAt, CrewChiefSharedSnapshot? CrewChief, bool InSession)`; `Empty` z pustą listą. Właściwość `Frame` znika (konsumenci przechodzą na `Player`/`Info` w Task 7 i Task 10).
  - `SessionTracker(IClock clock)`: `SessionKey Track(SimSnapshot s)` — `SessionKey(Driver: Player?.Name ?? "", SessionStartUnix: czas pierwszego snapshotu sesji, Game: Session.Game, Track: Session.TrackId, Car: Player?.CarModel ?? "", SessionType: Session.SessionTypeName)`; nowa sesja (nowy `SessionStartUnix`), gdy zmienia się gra/tor/auto/typ sesji, `Session.Restarted` albo `Player.CurrentLapTime` spada o > 1 s przy tym samym `CurrentLap` równym 0 lub 1; `void Reset()`.
  - `RaceStateBuilder(IClock clock, FuelStrategy fuel, SessionTracker sessions)`: `RaceState Apply(SimSnapshot s)` (nowa sesja → `fuel.Reset()`), `Apply(CrewChiefSharedSnapshot)` bez zmian, `Reset()`, `Current`.
  - `FuelStrategy.OnFrame(PlayerTelemetry p, SessionInfo s)`, `FuelEstimate Estimate(PlayerTelemetry p, SessionInfo s)` — ta sama logika, pola: `Fuel`, `FuelCapacity`, `CurrentLap`, `CompletedLaps`, `InPitLane`, `LastLapTime`, `s.TotalLaps`, `s.TimeLeft`.

- [ ] **Step 1: Write failing tests** — przenieś istniejące przypadki `FuelStrategyTests`/`RaceStateBuilderTests` na nowe typy (te same liczby) i dopisz:

```csharp
[Fact] public void Drivers_are_carried_into_the_state()
[Fact] public void Session_restart_flag_starts_a_new_session_and_resets_fuel()   // Review Focus 2
[Fact] public void Lap_time_going_back_on_lap_one_is_a_new_session()
[Fact] public void Switching_game_is_a_new_session_with_new_track_length()   // AC Monza → LMU: inny SessionKey, Info.TrackLength z nowej gry   (Review Focus 4)
[Fact] public void Same_session_keeps_its_start_time()
[Fact] public void In_session_turns_false_two_seconds_after_the_last_snapshot()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement** (nowe typy i przeciążenia obok starych — patrz uwaga niżej). **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: race state with the whole field from SimHub snapshots`

> **Uwaga o kolejności:** stara ścieżka zostaje, dopóki ma konsumentów, żeby każdy commit się kompilował i miał zielone testy. Task 5 dodaje nowe typy i przeciążenia **obok** starych (`RaceState` dostaje nowe pola; `Frame` i `Apply(TelemetryMessage)` zostają, `Frame` oznaczone `[Obsolete]`). Task 6 dodaje wejście SimHub obok MQTT. Task 7 przenosi telemetrię na SimHub i zastępuje testy oparte na nagraniu MQTT. Task 9 usuwa całą ścieżkę MQTT. Task 10 usuwa `Frame`/`TelemetryFrame` razem z ostatnim konsumentem (strona Na żywo). Każdy commit kompiluje się i ma zielony zestaw testów. `[Obsolete]` z `TreatWarningsAsErrors` → dodaj `#pragma warning disable CS0618` tylko w miejscach jeszcze nieprzeniesionych i usuń je razem z nimi; po Task 10 `grep -r "CS0618\|TelemetryFrame" src tests` ma zwracać pusto.

---

### Task 6: Bridge na SimHub — wejście, nagrywanie, odtwarzanie

**Files:**
- Modify: `src/PitChief.Bridge/IBridgeInput.cs`, `BridgeService.cs`, `Recording/SessionRecorder.cs`, `SessionReplayer.cs`, `RecordedEvent.cs`, `PitChief.Bridge.csproj` (dodaj referencję `PitChief.SimHub`), `src/PitChief.Host/CompositionRoot.cs` i `tests/PitChief.Tests/UI/UiTestContext.cs` (przekazanie źródła; w testach `FakeSimDataSource : ISimDataSource` w `Fakes/`)
- Move: `SharedMemory/*`, `CrewChiefSdk/*` → `src/PitChief.Bridge/Spotter/` (przestrzeń `PitChief.Bridge.Spotter`)
- Test: `tests/PitChief.Tests/Bridge/BridgeServiceTests.cs`, `RecordingTests.cs`, `BridgeReplayTests.cs` (przepisane)

**Interfaces:**
- Consumes: `ISimDataSource`, `SimHubParser` (Task 3–4), `RaceStateBuilder.Apply(SimSnapshot)` (Task 5).
- Produces:
  - `IBridgeInput` dostaje `void OnSimHub(string json, DateTimeOffset receivedAt)` (`OnMqtt` zostaje do Task 9). Bridge parsuje sam (żeby nagrania i odtwarzanie szły tą samą drogą co dane na żywo).
  - `ISimDataSource` dostaje dodatkowo `event Action<string, DateTimeOffset>? RawResponse` (surowe ciało każdej odpowiedzi `Live`) — dopisz do interfejsu i `SimHubSource` w tym tasku.
  - `BridgeService` dostaje parametr `ISimDataSource source` (subskrybuje `RawResponse` → `OnSimHub`; startuje źródło w `StartAsync`); `BridgeStats` dostaje `double SnapshotsPerSecond`, `long SnapshotsTotal`, `DateTimeOffset? LastSnapshotAt`, `long ParseFailures` (pola MQTT zostają do Task 9); `SimSourceState SourceState`, `double? SourceHz`, `TimeSpan? SourceLatency` (przekazane ze źródła); heartbeat CrewChief z pamięci współdzielonej bez zmian.
  - Nagranie: `RecordedEvent` z `Kind = "simhub"` (payload = surowy JSON) obok `"mqtt"` i `"shm"`; `SessionReplayer.ReplayAsync` czyta `.pcrec` i `.pcrec.gz` (GZip po rozszerzeniu) i zwraca `ReplayResult(int Events, int SkippedLegacy)` (zmiana typu zwracanego z `int`; `SkippedLegacy` = 0 do Task 9).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Simhub_response_becomes_race_state_with_drivers()   // OnSimHub(fixture ac-track.json) → Current.Drivers.Count == liczba z fixture
[Fact] public async Task Unparseable_response_counts_a_failure_and_keeps_state()
[Fact] public async Task Recording_round_trips_simhub_and_shm_events()
[Fact] public async Task Gzip_recording_replays()
[Fact] public async Task Source_state_and_hz_are_exposed()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: bridge fed by SimHub snapshots`

---

### Task 7: Okrążenia i delta na `PlayerTelemetry` + nagranie testowe

**Files:**
- Modify: `src/PitChief.Telemetry/Laps/LapRecorder.cs`, `Live/TelemetryService.cs`, `PitChief.Telemetry.csproj` (referencja `PitChief.Core` wystarcza dla modelu; `Bridge` zostaje dla `IRaceStateStream`/`SessionKey`)
- Modify: `tools/SimHubCapture/Program.cs` — komenda `prune --in <raw.pcrec> --out <fixture.pcrec.gz> [--from-s N --to-s M]`: zostawia w każdym JSON tylko pola, które czyta `SimHubParser` (lista pól wystawiona jako `SimHubParser.UsedPaths : IReadOnlyList<string>`), gzip.
- Create: `tests/PitChief.Tests/Fixtures/SimHub/ac-3laps.pcrec.gz`, `lmu-laps.pcrec.gz` (z nagrań Task 1, przycięte); csproj testów kopiuje `Fixtures\**\*.gz`
- Replace: `tests/PitChief.Tests/TestSupport/MonzaRecording.cs` → `SimHubRecording.cs`; usuń `Fixtures/Recordings/monza-3laps.pcrec` i testy, które z niego korzystały (`ReplayAsync(string fixture) -> (IReadOnlyList<RecordedLap> Laps, int Events)`)
- Test: `LapRecorderTests.cs`, `TelemetryServiceTests.cs`, `TelemetryPipelineTests.cs` (przepisane)

**Interfaces:**
- Consumes: `RaceState.Player/Info/Session` (Task 5), nagrania (Task 6 format).
- Produces: `LapRecorder.OnSample(SessionKey session, PlayerTelemetry p) -> RecordedLap?` (zastępuje `OnFrame`; `LapSample` z pól `LapDistance`, `CurrentLapTime`, `SpeedMs`, `Throttle`, `Brake`, `Gear`, `X`, `Z`, `InPitLane`; `Steering` = null — SimHub nie podaje); `knownTrackLength` z `RaceState.Info.TrackLength`; `TelemetryService` czyta `state.Player`/`state.Info`. `SimHubParser.UsedPaths`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Ac_recording_gives_three_full_laps_with_plausible_times()   // liczba i czasy okrążeń zgodne z ekranem gry zanotowanym w dokumencie Task 1 (± 0,1 s)
[Fact] public async Task Lmu_recording_gives_full_laps()
[Fact] public void Source_dropping_mid_lap_discards_the_lap_in_progress()   // przerwa > 2 s w danych → okrążenie nie zapisane jako pełne   (Review Focus 1)
[Fact] public void Restart_does_not_glue_two_sessions()   // Review Focus 2
[Fact] public async Task Pipeline_stores_laps_and_delta_runs_on_simhub_recording()   // odpowiednik dzisiejszego testu Monza
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement + `prune` + fixtures.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: laps and live delta from SimHub player telemetry`

---

### Task 8: Analiza niezależna od częstotliwości próbek

**Files:**
- Modify: `src/PitChief.Telemetry/Laps/LapResampler.cs`, `Analysis/CornerDetector.cs`, `Analysis/LapAnalyzer.cs` (przekazanie gęstości), `Laps/RecordedLap.cs` (pole `double SampleSpacingM` = mediana odległości kolejnych próbek)
- Test: `tests/PitChief.Tests/Telemetry/RateIndependenceTests.cs`

**Interfaces:**
- Produces: `CornerDetector` liczy okno wygładzania i minimalną długość zakrętu w metrach (`max(stała dzisiejsza, 3 × SampleSpacingM)`); `LapResampler` interpoluje liniowo i nie tworzy ekstremów prędkości między próbkami oddalonymi o > 2 × spacing.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Same_corners_at_10_and_60_hz()   // okrążenie z ac-3laps (60 Hz lub najwyższa dostępna) i to samo przerzedzone do 10 Hz → te same numery zakrętów, apeksy ± 25 m
[Fact] public void No_phantom_corners_from_sparse_samples()   // prosta 1 km próbkowana co 7 m z szumem prędkości ±2 km/h → 0 zakrętów
```

Jeśli nagrania z Task 1 mają tylko 10 Hz: zrób wersję „60 Hz” interpolując nagranie tylko w tym teście i zapisz `Ruling:` w ledgerze.

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; full suite green.**
- [ ] **Step 5: Commit** `feat: corner analysis independent of sample rate`

---

### Task 9: Usunięcie MQTT, spotter, kompozycja i ustawienia

**Files:**
- Create: `src/PitChief.Bridge/Spotter/SpotterLaunchStep.cs`
- Delete: `src/PitChief.Bridge/Config/BridgeLaunchStep.cs`, `MqttConfigWriter.cs`, `TelemetryChannels.cs`, `Mqtt/*`, `Telemetry/TelemetryMessage.cs`, `TelemetryMessageParser.cs`, `Diagnostics/TelemetryWatch.cs`, `IBridgeInput.OnMqtt`, `RaceStateBuilder.Apply(TelemetryMessage)`, pola MQTT w `BridgeStats` (+ ich testy i `tests/PitChief.Tests/Fixtures/Mqtt/`); pakiety `MQTTnet`, `MQTTnet.Server` z `PitChief.Bridge.csproj`
- Modify: `src/PitChief.Bridge/Recording/SessionReplayer.cs` — zdarzenia `"mqtt"` ze starych nagrań pomijane i liczone w `SkippedLegacy`
- Modify: `src/PitChief.UI/TelemetryBridge.cs` — bez brokera i bez `SendRadioCheckAsync` (Ruling z góry: test radiowy przez MQTT znika razem z brokerem; przycisk w Diagnostyce usuwa Task 10, do tego czasu jest zablokowany przez `BrokerRunning == false`)
- Modify: `src/PitChief.Core/AppSettings.cs` (`BrokerPort` i `DriverTopicName` usunięte; `string SimHubAddress = "http://127.0.0.1:8888"`; `Equals`/`GetHashCode` zaktualizowane), `src/PitChief.Host/CompositionRoot.cs`, `src/PitChief.Settings` — miejsce, które składa listę kluczy zarządzanych z `BridgeLaunchStep.ManagedKeys` (podmień na `SpotterLaunchStep.ManagedKeys`), `tests/PitChief.Tests/UI/UiTestContext.cs`
- Test: `tests/PitChief.Tests/Bridge/SpotterLaunchStepTests.cs`, `Core/AppSettingsStoreTests.cs`, `Settings/SchemaContentTests.cs` (klucze zarządzane)

**Interfaces:**
- Produces:
  - `SpotterLaunchStep(ProfileStore profiles) : IPreLaunchStep`, `Order = 10`, ustawia `enable_shared_memory = true`, `enable_mqtt_telemetry = false`; `ManagedKeys = ["enable_shared_memory", "enable_mqtt_telemetry"]` (`mqtt_topic_drivername`, `update_interval` wracają do edycji w Ustawieniach).
  - Kompozycja: `HttpClient` dla SimHub osobny (timeout 1 s), `SimHubSource` jako `ISimDataSource`, `BridgeService` bez brokera; supervisor dostaje `SpotterLaunchStep` zawsze (już nie zależy od brokera); heartbeat z `BridgeService` jak dziś.
  - Stary `pitchief.json` z `BrokerPort`/`DriverTopicName` wczytuje się bez błędu (pola ignorowane).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public async Task Spotter_step_enables_shared_memory_and_disables_mqtt()
[Fact] public async Task Legacy_mqtt_events_are_skipped_and_counted()
[Fact] public void Old_settings_file_with_broker_port_still_loads()
[Fact] public void Simhub_address_round_trips()
[Fact] public void Driver_topic_and_update_interval_are_editable_again()
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement.** **Step 4: Run, expect PASS; `dotnet build src/PitChief.Host -p:OutDir=<scratch>/hostbuild/` 0 ostrzeżeń; full suite green.**
- [ ] **Step 5: Commit** `feat: MQTT path removed; CrewChief only as spotter; SimHub address setting`

---

### Task 10: Interfejs na nowym źródle

**Files:**
- Modify: `src/PitChief.UI/TelemetryBridge.cs` (`SimHubState`, `SimHubHz`, `SimHubLatency`), `DiagnosticsMonitor.cs` (`DiagnosticsReading`: usuń pola MQTT/brokera; dodaj `SimSourceState SimHub`, `double? SimHubHz`, `TimeSpan? SimHubLatency`, `string? SimHubGame`, `int DriverCount`, `bool? AcCrewChiefExActive`, `long ParseFailures`; `WaitingForTelemetry` = SimHub `NoGame` albo `Unavailable` przy działającym CrewChief lub otwartej stronie Na żywo), `Layout/SidebarStatus.razor` (wiersz „SimHub” ze stanem i Hz zamiast MQTT i brokera), `Pages/Diagnostics.razor` (karta SimHub zamiast MQTT; bez przycisku testu radiowego; komunikat o pominiętych starych nagraniach), `Pages/WaitingForTelemetry.razor` (lista kontrolna: SimHub uruchomiony, adres, dla AC aplikacja CrewChiefEx, tryb startu CM, administrator), `Pages/Live.razor` (pola z `Player`/`Info`; flaga z `RaceFlag`), `Pages/Onboarding.razor` (krok „SimHub”: sprawdzenie adresu, instrukcja; dalej można przejść bez SimHub), `Components/PitChiefSection.razor` (adres SimHub z walidacją `http://host:port` zamiast portu MQTT i nazwy kierowcy), `Layout/MainLayout.razor` (`<SimHubBanner />` nad treścią obok paska oczekujących zmian), `wwwroot/app.css` (klasy flag: usuń `flag-red`, `flag-red-yellow`, `flag-double-yellow`; dodaj `flag-orange`)
- Create: `src/PitChief.Core/AcCrewChiefExCheck.cs`, `src/PitChief.UI/Components/SimHubBanner.razor`
- Modify: `Resources/Strings.resx`, `Strings.pl.resx` (usuń nieużywane klucze MQTT/brokera/testu radiowego; nowe klucze PL+EN)
- Test: `tests/PitChief.Tests/UI/DiagnosticsPageTests.cs`, `DiagnosticsMonitorTests.cs`, `LivePageTests.cs`, `OnboardingTests.cs`, `SettingsExtrasTests.cs`, `SimHubBannerTests.cs`; `tests/PitChief.Tests/Core/AcCrewChiefExCheckTests.cs`

**Interfaces:**
- Produces: `static class AcCrewChiefExCheck { bool? IsActive(string pythonIniPath); string DefaultPythonIni(); }` — `[CREWCHIEFEX]` + `ACTIVE=1` (bez wielkości liter, spacje dozwolone) → true; sekcja bez `ACTIVE=1` → false; brak pliku → null.
- `SimHubBanner`: `Unavailable` → „Uruchom SimHub (adres …)”; `FormatChanged` → „API SimHub zmieniło format”; gra AC na torze, `DriverCount <= 1`, `AcCrewChiefExActive != true` → ostrzeżenie o CrewChiefEx; wykryte Hz < 30 → informacja „SimHub podaje N Hz — linie jazdy przybliżone” (tylko na Na żywo, Telemetrii i Diagnostyce). `NoGame` → bez paska (spec D5).

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Banner_asks_to_start_simhub_when_unavailable()
[Fact] public void Banner_is_silent_in_game_menu()
[Fact] public void Banner_warns_about_crewchiefex_in_ac_without_opponents()
[Fact] public void Low_rate_notice_shows_detected_hz()
[Fact] public void Diagnostics_shows_simhub_card_and_no_mqtt()
[Fact] public void Sidebar_shows_simhub_state_and_hz()
[Fact] public void Live_page_renders_from_player_telemetry()   // istniejące przypadki LivePageTests na nowym modelu
[Fact] public void Onboarding_simhub_step_checks_the_address()
[Fact] public void Pitchief_section_validates_simhub_address()   // "http://127.0.0.1:8888" ok; "8888", "ftp://x" błąd
[Theory] /* AcCrewChiefExCheck: aktywny, nieaktywny, brak sekcji, brak pliku, "active = 1" */
```

- [ ] **Step 2: Run, expect FAIL.** **Step 3: Implement; usuń `RaceState.Frame`, `TelemetryFrame` i wszystkie `#pragma warning disable CS0618`.** **Step 4: Run, expect PASS; `grep -rn "TelemetryFrame\|CS0618\|Mqtt\|Broker" src tests --include=*.cs --include=*.razor` → pusto; Host build 0 ostrzeżeń; full suite green.**
- [ ] **Step 5: Commit** `feat: UI on SimHub data; SimHub status, banner and onboarding step`

---

### Task 11: Test w grze z użytkownikiem i raport

**Files:**
- Create: `docs/superpowers/spikes/2026-11-xx-smoke-simhub-s1.md`

- [ ] **Step 1: Zbuduj i uruchom PitChief** (zamknij działającą instancję po uzgodnieniu z użytkownikiem).
- [ ] **Step 2: STOP — sesja z użytkownikiem**, kolejno:
  1. SimHub wyłączony → pasek „Uruchom SimHub”; włączenie SimHub → pasek znika, w menu gry brak pasków.
  2. AC (CM, „Official”), Monza z AI: Na żywo pokazuje delta, paliwo, pozycję i flagę; Diagnostyka: stan Live, Hz, liczba aut, gra; pasek boczny „SimHub”.
  3. 3 okrążenia → okrążenia na stronie Telemetria, analiza zakrętów sensowna (bez fałszywych zakrętów przy 10 Hz).
  4. CrewChief startuje z PitChief, mówi jako spotter, dziennik radia w Diagnostyce działa; w profilu `enable_mqtt_telemetry = false`.
  5. Zamknięcie SimHub w trakcie jazdy → pasek po ≤ 2 s; ponowne uruchomienie → dane wracają.
  6. LMU: punkty 2–3.
- [ ] **Step 3: Spisz raport** (tabela: sprawdzenie | wynik), commit `test: SimHub S1 smoke results`.
