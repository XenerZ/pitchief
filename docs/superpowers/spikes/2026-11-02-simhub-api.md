# Krok 0: API WWW SimHub — wyniki (2026-11-02)

Nagrania z jazdy użytkownika: AC (Monza 66 junior, Mazda MX5 Cup, 5 aut AI, wyścig 7 okr.) dwa razy, LMU (Circuit of the Americas, GT3, 17 aut AI, trening). SimHub z licencją Free, port 8888. Narzędzie `tools/SimHubCapture`. Surowe nagrania w `%LOCALAPPDATA%\PitChief\recordings\` (poza repo).

## Odpowiedzi na pytania specu §2.3

| Pytanie | Wynik |
|---|---|
| Częstotliwość na licencji Free | **10,0 Hz** (`PacketTime` zmienia się co 100 ms) w AC i LMU. Limit z D2 dotyczy więc też API. |
| Rozmiar i czas odpowiedzi | `GetGamedata`: ~18 KB (AC) / ~20–28 KB (LMU), ~1 ms. `GetLeaderboarddata`: ~57–81 KB przy 18 autach (LMU), ~10 KB przy 6 (AC). |
| Rywale w `GetGamedata` | **Brak.** `NewData` ma tylko `OpponentsCount`, bez listy `Opponents`. |
| Rywale gdzie indziej | `GET /api/GetLeaderboarddata` → `{ SectorsCount, Opponents[], OpponentsClassses, BestSessionSplits, ... }`. Tego używa strona diagnostyczna SimHub (`Web/diaglb.html`). W menu `Opponents: null`. |
| Współrzędne rywali | AC: tak (wszystkie auta). LMU: tak. |
| Sektory rywali | LMU: tak, po pierwszym pełnym okrążeniu. **AC: nie** (`LastLapSectorTimes: null`, `BestSectorSplits` puste). |
| Wersja SimHub w API | Brak. |

## Kształt odpowiedzi

**`GetGamedata`** (korzeń): `GameName` (`"AssettoCorsa"`, `"LMU"`, null przed wyborem gry), `GameRunning`, `GameInMenu`, `GamePaused`, `GameReplay`, `SessionId` (GUID, nowy przy każdej sesji), `SessionStartDate`, `NewData` (null w menu i bez gry).

**Stan „brak gry”:** `NewData == null` (AC i LMU w menu, także po wyjściu z toru).

**`NewData`** — pola używane przez PitChief:

| Model | Pole JSON | Format / uwagi |
|---|---|---|
| `PacketTime` | `PacketTime` | ISO 8601 z offsetem |
| Gra | korzeń `GameName` | |
| `TrackId` / `TrackName` | `TrackId` / `TrackName` (+ `TrackConfig`, `TrackIdWithConfig`) | AC: `ks_monza66`, konfiguracja `junior` osobno; LMU: `Circuit of the Americas` |
| `TrackLength` | `TrackLength` | metry |
| `SessionTypeName` | `SessionTypeName` | AC `"RACE"`, LMU `"Practice"` |
| `TimeLeft` | `SessionTimeLeft` | `"[-]hh:mm:ss.fffffff"`; ujemne w wyścigu na okrążenia (AC) → traktować jako brak |
| `TotalLaps` | `TotalLaps` | 0 = sesja na czas |
| Flaga | `Flag_Green/Yellow/Blue/White/Black/Orange/Checkered` | 0/1 |
| `SectorCount` | `SectorsCount` | może być null; pewniejsze z `GetLeaderboarddata.SectorsCount` |
| `Restarted` | `IsSessionRestart` | bool; dodatkowo zmiana `SessionId` |
| Gracz `Name` | `PlayerName` | |
| `CarModel` / `CarClass` | `CarModel` / `CarClass` | AC `CarClass` null |
| `Throttle` / `Brake` / `Clutch` | `Throttle` / `Brake` / `Clutch` | **0–100** (dzielić przez 100) |
| `Gear` | `Gear` | **tekst**: `"N"`, `"R"`, `"1"`… |
| `Rpm` | `Rpms` | |
| `SpeedMs` | `SpeedKmh` | km/h (÷ 3,6) |
| `LapDistance` | `TrackPositionMeters` / `TrackPositionPercent` | **LMU: często −1 / ujemne** — wtedy brać `TrackPositionPercent` wpisu gracza z `GetLeaderboarddata` × `TrackLength` |
| `X`, `Z` | `CarCoordinates[0]`, `[2]` | metry |
| `CurrentLap` / `CompletedLaps` | `CurrentLap` / `CompletedLaps` | |
| `Position` | `Position` | |
| `CurrentLapTime` / `LastLapTime` / `BestLapTime` | `CurrentLapTime` / `LastLapTime` / `BestLapTime` | `"hh:mm:ss.fffffff"`; `"00:00:00"` = brak |
| `LapValid` | `IsLapValid` | |
| `Fuel` / `FuelCapacity` | `Fuel` / `MaxFuel` | litry |
| `InPitLane` | `IsInPitLane` | **0/1 (int)** |
| Sektory gracza | `Sector1Time`, `Sector2Time`, `Sector{1..3}LastLapTime`, `Sector{1..3}BestLapTime` | per sektor, `"hh:mm:ss.fffffff"` |
| Opony | `TyreTemperature{FrontLeft…}`, `TyrePressure{…}`, `TyreWear{…}` | |

**`GetLeaderboarddata.Opponents[]`** (`DriverState`):

| Model | Pole JSON | AC | LMU |
|---|---|---|---|
| `Key` | `Id` (= nazwisko w obu grach) | ✓ | ✓ |
| `Name` / `Number` | `Name` / `CarNumber` | numer pusty | ✓ |
| `Car` / `CarClass` | `CarName` (LMU: `CarModelExtraInfo` = model) / `CarClass` | model w `CarName` | ✓ |
| `IsPlayer` | `IsPlayer` | ✓ | ✓ |
| `Position` / `ClassPosition` / `StartPosition` | `Position` / `PositionInClass` / `StartPosition` | ✓ | ✓ |
| `Lap` / `LapDistance` | `CurrentLap` / `TrackPositionPercent` × długość toru | ✓ | ✓ |
| `X`, `Z` | `Coordinates[0]`, `[2]` | ✓ | ✓ |
| `SpeedMs` | `Speed` (km/h) | **null** | ✓ |
| `LastLap` / `BestLap` | `LastLapTime` / `BestLapTime` | ✓ | ✓ |
| `LastSectors` | `LastLapSectorTimes.Data["1".."3"].SectorTimeMS` — **narastająco** (S1, S1+S2, okrążenie) | null | ✓ |
| `BestSectors` | `BestSectorSplits.Data["1".."3"].SplitTimeMS` — **pojedyncze sektory** | puste | ✓ |
| `CurrentSectors` | `CurrentLapSectorTimes.Data` (narastająco) | null | ✓ |
| `GapToLeader` / `GapToPlayer` | `GaptoLeader` / `GaptoPlayer` (s; ujemne = przed graczem) | lider null, do gracza ✓ | ✓ |
| `LapsDown` | `LapsToLeader` | | ✓ |
| `InPit` / `InPitLane` / `PitStops` | `IsCarInPit` / `IsCarInPitLane` / `PitCount` | ✓ | ✓ |
| `Tyre` | `FrontTyreCompound` | | ✓ |
| `Connected` / `Finished` | `IsConnected` / `DidNotFinish` | ✓ | ✓ |

## Czasy okrążeń do sprawdzenia rejestratora (Task 7)

- AC, nagranie 1 (`simhub-ac.pcrec.gz`): najlepsze 1:02.441 (S 23.607 / 18.897 / 19.937); CrewChief zanotował okrążenie 3 = 1:13.662 (nieważne).
- AC, nagranie 2 (`simhub-ac2.pcrec.gz` + `simhub-ac2-leaderboard.jsonl.gz`): okrążenia 1:16.150 i 1:02.285.
- LMU (`simhub-lmu.pcrec.gz` + `simhub-lmu-leaderboard.jsonl.gz`): jedno pełne okrążenie 2:27.852.

Pierwsze nagrania zapisywały oba endpointy osobnymi procesami (bez wspólnego zegara). Pary w fixtures dobrane po współrzędnych gracza (LMU identyczne, AC ±3 m). Od teraz `SimHubCapture capture` zapisuje `GetLeaderboarddata` zaraz po każdym nowym pakiecie (`RecordedEvent.SimHubLeaderboardKind = "simhub-lb"`).

## Inne ustalenia

- CrewChief milczał w LMU, bo profil `PitChief-Spike` miał `limit_available_games = 'ASSETTO_64BIT'` (CrewChief odrzucił `-game LMU`). W AC mówił, ale `messages_volume = 0` w jego `user.config` (PitChief nie zapisywał tego profilu). Poprawiony błąd PitChief: `messages_volume` był w schemacie liczbą całkowitą (commit `5fc9d2f`).

## Wpływ na plan S1

- `SimHubSource` odpytuje **dwa** endpointy: `GetGamedata` (każdy cykl) i `GetLeaderboarddata` (po każdym nowym pakiecie). Parser: `Parse(string gameData, string? leaderboard, DateTimeOffset receivedAt)`.
- Nagrania: dwa rodzaje zdarzeń, `simhub` i `simhub-lb`.
- AC bez sektorów i prędkości rywali — S2/S3 policzą je same (przecięcia granic sektorów z pozycji na torze; prędkość ze współrzędnych). W S1 pola zostają null.
- Pozycja gracza na torze w LMU z wpisu gracza w tabeli, gdy `TrackPositionPercent < 0`.
