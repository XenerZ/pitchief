# PitChief: nakładka na CrewChief V4 — specyfikacja projektu

- Data: 2026-10-30
- Status: zaakceptowany projekt, spec do review
- Nazwa robocza: **PitChief** (można zmienić później)
- Repozytorium: `E:\GRY\PitChief`

## 1. Cel

PitChief to osobna aplikacja Windows uruchamiana zamiast CrewChief V4. CrewChief zostaje silnikiem: spotter, nagrane komunikaty, logika wyścigowa, rozpoznawanie mowy. PitChief dokłada:

1. nowoczesny, przystępny interfejs dla wszystkich ustawień CrewChief,
2. zmianę ustawień bez ręcznego restartu (restart dzieje się automatycznie, w bezpiecznym momencie),
3. pilnowanie CrewChief: wykrywanie zawieszeń i automatyczne podnoszenie,
4. funkcje w stylu PitVoice AI bez AI: panel wyścigu na żywo, analizę telemetrii, dashboard na telefonie, overlay w grze.

CrewChief dalej się aktualizuje, ale proces aktualizacji prowadzi PitChief. Użytkownik nie uruchamia już CrewChief z jego ikony.

### Odbiorcy

Autor i znajomi. To nie jest publiczne wydanie, co oznacza:

- licencja GPL-3.0 kodu PitVoice nie jest przeszkodą; PitChief może z niego korzystać i wtedy sam jest GPL-3.0 (źródła udostępniane znajomym razem z aplikacją),
- instalator i onboarding mogą być proste, byle działały.

### Kryteria sukcesu

- Codzienne użycie: uruchamiam PitChief, wybieram grę i profil, klikam Start. CrewChief działa z ukrytym oknem.
- Każde ustawienie CrewChief da się znaleźć i zmienić w PitChief. Po „Zastosuj” zmiana działa bez ręcznego restartu.
- Zawieszony albo crashujący CrewChief podnosi się sam w ciągu ~15 s.
- Aktualizacja CrewChief to jedno kliknięcie w PitChief.
- Panel na żywo, telefon i overlay pokazują dane we wszystkich grach, w których CrewChief publikuje telemetrię.
- Analiza telemetrii pokazuje, w których zakrętach i dlaczego tracę czas względem najlepszego okrążenia.

## 2. Zakres

### W zakresie

- Strażnik CrewChief: lokalizacja, start/stop, watchdog, przejmowanie, aktualizacje, własna ikona.
- Most danych: lokalny broker MQTT, odczyt pamięci współdzielonej CrewChief, model stanu wyścigu, wyliczenia strategii.
- Interfejs ustawień: wszystkie ustawienia CrewChief w grupach, filtr gry, wyszukiwarka, profile, przypisywanie przycisków (warunkowo, patrz §10).
- Widoki: Start, Na żywo (pitboard + log radia), Telemetria, Ustawienia, Diagnostyka, dashboard na telefonie, overlay.
- Interfejs i opisy po polsku i angielsku, przełączane w ustawieniach.

### Poza zakresem (na później)

- **Inżynier AI** (LLM, rozpoznawanie mowy Whisper, synteza mowy, debrief AI). Zostawiamy pod niego kanał zwrotny MQTT `/coach` (§6.4). Decyzja „jeden przycisk, AI przejmuje rozmowę” wraca razem z nim. Do tego czasu komendy głosowe obsługuje CrewChief, tak jak dziś.
- Pobieranie paczek dźwięków i imion kierowców w PitChief (v1 tylko wykrywa nieaktualne i otwiera okno CrewChief).
- Overlay w VR.
- Automatyczne wykrywanie gry i uruchamianie gry przez Steam.
- Publiczna dystrybucja, podpisywanie kodu, auto-aktualizacje samego PitChief.

## 3. Ustalenia z rozpoznania CrewChief

Źródła: instalacja `E:\GRY\CrewChief` (CrewChief 4.19.4.8), kod źródłowy `gitlab.com/mr_belowski/CrewChiefV4` (MIT, Britton IT Ltd), dokumentacja `mr_belowski.gitlab.io/CrewChiefV4`. Strona thecrewchief.org odrzuca automatyczne pobieranie (HTTP 403), więc forum nie zostało przeczytane.

CrewChief nie ma oficjalnego API. Integrujemy się przez to, co już ma:

