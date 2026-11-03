# PitChief: dane z SimHub — przebudowa źródła danych i dane całego pola

- Data: 2026-11-02
- Status: zaakceptowany projekt, spec do review
- Uzupełnia: `docs/superpowers/specs/2026-10-30-pitchief-design.md` (§ źródła danych, Na żywo, Telemetria, Diagnostyka) i spec M4–M5. Tam, gdzie ten dokument mówi inaczej, obowiązuje ten dokument.
- Kontekst: obecny przepływ CrewChief MQTT → `PitChief.Bridge` (`MqttBrokerHost`, `TelemetryMessageParser`, `TelemetryFrame`, `RaceStateBuilder`) → `PitChief.Telemetry` (`LapRecorder`, `SqliteTelemetryStore`) → UI. SimHub zainstalowany w `D:\Programy\SimHub`, licencja Free, serwer WWW na porcie 8888 (logi SimHub).

## 1. Cel

Wszystkie dane o sesji, telemetria gracza i dane o **wszystkich kierowcach** pochodzą z SimHub, który obsługuje niemal każdą grę bez wtyczek do gier. Na tej podstawie PitChief daje wyniki na żywo, porównanie sektorów między kierowcami i porównanie linii jazdy. CrewChief zostaje wyłącznie jako spotter (uruchamianie, nadzór, dziennik radia), odcięty tak, żeby dało się go później usunąć bez ruszania reszty.

### Decyzje użytkownika

| Temat | Decyzja |
|---|---|
| Źródło danych | Wszystko z SimHub, także telemetria gracza (bez hybrydy z CrewChief). |
| Licencja SimHub | Działa z Free i z licencją; częstotliwość danych wykrywana automatycznie (to, czy Free ogranicza API do 10 Hz, mierzy krok 0 — §2.2 D2). |
| Połączenie | API WWW SimHub (bez wtyczki), świadomie nieudokumentowane (§2.2 D1). Źródło za interfejsem; wtyczka z oficjalnego SDK SimHub jako plan awaryjny. |
| AC: dane rywali | Wymagają włączonej aplikacji AC `CrewChiefEx` (§2.2 D3); PitChief to sprawdza i ostrzega. |
| CrewChief | Zostaje jako spotter; ścieżka telemetrii MQTT usunięta. |
| Gry docelowe | Assetto Corsa i Le Mans Ultimate (testy i dopracowanie). Inne gry: „działa, jeśli SimHub poda dane”. |
| Historia rywali | Zapisywana do bazy (okrążenia, sektory, linia jazdy z prędkością). |
| Linia jazdy | Mapa z dwiema liniami + prędkość po dystansie + różnica czasu. |
| SimHub nie działa | PitChief tylko informuje; sam go nie uruchamia. |

### Poza zakresem

Własna wtyczka SimHub, telefon (M6), overlay (M7), inżynier AI, usunięcie CrewChief jako spottera, gaz/hamulec rywali (SimHub ich nie podaje).

## 2. Źródło: API WWW SimHub

### 2.1 Co wiadomo (z `GameReaderCommon.dll` i `SimHub.Plugins.Web.dll` tej instalacji)

- Endpointy: `GET /api/GetGamedata` (pełny stan gry), `GET /api/GetLeaderboarddata`, `GET /api/GetProperty/{nazwa}`, `GET /api/GetSessionLapsHistory`.
- `StatusDataBase` (gracz i sesja): `Throttle`, `Brake`, `Clutch`, `Gear`, `Rpms`, `SpeedKmh`, `CarCoordinates`, `TrackPositionPercent`, `TrackLength`, `CurrentLap`, `CurrentLapTime`, `LastLapTime`, `BestLapTime`, `IsLapValid`, `Sector1Time`…`Sector3BestTime`, `CurrentSectorIndex`, `SectorsCount`, `Fuel`, `MaxFuel`, opony (temperatury, ciśnienia, zużycie), `IsInPitLane`, `Position`, `Flag_*`, `SessionTypeName`, `SessionTimeLeft`, `TotalLaps`, `RemainingLaps`, `TrackId`, `TrackName`, `CarModel`, `CarClass`, `PlayerName`, `PacketTime`, `IsSessionRestart`, `Opponents`.
- `Opponent` (każdy kierowca, także gracz z `IsPlayer`): `Id`, `Name`, `CarNumber`, `CarName`, `CarClass`, `Position`, `LivePosition`, `PositionInClass`, `StartPosition`, `CurrentLap`, `TrackPositionPercent`, `Coordinates`, `Speed`, `LastLapTime`, `BestLapTime`, `CurrentLapSectorTimes`, `LastLapSectorTimes`, `BestLapSectorTimes`, `BestSector1..3`, `GaptoLeader`, `GaptoPlayer`, `LapsToLeader`, `IsCarInPit`, `IsCarInPitLane`, `PitCount`, `LapValid`, `FrontTyreCompound`, `IsConnected`, `DidNotFinish`.