| Kanał | Kierunek | Co daje | Źródło w kodzie |
|---|---|---|---|
| MQTT, publikacja | CC → PitChief | Dowolne pole `GameStateData` czytane przez refleksję (`ReflectionGameStateAccessor`), mapowane w `mqtt_telemetry.json` (`CrewChiefField` → `TelemetryField`). Temat: `<Topic>/<kierowca>/<start sesji>/<gra>/<tor>/<auto>/<typ sesji>`. | `Events/Mqtt.cs` |
| MQTT, subskrypcja | PitChief → CC | JSON `{message, priority, immediate, distance, max_distance}` na `<SubscribeTopic>/<kierowca>`. CC wypowiada tekst (TTS) w swojej kolejce, opcjonalnie w danym miejscu toru. Tekst zaczynający się od `http` to plik dźwiękowy do pobrania, jeśli `AllowSoundDownload` jest włączone. | `Events/Mqtt.cs` |
| Pamięć współdzielona | CC → PitChief | Frazy, które CC wypowiedział (tekst, głos, typ), `phraseIsPlaying`, `tickCount`, `updateStatus`. Włączana ustawieniem `enable_shared_memory`. | `SharedMemory.cs`, `CrewChiefV4SDK/` |
| Wiersz poleceń | PitChief → CC | `-game <GAME>`, `-profile "<nazwa>"`, `-c_exit` (zamyka działającą instancję przez zdarzenie `Global\CrewChiefCommand_Exit`), `-skip_updates`, `-nodevicescan`, `-debug`. | `CommandManager.cs`, dokumentacja |
| Profile JSON | PitChief ↔ CC | Wszystkie ustawienia (~560 kluczy) z opisami w kluczach `#nazwa`: `Documents\CrewChiefV4\Profiles\*.json`. | instalacja |
| Aktualizacje | PitChief → CC | Plik XML AutoUpdater.NET: thecrewchief.org (primary), `http://167.235.144.28/auto_update_data.xml`, GitLab `auto_update_data_files/secondary/auto_update_data.xml`. Aktualizacja to instalator MSI w istniejący folder. | `UserInterface/MainWindow.cs` |

Ograniczenia:

- CrewChief wczytuje ustawienia tylko przy starcie. Zmiana wymaga restartu procesu.
- Websockety na portach 8070/8071 działają tylko dla RaceRoom, więc nie nadają się na ogólne API.
- Nie ma zewnętrznego wejścia do wysyłania komend głosowych ani akcji (poza klawiszami przypisanymi w profilu).

## 4. Decyzje

| Temat | Decyzja |
|---|---|
| Odbiorcy | Autor i znajomi; GPL-3.0 dopuszczalne |
| Język | Interfejs PL + EN do wyboru; CrewChief mówi swoimi nagraniami (EN) |
| Uruchamianie | Ręcznie: wybór gry i profilu → Start |
| Ustawienia | Wszystkie, uporządkowane w grupy, z sekcją „Zaawansowane” |
| Zmiana w trakcie jazdy | Poza torem od razu; na torze pytanie „teraz / w boksie” |
| Technologia | .NET 10 LTS, C#, WPF + BlazorWebView, wspólna Razor Class Library dla okna, telefonu i overlayu |
| Inżynier AI | Odłożony (§2) |

.NET 10 zamiast .NET 8, bo wsparcie dla .NET 8 kończy się 2026-11-10.

## 5. Architektura

Jeden proces PitChief. CrewChief działa obok jako proces podrzędny.

```
 ┌──────────────── PitChief (.NET 10, jeden proces) ─────────────────┐
 │  Host (WPF: okno + zasobnik)        Overlay (przezroczyste okno)  │
 │        └──── BlazorWebView ────┐      └── WebView2 ──┐            │
 │                     UI (Razor Class Library – wspólne komponenty) │
 │                                 ▲            ▲       ▲            │
 │  Web (Kestrel + SignalR) ───────┘ telefon    │       │            │
 │                                              │       │            │
 │  Bridge ── RaceState (strumień stanu) ───────┴───────┘            │
 │   ├─ broker MQTT (MQTTnet) ◄──── telemetria z CrewChief           │
 │   └─ czytnik pamięci współdzielonej ◄── frazy radia               │
 │  Supervisor ── start/stop/restart/watchdog ──► CrewChiefV4.exe    │
 │  Settings ── schemat ustawień + profile JSON + kolejka „zastosuj”  │
 │  Telemetry ── zapis okrążeń, analiza zakrętów, sesje              │
 └───────────────────────────────────────────────────────────────────┘
```

### Projekty w solucji

| Projekt | Odpowiedzialność | Interfejs publiczny |
|---|---|---|
| `PitChief.Host` | Okno WPF, zasobnik, kompozycja zależności, globalny handler błędów | — |
| `PitChief.UI` | Komponenty Razor: strony, widżety, motyw, lokalizacja PL/EN | komponenty |
| `PitChief.Supervisor` | Lokalizacja instalacji CC, start/stop/restart, watchdog, aktualizacje, skróty | `ICrewChiefSupervisor` |
| `PitChief.Bridge` | Broker MQTT, czytnik pamięci współdzielonej, składanie `RaceState`, strategia paliwa, nagrywanie i replay | `IRaceStateStream`, `IRadioLog` |
| `PitChief.Settings` | Schemat ustawień, odczyt i zapis profili, szkic zmian, kolejka „zastosuj”, kopie zapasowe | `ISettingsStore`, `IApplyCoordinator` |
| `PitChief.Telemetry` | Przeliczanie okrążeń, wykrywanie zakrętów, porównania, zapis SQLite | `ITelemetryStore`, `ILapAnalyzer` |
| `PitChief.Web` | Serwer w sieci lokalnej dla telefonu (Kestrel, SignalR, token) | — |
| `PitChief.Overlay` | Przezroczyste okno z WebView2, tryb edycji układu | — |
| `PitChief.Tests` | Testy jednostkowe i integracyjne (replay) | — |

Zasady:

- Moduły rozmawiają przez interfejsy i strumień `RaceState`. Żaden moduł nie sięga do wnętrza innego.
- `RaceState` to jedyne źródło prawdy o wyścigu. Widoki tylko go subskrybują.
- Dane PitChief: `%APPDATA%\PitChief\` (ustawienia PitChief, `sessions.db`, `logs\`, `backups\`).
- PitChief nie modyfikuje plików w folderze instalacji CrewChief. Zapisuje wyłącznie profile w `Documents\CrewChiefV4\Profiles` i plik `Documents\CrewChiefV4\mqtt_telemetry.json` (to ten plik czyta CrewChief, potwierdzone w kodzie), zawsze z kopią zapasową.

## 6. Komponenty

### 6.1 Supervisor

**Lokalizacja.** Szukamy w rejestrze (`HKLM\SOFTWARE\WOW6432Node\Britton IT Ltd\InstalledProducts\CrewChiefV4\InstallLocation`), potem w skrócie CrewChief w menu Start. Jeśli nie znajdziemy, pytamy o folder. Sprawdzamy, czy `CrewChiefV4.exe` istnieje, i odczytujemy jego wersję.

**Ikona.** PitChief tworzy własny skrót na pulpicie i w menu Start. Za zgodą użytkownika usuwa skróty CrewChief (same skróty, nie pliki).

**Start.** `CrewChiefV4.exe -game <GAME> -profile "<profil>" -skip_updates`. Przed startem PitChief upewnia się, że profil ma `run_immediately=true`, `minimize_on_startup=true`, `minimize_to_tray=true`, `enable_mqtt_telemetry=true`, `enable_shared_memory=true`.

**Stop.** `CrewChiefV4.exe -c_exit`. Jeśli proces działa jeszcze po 5 s, zabijamy go.

**Restart** to stop, a potem start z tymi samymi parametrami.

**Przejęcie.** Jeśli CrewChief działa, ale nie my go uruchomiliśmy, PitChief proponuje przejęcie (stop + start pod swoją kontrolą). Po crashu samego PitChief działający CrewChief jest adoptowany bez restartu.

**Furtka.** Przycisk „Pokaż oryginalne okno CrewChief” przywraca okno CC.

**Watchdog.** Sygnały zdrowia:

1. proces żyje,
2. okno główne odpowiada (`IsHungAppWindow`),
3. `tickCount` w pamięci współdzielonej rośnie, gdy gra działa.

Zawieszenie powyżej 10 s albo zakończenie procesu, którego nie zleciliśmy, oznacza restart. Limit: 3 restarty w ciągu 5 minut. Po jego przekroczeniu watchdog się zatrzymuje, a interfejs pokazuje błąd z ostatnimi liniami logu z `Documents\CrewChiefV4\DebugLogs`.

**Aktualizacje.** Przy starcie PitChief pobiera XML aktualizacji (kolejno: thecrewchief.org, VPS, GitLab) i porównuje wersję z zainstalowaną. Gdy jest nowsza:

1. powiadomienie z listą zmian,
2. „Aktualizuj” zatrzymuje CrewChief,
3. pobiera MSI,
4. uruchamia `msiexec` z folderem docelowym = obecna instalacja,
5. weryfikuje nową wersję exe.

Paczki dźwięków i imion kierowców: v1 porównuje `sound_pack_version_info.txt` z XML i przy różnicy proponuje otwarcie okna CrewChief.

### 6.2 Bridge

**Broker MQTT.** MQTTnet nasłuchujący tylko na `127.0.0.1` (domyślnie port 1883; jeśli zajęty, wybieramy wolny), bez TLS.

**Konfiguracja CrewChief.** PitChief generuje `mqtt_telemetry.json` (oryginał w kopii zapasowej):

- `Server` = `127.0.0.1`, `Port` = port brokera, `UseTLS` = false,
- `Topic` = `crewchief`, `SubscribeTopic` = `/coach`, `UpdateRateLimit` = 0,
- `AllowSoundDownload` = false,
- `Channels`: lista pól poniżej.

W profilu ustawia `mqtt_topic_drivername`.

**Pola telemetrii** (ścieżki `GameStateData`; pełna lista i nazwy do potwierdzenia w M0):

- sterowanie: `ControlData.ThrottlePedal`, `BrakePedal`, `ClutchPedal`, `SteeringWheelAngle`,
- silnik i skrzynia: `EngineData.EngineRpm`, `TransmissionData.Gear`,
- ruch: `PositionAndMotionData.CarSpeed`, `DistanceRoundTrack`, `WorldPosition[0..2]`,
- okrążenia: `SessionData.LapCount`, `LapTimeCurrent`, `LapTimePrevious`, `CurrentLapIsValid`, `PreviousLapWasValid`, najlepsze okrążenie, sektory,
- sesja: typ sesji, faza, pozycja, czas i okrążenia do końca, luki przód/tył, flagi,
- paliwo: `FuelData` (stan, pojemność),
- opony, hamulce, uszkodzenia: `TyreData`, `CarDamageData` (jeśli gra dostarcza),
- pit: `PitData.InPitlane` i stan boksu,
- klasa auta: `carClass.carClassEnumString`.

**Tożsamość sesji** pochodzi z tematu MQTT (kierowca, start sesji, gra, tor, auto, typ sesji).

**Pamięć współdzielona.** Czytnik oparty na `CrewChiefV4SDK` (MIT), odczyt co 100 ms. Daje:

- nowe frazy (od `lastPhraseIndex`) → `IRadioLog` z rozróżnieniem chief/spotter,
- `phraseIsPlaying` → wskaźnik „radio aktywne”,
- `tickCount` i `updateStatus` → sygnał dla watchdoga.

**RaceState.** Niezmienna migawka składana z obu kanałów. Odbiorcy:

- `PitChief.Telemetry`: pełna częstotliwość,
- okno i overlay: ~10 Hz,
- telefon: ~2 Hz.

**Strategia** (wyliczenia własne, wzorowane na `acc_sprit.py` z PitVoice):

- średnie zużycie paliwa z ostatnich okrążeń (bez okrążeń z wjazdem do boksu i bez okrążenia startowego),
- okrążenia na zapasie,
- paliwo do mety (z rezerwą konfigurowaną w okrążeniach, domyślnie 0,5),
- okno pit-stopu.

**Nagrywanie i replay.** Strumień MQTT i pamięci współdzielonej zapisywany ze znacznikami czasu do pliku `.pcrec` (JSON Lines, skompresowane). Odtwarzacz wstrzykuje go do Bridge zamiast prawdziwych źródeł.

### 6.3 Settings

**Schemat** (`settings-schema.json`, w repozytorium). Dla każdego klucza:

- `key`, `type` (bool / int / float / string / enum / path / controllerBinding),
- `default`,
- `group`,
- `games` (lista gier albo „wszystkie”; wyprowadzana z prefiksu klucza, np. `acc_`, `rf2_`, `lmu_`),
- `level` (`core` albo `advanced`),
- `label` i `description` w PL i EN,
- `control` z parametrami (np. zakres suwaka).

**Generowanie schematu.** Narzędzie `tools/SchemaGen` czyta profil CrewChief (klucze i opisy `#klucz`) oraz `CrewChiefV4.exe.config` (typy, wartości domyślne) i tworzy szkic. Grupy, zakresy, poziom `core` i polskie teksty dopisujemy ręcznie, a narzędzie przy kolejnym uruchomieniu ich nie nadpisuje.