### 2.2 Ustalenia z dokumentacji SimHub (wiki `SHWotever/SimHub`, podręcznik, strona licencji; 2026-11-02)

| # | Ustalenie | Wpływ na projekt |
|---|---|---|
| D1 | API WWW (`/api/...`) **nie jest udokumentowane** ani w wiki, ani w podręczniku. Wiki opisuje serwer WWW tylko jako dostęp do dashboardów (`http://127.0.0.1:8888`, port zmieniany w ustawieniach SimHub; drugi port 8889). Jedyną udokumentowaną integracją jest **SDK wtyczek** (VS 2022, C#/WPF, przykłady w `<SimHub>\PluginSdk`), z ostrzeżeniem, że używanie nieudokumentowanych komponentów może się zepsuć po aktualizacji SimHub. | API zostaje źródłem podstawowym (zero instalacji), ale jako **nieudokumentowane**: parser tolerancyjny, test zgodności na nagraniach, w Diagnostyce wersja SimHub i komunikat „API SimHub zmieniło format”. Wtyczka SDK to udokumentowany plan awaryjny za tym samym `ISimDataSource`. |
| D2 | Strona licencji: licencja daje „do 60 FPS zamiast 10 FPS” **dla arduino, wyświetlaczy i shakerów**. Nie mówi, czy limit dotyczy danych gry i API WWW. | Założenie „Free = 10 Hz danych” jest **niepotwierdzone**. Krok 0 mierzy faktyczną częstotliwość API na licencji Free. Wykrywanie częstotliwości zostaje bez zmian, więc projekt działa w obu przypadkach. |
| D3 | AC: „Brak rywali na mapie i w tabeli → zainstaluj i włącz wtyczkę CrewChief w opcjach AC”. Dane rywali w AC SimHub bierze z aplikacji AC `CrewChiefEx`. U użytkownika: `Documents\Assetto Corsa\cfg\python.ini` ma `[CREWCHIEFEX] ACTIVE=1`. | Wymaganie dla AC: aplikacja `CrewChiefEx` włączona. PitChief sprawdza `python.ini` (Diagnostyka + pierwsze uruchomienie: ostrzeżenie „w AC brak rywali — włącz aplikację CrewChiefEx”). Przy przyszłym usunięciu CrewChief ta aplikacja AC musi zostać (jest niezależna od CrewChief.exe). |
| D4 | AC z Content Managerem: wspierane tylko tryby startu „Official”/„AppId”; CM uruchamia AC jako administrator, wtedy SimHub też musi działać jako administrator. Steam też bywa uruchamiany jako admin. | Diagnostyka i pierwsze uruchomienie: przy stanie „SimHub działa, gra nie wykryta” podpowiedź o trybie startu CM i uruchomieniu SimHub jako administrator. |
| D5 | Większość gier (w tym AC) SimHub rozpoznaje dopiero po wejściu na tor; w menu pokazuje grę jako rozłączoną. | Stan „Brak gry w SimHub” jest normalny w menu; komunikat neutralny, nie błąd. |
| D6 | SimHub nagrywa powtórki (`*.telemetry.json`) i odtwarza je z wiersza poleceń: `SimHubWPF.exe -startreplay <KodGry> "<plik bez .json>"`; `-switchgame <KodGry>` zmienia aktywną grę (kody = nazwy folderów w `<SimHub>\PluginsData`, np. `AssettoCorsa`, `LMU`). | Krok 0 i testy ręczne mogą używać powtórek SimHub zamiast jazdy (to samo API, powtarzalne dane). PitChief nie steruje SimHub z wiersza poleceń (decyzja: tylko informuje). |
| D7 | Na tej instalacji SimHub ma dodatki dla LMU (`LMU64Bridge.exe`, `LMU_SessionDataPlugin.dll`, `NeoRed.lmuDataPlugin.dll`); wiki ich nie opisuje. | Zakres danych LMU potwierdza krok 0; bez założeń z góry. |

### 2.3 Do potwierdzenia w kroku 0 (test na żywo albo powtórka SimHub, AC i LMU)

Kształt JSON `/api/GetGamedata` (nazwy pól, format czasów i współrzędnych), obecność `Opponents[].Coordinates` i sektorów rywali w AC i LMU, rozmiar odpowiedzi przy pełnej stawce, czas odpowiedzi, **faktyczna częstotliwość zmian `PacketTime` na licencji Free** (D2). Jeśli `GetGamedata` nie poda rywali ze współrzędnymi, sprawdzamy `GetLeaderboarddata`/`GetProperty`; dopiero gdy żadne API ich nie da — decyzja użytkownika o wtyczce SDK (D1).

### 2.4 `SimHubSource` (projekt `PitChief.SimHub`)

- `ISimDataSource`: `State` (Unavailable / NoGame / Live), `UpdateHz`, zdarzenie z każdym nowym `SimSnapshot`.
- Odpytywanie `HttpClient` pod `AppSettings.SimHubAddress` (domyślnie `http://localhost:8888`). Interwał = 1/(1,5 × wykryta częstotliwość), start na 20 Hz; gdy SimHub nie odpowiada — co 2 s.
- Wykrywanie częstotliwości z kolejnych różnych `PacketTime` (mediana z ostatnich 2 s), zaokrąglana do znanych wartości (10, 30, 60). Duplikaty (ten sam `PacketTime`) odrzucane.
- Parser odporny: brakujące pola → `null`, nigdy nie rzuca; nieznana gra → dane bez gwarancji.

## 3. Neutralny model (projekt `PitChief.Core`, przestrzeń `PitChief.Core.Race`)

Nic w modelu nie zależy od SimHub ani CrewChief.

- `SessionInfo`: `Game`, `TrackId`, `TrackName`, `TrackLength` (m), `SessionType` (enum: Practice/Qualifying/Race/Other), `TimeLeft`, `TotalLaps`, `Flag` (enum), `SectorCount`, `Restarted`.
- `PlayerTelemetry`: `Throttle`, `Brake`, `Clutch` (0–1), `Gear`, `Rpm`, `SpeedMs`, `LapDistance` (m), `X`, `Z`, `CurrentLap`, `CurrentLapTime`, `LapValid`, `Fuel`, `FuelCapacity`, `InPitLane`, opony (temperatura/ciśnienie/zużycie ×4), `CarModel`, `CarClass`.
- `DriverState`: `Key` (id z gry, a gdy brak — nazwisko + numer), `Name`, `Number`, `Car`, `CarClass`, `IsPlayer`, `Position`, `ClassPosition`, `StartPosition`, `Lap`, `LapDistance`, `X`, `Z` (null, gdy gra nie podaje), `SpeedMs`, `CurrentSectors`, `LastSectors`, `BestSectors` (S1–S3, null gdy brak), `LastLap`, `BestLap`, `GapToLeader`, `GapToPlayer`, `LapsDown`, `InPit`, `InPitLane`, `PitStops`, `Tyre`, `Connected`, `Finished`.
- `SimSnapshot`: `ReceivedAt`, `PacketTime`, `SessionInfo`, `PlayerTelemetry?`, `IReadOnlyList<DriverState>`.

## 4. Bridge

- `RaceState` dostaje `Drivers` (lista `DriverState`), `Session` jako `SessionInfo`, a `Frame` zastępuje `PlayerTelemetry`. Strumień i limit Hz subskrybentów bez zmian.
- `RaceStateBuilder` buduje stan z `SimSnapshot`; paliwo i strategia jak dziś, na nowych polach.
- **Usuwane:** `MqttBrokerHost`, `MqttInbound`, `TelemetryMessageParser`, `TelemetryMessage`, `TelemetryFrame`, `TelemetryChannels`, `MqttConfigWriter`, ustawienie portu MQTT. Pakiet MQTTnet znika z zależności.
- **Krok startu CrewChief:** `BridgeLaunchStep` zostaje zastąpiony krokiem „spotter”: ustawia `enable_shared_memory = true` (dziennik radia) i `enable_mqtt_telemetry = false`. `ManagedKeys` w Ustawieniach (M3) aktualizowane: `enable_mqtt_telemetry`, `enable_shared_memory` dalej tylko do odczytu; `mqtt_topic_drivername` i `update_interval` wracają do edycji.
- **Spotter:** odczyt pamięci współdzielonej CrewChief (`SharedMemoryReader`, `RadioLog`) przenoszony do przestrzeni `PitChief.Bridge.Spotter` i podłączany osobno, tak by wyłączenie spottera było jednym miejscem w `CompositionRoot`.
- **Nagrywanie/odtwarzanie:** `SessionRecorder` zapisuje surowe odpowiedzi SimHub (JSON + czas odbioru) i zdarzenia spottera; `SessionReplayer` odtwarza je przez parser. Stare nagrania MQTT nie są odtwarzane (komunikat w Diagnostyce).
- **Wykrywanie sesji:** `SessionKey` = gra + tor + auto + typ sesji; `Restarted` lub zmiana klucza otwiera nową sesję w bazie.

## 5. Telemetria i zapis

### 5.1 Okrążenia gracza

`LapRecorder` pracuje na `PlayerTelemetry`; kanały jak dziś. `LapResampler` i `CornerDetector` dostają częstotliwość próbek: przy niskiej częstotliwości (np. 10 Hz) okno wygładzania i minimalna długość zakrętu liczone w metrach z rzeczywistego odstępu próbek, tak by nie powstawały fałszywe zakręty. Delta na żywo i analiza zakrętów bez zmian w zachowaniu przy 60 Hz.

### 5.2 Rejestrator pola (`FieldRecorder`)

- Dla każdego kierowcy bufor próbek: `LapDistance`, `X`, `Z`, `SpeedMs`, czas.
- Koniec okrążenia: wzrost `Lap` lub zmiana `LastLap`. Zapis: czas okrążenia, S1–S3 (z `LastSectors`), flagi `OutLap`, `InLap`, `Partial` (dołączenie w trakcie, < 80% dystansu pokryte próbkami, przeskok > 15% toru), `Valid` jeśli gra podaje.
- Ścieżka zapisana w surowych próbkach (bez zagęszczania); interpolacja dopiero przy porównaniu.
- Gracz zapisywany tylko przez `LapRecorder` (pełne kanały) — `FieldRecorder` go pomija, by nie dublować.

### 5.3 Baza (schemat v3)

Zmienione przy planowaniu S2 (2026-11-03): rywale w osobnych tabelach, żeby rekord, odniesienia, retencja i analiza gracza działały bez zmian, a dane rywali (linia i prędkość, inne sprzątanie) nie mieszały się z pełnymi kanałami gracza. Baza ma już wersję 2 (z M4–M5), więc to wersja 3.

- Nowa tabela `drivers(id, session_id, driver_key, name, number, car, car_class)` — tylko rywale; sesja ta sama co okrążeń gracza.
- Nowa tabela `field_laps(id, driver_id, number, time_ms, s1_ms, s2_ms, s3_ms, valid, flags, recorded_at, path)`; `path` = surowe próbki (dystans, czas, X, Z, prędkość) float32.
- `laps` (gracz) dostaje `s1_ms`, `s2_ms`, `s3_ms`.
- Migracja v2 → v3 przy otwarciu, w jednej transakcji; kopia pliku przed migracją (`sessions.db.v2.bak`).
- Diagnostyka: „Usuń dane rywali starsze niż N dni” (domyślnie 30); okrążenia gracza nie są usuwane automatycznie.

## 6. Interfejs

- **Wyniki** (`/standings`, nowa pozycja menu): tabela wszystkich kierowców, odświeżanie 2–4 Hz. Kolumny: poz., zysk/strata od startu, numer, kierowca, auto/klasa (filtr klasy), okr., odstęp do lidera, interwał, ostatnie, najlepsze, S1–S3 bieżącego okrążenia, boks (w boksie / liczba postojów), opony. Kolory sektorów: fiolet = najlepszy w sesji, zielony = rekord osobisty kierowcy, żółty = wolniej. Wiersz gracza podświetlony. Kliknięcie kierowcy → lista jego okrążeń z sektorami.
- **Porównanie sektorów** (zakładka w Wynikach; to samo na stronie Telemetria dla zapisanych sesji): do 4 kierowców, domyślnie gracz, najszybszy w sesji, auto przed i za graczem. Najlepsze S1–S3, teoretycznie najlepsze okrążenie, najlepsze okrążenie, ostatnie 5 okrążeń; różnice do gracza.
- **Linia jazdy** (strona Telemetria): okrążenie gracza + dowolne okrążenie innego kierowcy z tego samego toru. Mapa z dwiema liniami, kliknięcie zakrętu przybliża; pod mapą prędkość obu po dystansie i narastająca różnica czasu; zoom scrollem, przycisk RESET. Bez współrzędnych w danych — komunikat zamiast mapy.
- **Na żywo:** jak dziś, z nowego modelu; dochodzi tabela **wszystkich rywali** (decyzja użytkownika 2026-11-03, zamiast „2 przed, 2 za”): pozycja, kierowca, odstęp do gracza, ostatnie okrążenie, boks; wiersz gracza podświetlony, kolejność jak w wynikach.
- **Diagnostyka:** karta SimHub (stan, adres, wykryte Hz, gra, liczba aut, czas odpowiedzi) zamiast karty MQTT; status spottera osobno.
- **Pasek boczny:** stan SimHub zamiast stanu MQTT.
- **Pierwsze uruchomienie:** krok „SimHub” — sprawdzenie API (`http://127.0.0.1:8888`, port z ustawień SimHub), instrukcja („uruchom SimHub”); dla AC sprawdzenie aplikacji `CrewChiefEx` w `python.ini` (D3).
- **Ustawienia → PitChief:** adres SimHub zamiast portu MQTT.

## 7. Błędy

| Sytuacja | Zachowanie |
|---|---|
| API nie odpowiada | Pasek „Uruchom SimHub” na każdej stronie z danymi; odpytywanie co 2 s; nic się nie zapisuje. |
| SimHub działa, gra nie | Stan „Brak gry w SimHub”; strony pokazują oczekiwanie jak dziś. |
| Niska częstotliwość danych (< 30 Hz) | Informacja „SimHub podaje N Hz — linie jazdy przybliżone” w Telemetrii i Diagnostyce. |
| AC bez rywali w danych | Gdy w AC lista kierowców ma tylko gracza, a `python.ini` nie ma `[CREWCHIEFEX] ACTIVE=1` — ostrzeżenie z instrukcją włączenia aplikacji CrewChiefEx. |
| SimHub działa, gra nie wykryta mimo jazdy | Podpowiedź (D4): w Content Managerze tryb startu „Official”/„AppId”; gdy CM/Steam uruchamia grę jako administrator — SimHub też jako administrator. |
| Format API zmieniony po aktualizacji SimHub | Brak kluczowych pól przez 5 s przy działającej grze → komunikat „API SimHub zmieniło format” z wersją SimHub w Diagnostyce. |
| Brak współrzędnych rywali | Wyniki i sektory działają; linia jazdy rywala niedostępna z komunikatem. |
| Błędny JSON / pole w złym formacie | Pole = null, licznik błędów w Diagnostyce; nigdy wyjątek do UI. |
| Migracja bazy nieudana | Baza v1 nietknięta (kopia), komunikat w Diagnostyce, zapis wyłączony do restartu. |
| CrewChief nie działa | Dane SimHub działają normalnie; brak tylko dziennika radia. |

## 8. Testy

- **Krok 0:** test w AC i LMU (jazda albo powtórka SimHub — D6), ~2 min odpowiedzi API każda gra → `tests/PitChief.Tests/Fixtures/SimHub/*.json` (lekko przycięte).
- Parser: pola gracza, rywale, sektory, brakujące pola, złe typy.
- Wykrywanie Hz i odrzucanie duplikatów (fałszywy zegar).
- `FieldRecorder`: koniec okrążenia, wjazd/wyjazd z boksu, dołączenie w trakcie, przeskok pozycji.
- Migracja v1 → v2 na kopii bazy z obecnych testów.
- `CornerDetector`/resampler przy 10 i 60 Hz na tym samym okrążeniu: te same zakręty.
- Odtwarzanie nagrania end-to-end → `RaceState` z kierowcami.
- bUnit: Wyniki (kolory sektorów, filtr klasy), porównanie sektorów, linia jazdy (brak współrzędnych), karta SimHub.
- Na koniec każdego etapu test w grze z użytkownikiem (AC, potem LMU).

## 9. Etapy (osobny plan dla każdego)

1. **S1 — SimHub jako źródło:** krok 0, `PitChief.SimHub`, model neutralny, Bridge na SimHub, usunięcie MQTT, krok startu „spotter”, Na żywo/Telemetria/Diagnostyka/pasek boczny/pierwsze uruchomienie/Ustawienia na nowym źródle, adaptacja do niskiej częstotliwości danych, ostrzeżenia D3/D4.
2. **S2 — dane pola:** `FieldRecorder`, schemat v2 z migracją, strona Wyniki, tabela wszystkich rywali na Na żywo, sprzątanie danych rywali.
3. **S3 — porównania:** porównanie sektorów (na żywo i zapisane), linia jazdy z prędkością i różnicą czasu.