**Nieznane klucze.** Klucz obecny w profilu, ale nieobecny w schemacie (np. po aktualizacji CrewChief), trafia do grupy „Nowe / nieskategoryzowane” z angielskim opisem z profilu i kontrolką dobraną po typie wartości.

**Grupy.** Ogólne · Dźwięk i urządzenia · Spotter · Komunikaty · Paliwo i strategia · Opony, hamulce, uszkodzenia · Flagi i kary · Pit-stop i makra · Rozpoznawanie mowy · Sterowanie · Ustawienia gier · Overlay/VR · Zaawansowane · Nowe / nieskategoryzowane.

**Interfejs.**

- Pokazujemy ustawienia wybranej gry i ustawienia wspólne.
- Wyszukiwarka po etykiecie PL/EN i nazwie klucza.
- W każdej grupie najpierw `core`, potem rozwijane „Zaawansowane”.
- Znaczek „zmienione” przy wartościach innych niż domyślne i „przywróć domyślne” dla pojedynczego ustawienia.

**Profile.** Lista, nowy (pusty albo kopia bieżącego), duplikuj, zmień nazwę, usuń, domyślny profil dla każdej gry.

**Przypisywanie przycisków.** Okno „naciśnij przycisk” z nasłuchem DirectInput, zapis w formacie CrewChief (`<AKCJA>_device_guid`, `<AKCJA>_button_index`, `<AKCJA>_device_type` oraz dane w `Profiles\ControllerData`). Format potwierdzamy w M0. Jeśli okaże się zbyt kruchy, v1 pokazuje bindowania tylko do odczytu i odsyła do okna CrewChief.

**Zastosowanie zmian (`IApplyCoordinator`).** Edycje trafiają do szkicu, a przycisk „Zastosuj (N)” pokazuje liczbę zmian. Stany:

```
Brak zmian ──edycja──► Szkic ──Zastosuj──┬─ poza torem / w boksie ─► Stosowanie
                                         └─ na torze ─► pytanie ─┬─ „teraz” ─► Stosowanie
                                                                  └─ „w boksie” ─► Oczekuje
Oczekuje ──(InPitlane albo brak telemetrii > 10 s)──► Stosowanie
Stosowanie: stop CC → zapis profilu → start CC ──► Brak zmian | Błąd
```

- „Na torze” oznacza: telemetria płynie, `InPitlane=false`, sesja trwa.
- Przy „Oczekuje” widoczny jest pasek „Oczekujące zmiany: N”.
- Zapis następuje dopiero po zatrzymaniu CC, bo CrewChief przy zamknięciu może zapisać ustawienia i nadpisać nasze.
- Zapis atomowy: plik tymczasowy, potem zamiana. Przed zapisem kopia do `backups\` (10 ostatnich wersji na profil) z opcją „cofnij”.
- Ustawienia samego PitChief (język, motyw, overlay itd.) działają od razu, bez restartu czegokolwiek.

### 6.4 Kanał zwrotny `/coach`

W v1 służy tylko przyciskowi „Test radia” w Diagnostyce: publikuje `{"message": "Radio check", "priority": 5}` na `/coach/<kierowca>`. Docelowo użyje go inżynier AI.

### 6.5 Telemetry

**Rejestracja.** Każde okrążenie jest próbkowane według `DistanceRoundTrack` do 500 punktów. Punkt: prędkość, gaz, hamulec, bieg, kierownica, x/z, czas od początku okrążenia.

**Kwalifikacja okrążenia** (progi z PitVoice):

- pokrycie ≥85% punktów,
- `PreviousLapWasValid` = true,
- okrążenie z wjazdem lub wyjazdem z boksu nie może być najlepszym.

**Zakręty.** Lokalne minimum prędkości ze spadkiem ≥20 km/h w oknie ±30 punktów. Numeracja w kolejności jazdy. Mapę zakrętów liczymy na najlepszym okrążeniu toru.

**Porównanie** okrążenia A z referencyjnym B (domyślnie najlepszym w sesji albo na torze z tym autem). Dla każdego zakrętu:

- strata czasu (z krzywej delty),
- różnica punktu hamowania [m],
- różnica punktu wejścia na gaz [m],
- różnica prędkości w szczycie [km/h].

Wynik sortowany po stracie. Komentarz PL/EN według progów: hamowanie ≥8 m wcześniej, prędkość w szczycie ≥3 km/h niższa, gaz ≥8 m później.

**Zapis.** SQLite `sessions.db`: `sessions` (gra, tor, auto, typ, start), `laps` (numer, czas, ważność, flagi pit, blob z punktami). Przechowujemy 60 ostatnich okrążeń na sesję i zawsze najlepsze.

### 6.6 Widoki

Ciemny motyw (grafit, żółty akcent), kolory czasów: zielony = poprawa, fioletowy = najlepsze, czerwony = pilne.

| Widok | Zawartość |
|---|---|
| Start | Wybór gry i profilu, Start/Stop, status CC (zatrzymany / startuje / działa / zawieszony / restartuje / błąd), powiadomienie o aktualizacji, ostatnia sesja |
| Na żywo | Pitboard: pozycja i klasa, okrążenie lub pozostały czas, ostatnie i najlepsze okrążenie, delta, luki przód/tył, paliwo (litry, okrążenia na zapasie, do mety), okno pit-stopu, flagi. Obok log radia z napisami chief/spotter. |
| Telemetria | Lista sesji i okrążeń; wykres dwóch okrążeń (prędkość, gaz, hamulec, delta) w funkcji dystansu; mapa toru z `WorldPosition` pokolorowana stratą; tabela zakrętów z komentarzami. Wykresy: uPlot przez JS interop. |
| Ustawienia | §6.3 oraz ustawienia PitChief (język, folder CC, port, telefon, overlay) |
| Diagnostyka | Stan kanałów (MQTT: wiadomości/s, ostatnia wiadomość; pamięć współdzielona: `tickCount`), test radia, nagrywanie i replay, logi PitChief i CC |

**Telefon.**

- Kestrel na wybranym porcie w sieci lokalnej. URL z losowym tokenem pokazany jako kod QR.
- Widoki tylko do odczytu: Przegląd, Wyścig, Paliwo, Radio. Układ pionowy i poziomy.
- Przy pierwszym włączeniu PitChief prosi o zgodę na regułę zapory Windows (wymaga uprawnień administratora; reguła tylko dla sieci prywatnych).

**Overlay.**

- Przezroczyste okno WPF z WebView2, zawsze na wierzchu, nie przechwytuje kliknięć.
- Widżety: pasek delty, paliwo, luki, napisy radia.
- Skrót klawiszowy (domyślnie Ctrl+Shift+O) włącza tryb edycji: przeciąganie i zmiana rozmiaru widżetów, zapis układu.
- Działa, gdy gra jest w trybie okienkowym lub bez ramki.

**Zależność od M0.** Tabela wyników i mapa wszystkich aut wymagają danych rywali. Jeśli M0 wykaże, że MQTT ich nie przenosi, v1 pokazuje tylko auto przed i za graczem (luki z `SessionData`), a pełna tabela przechodzi do etapu po v1.

## 7. Obsługa błędów

| Sytuacja | Reakcja |
|---|---|
| Brak CrewChief / nieobsługiwana wersja | Ekran konfiguracji ze wskazaniem folderu i informacją o wersji |
| Port brokera zajęty | Wybór wolnego portu, przepisanie `mqtt_telemetry.json`, informacja w Diagnostyce |
| CC i gra działają, brak telemetrii > 15 s | Komunikat z listą kontrolną (plugin gry, MQTT w profilu, port) i odnośnikiem do Diagnostyki |
| Błąd zapisu profilu | Szkic zachowany, CC startuje na poprzednim profilu, komunikat z przyczyną |
| CC nie wstaje po restarcie | Watchdog: maks. 3 próby w 5 min, potem błąd z logiem |
| Nieudana aktualizacja | Pozostaje stara wersja, komunikat i log `msiexec` |
| Crash PitChief | Log w `%APPDATA%\PitChief\logs`; po ponownym starcie adopcja działającego CC |
| Uszkodzony profil (niepoprawny JSON) | Nie zapisujemy; proponujemy przywrócenie ostatniej kopii zapasowej |

Zasada nadrzędna: **PitChief nigdy nie traci ustawień CrewChief.** Kopie zapasowe powstają przed każdym zapisem.

## 8. Testy

**Jednostkowe** (xUnit):

- odczyt → zapis profilu bez zmian daje plik semantycznie identyczny (na kopiach prawdziwych profili `Assetto.json`, `LMU.json`, `defaultSettings.json`),
- generator schematu i obsługa nieznanych kluczy,
- maszyna stanów `IApplyCoordinator` (wszystkie przejścia z §6.3),
- decyzje watchdoga na sztucznym procesie i sztucznej pamięci współdzielonej,
- składanie `RaceState` i wyliczenia strategii z nagranych wiadomości MQTT,
- przeliczanie okrążeń, kwalifikacja, wykrywanie zakrętów i porównanie na nagranych okrążeniach z wynikami referencyjnymi.

**Integracyjne:** replay pliku `.pcrec` przez Bridge → Telemetry → zapis w SQLite; sprawdzenie liczby okrążeń, najlepszego czasu i listy zakrętów.

**Ręczne testy dymne:** prawdziwy CrewChief z Assetto Corsa i Le Mans Ultimate: start, zmiana ustawienia na torze z wyborem „w boksie”, symulowane zawieszenie (zabicie procesu), aktualizacja (gdy dostępna), telefon w Wi-Fi, overlay w trybie bez ramki.

## 9. Kolejność budowy

| Etap | Zakres | Rezultat do użycia |
|---|---|---|
| M0 Spike | Weryfikacja ryzyk z §10. Kod do wyrzucenia. | Raport z odpowiedziami; ewentualne korekty specu |
| M1 | Supervisor, ekran Start, aktualizacje, skróty | PitChief zastępuje ikonę CrewChief |
| M2 | Bridge, Diagnostyka, nagrywanie i replay | Widać na żywo, że dane płyną |
| M3 | Settings: schemat, interfejs, profile, zastosowanie zmian | Nowy interfejs ustawień |
| M4 | Panel na żywo i log radia | Pitboard |
| M5 | Analiza telemetrii | Porównanie okrążeń |
| M6 | Dashboard na telefonie | Podgląd w Wi-Fi |
| M7 | Overlay | Widżety w grze |

Plan implementacji powstaje etapami, zaczynając od M0–M2.

## 10. Ryzyka do weryfikacji w M0

1. **Dane rywali przez MQTT.** Czy `ReflectionGameStateAccessor` obsługuje słownik `OpponentData` (np. ścieżki z kluczem albo indeksem)? Jeśli nie: v1 bez pełnej tabeli (§6.6).
2. **Częstotliwość publikacji.** CC publikuje raz na tick, a domyślne `update_interval` = 100 ms daje tylko 10 Hz (potwierdzone w kodzie). Sprawdzić, czy `update_interval` = 50 (20 Hz) działa bez problemów; wymagane ≥20 Hz do analizy zakrętów.
3. **Który `mqtt_telemetry.json`** jest czytany: kod wskazuje `Documents\CrewChiefV4` (kopia domyślnego z instalacji, gdy brak). Potwierdzić w praktyce.
4. **Start bez klikania.** Czy `-game` + `-profile` + `run_immediately` + `minimize_to_tray` uruchamia CC bez okna i bez interakcji.
5. **Pamięć współdzielona.** Region `Local\CrewChiefV4` (potwierdzone w kodzie), format zgodny z `CrewChiefV4SDK`; do sprawdzenia: zachowanie `tickCount` i `updateStatus` bez gry, w menu i na torze.
6. **Format bindowań kontrolera** w profilu i `Profiles\ControllerData`.
7. **Czy CC zapisuje profil przy zamknięciu** (potwierdza kolejność stop → zapis → start).

## 11. Licencje

- CrewChief: MIT (Britton IT Ltd). Korzystamy z `CrewChiefV4SDK` i wiedzy o formatach; dołączamy notę licencyjną.
- PitVoice AI: GPL-3.0. Algorytmy telemetrii i strategii możemy przenosić; w takim przypadku PitChief jest GPL-3.0, a znajomi dostają źródła.
- Nagrania głosowe CrewChief nie są objęte licencją MIT i PitChief ich nie redystrybuuje.
- Zależności: MQTTnet (MIT), SharpDX/DirectInput (MIT), uPlot (MIT), SQLite (public domain).
