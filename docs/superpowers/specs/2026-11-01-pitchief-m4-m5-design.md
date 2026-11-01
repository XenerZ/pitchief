# PitChief M4–M5: panel na żywo i analiza telemetrii — uzupełnienie specu

- Data: 2026-11-01
- Status: zaakceptowany projekt, spec do review
- Uzupełnia: `docs/superpowers/specs/2026-10-30-pitchief-design.md` (§6.5 Telemetry, §6.6 widoki Na żywo i Telemetria). Tam, gdzie ten dokument mówi inaczej, obowiązuje ten dokument.
- Kontekst: M0 (`docs/superpowers/spikes/2026-10-30-m0-findings.md`), test w AC (`docs/superpowers/spikes/2026-10-31-smoke-ac.md`), ledger M0–M2 (`docs/superpowers/plans/2026-10-30-pitchief-m0-m2-ledger.md`), wzorzec wyglądu (`docs/superpowers/design/2026-10-31-liquid-glass-mockup.html`).

## 1. Cel

- **Na żywo (M4):** pitboard w trakcie jazdy — pozycja, okrążenia/czas, czasy, luki przód/tył, flaga, paliwo, delta do wybranego odniesienia, podsumowanie ostatniego okrążenia, mapa toru z autem gracza, log radia.
- **Telemetria (M5):** porównanie okrążeń zakręt po zakręcie, dostępne **w trakcie sesji i po niej**, z odniesieniem wybieranym przez użytkownika.

### Decyzje użytkownika

| Temat | Decyzja |
|---|---|
| Pełna stawka (tabela wyników, rywale na mapie) | Nie teraz. Pitboard pokazuje luki do auta przed i za graczem; mapa pokazuje tylko auto gracza. Pełna stawka to osobny krok po spike'u na danych rywali (M0/E1: CrewChief przysłał 1 z kilku aut AI). |
| Odniesienie porównania | Własne okrążenia: najlepsze w bieżącej sesji (domyślnie), rekord toru i auta ze wszystkich sesji, dowolne okrążenie z historii. Czasy rywali z wyścigu — zaplanowane w modelu, włączane razem z pełną stawką. |
| Kiedy | W trakcie sesji (delta na żywo, wynik zaraz po okrążeniu) i po sesji (ekran Telemetria). |
| Architektura | Moduł na żywo w procesie + SQLite + wykresy uPlot (wariant A). |

### Poza zakresem

Pełna stawka i czasy rywali; eksport/import okrążeń dla znajomych; sektory (brak w kanałach CrewChief); ręczne usuwanie sesji; telefon i overlay (M6–M7); ekran Ustawienia (M3).

## 2. Architektura

```
CrewChief ──MQTT 21 Hz──► BridgeService ──RaceState (pełna częstotliwość)──► TelemetryService
                               │                                               ├─ LapRecorder
                               │                                               ├─ LapAnalyzer
                               │                                               ├─ LiveDelta
                               │                                               └─ TelemetryStore (SQLite)
                               └──RaceState ~10 Hz──► UI Na żywo  ◄── LiveDelta, ostatnia analiza
                                                    UI Telemetria ◄── TelemetryStore
```

- Nowy projekt **`PitChief.Telemetry`**, zależny od `PitChief.Core` i `PitChief.Bridge` (nie zna Supervisora). Interfejsy: `ITelemetryService` (na żywo), `ILapAnalyzer`, `ITelemetryStore`.
- Wejście: `IRaceStateStream.Subscribe(..., maxHz: 0)` — każda klatka. Działa także w trybie replay.
- Przetwarzanie i zapis poza wątkiem konsumenta mostu: TelemetryService ma własną kolejkę (jeden konsument); subskrypcja tylko kolejkuje.
- Kompozycja w `CompositionRoot`; UI dostaje `ITelemetryService` i `ITelemetryStore`.

## 3. Rejestracja okrążeń (LapRecorder)

- Granica okrążenia: zmiana `CurrentLap` między kolejnymi klatkami.
- Próbka surowa: `DistanceRoundTrack`, `CurrentLapTime`, `SpeedMs`, `Throttle`, `Brake`, `Gear`, `SteeringAngle`, `WorldPosition_x`, `WorldPosition_z`, `InPitlane`. Klatki z `null` w `DistanceRoundTrack` lub `CurrentLapTime` są pomijane.
- Przeliczenie po zamknięciu okrążenia na **500 punktów równo rozłożonych po dystansie** (interpolacja liniowa). Długość toru `L` = największy `DistanceRoundTrack` z pełnych okrążeń tego toru (zapamiętany w bazie; dla pierwszego okrążenia — maksimum z tego okrążenia).
- Czas okrążenia: `LapTimePrevious` z pierwszej klatki nowego okrążenia; jeśli brak — ostatni `CurrentLapTime`.
- Ważność: `PreviousLapWasValid` z pierwszej klatki nowego okrążenia.
- Kwalifikacja do analizy: pokrycie ≥ 85% (odsetek z 500 przedziałów z co najmniej jedną surową próbką). Okrążenie z jakąkolwiek próbką `InPitlane = true` jest zapisywane, ale nigdy nie jest najlepszym ani odniesieniem.
- Odrzucane bez zapisu: skok `CurrentLap` o więcej niż +1 lub wstecz, zmiana sesji (`NewSession` lub inny SessionKey) w trakcie okrążenia, pokrycie < 50% (np. wyjście z gry).

## 4. Zakręty i porównanie (LapAnalyzer)

**Zakręty** wykrywane na okrążeniu-rekordzie toru i auta (przy braku rekordu — na najlepszym okrążeniu bieżącej sesji):
- lokalne minimum prędkości ze spadkiem ≥ 20 km/h w oknie ±30 punktów (cyklicznie, przez linię mety);
- zakres: od początku hamowania przed szczytem (pierwszy punkt wstecz od szczytu z hamulcem > 0,10; gdy brak danych hamulca — punkt 30 przed szczytem) do pierwszego punktu za szczytem z gazem ≥ 0,80 (gdy brak — 30 za szczytem);
- numeracja Z1, Z2, … w kolejności jazdy od linii mety; mapa zakrętów zapamiętywana dla toru i auta i przeliczana tylko przy nowym rekordzie.

**Porównanie** okrążenia A z odniesieniem B:
- krzywa delty: `t_A(i) − t_B(i)` dla i = 0..499;
- dla każdego zakrętu: strata = `delta(wyjście) − delta(wejście)` [s]; punkt hamowania A − B [m] (dodatnie = A hamuje wcześniej); punkt wejścia na gaz A − B [m] (dodatnie = później); prędkość w szczycie A − B [km/h];
- komentarze PL/EN: hamowanie ≥ 8 m wcześniej → „hamujesz ok. N m wcześniej”; prędkość w szczycie ≥ 3 km/h niższa → „w szczycie wolniej o N km/h”; gaz ≥ 8 m później → „gaz ok. N m później”; strata > 0,05 s bez żadnego z powyższych → „tracisz na wyjściu”;
- wynik posortowany malejąco po stracie.

## 5. Na żywo (LiveDelta i podsumowanie)

- W trakcie okrążenia: `delta = CurrentLapTime − t_B(d)`, gdzie `t_B(d)` to czas odniesienia interpolowany w bieżącym dystansie; przewidywany czas okrążenia = `czas_B + delta`. Brak odniesienia → `null` (UI: „—”).
- Po zamknięciu kwalifikowanego okrążenia: `LapSummary` — czas, różnica do odniesienia, 3 zakręty o największej stracie z komentarzami.
- Odniesienie na żywo: typ wybrany dla toru i auta (najlepsze w sesji / rekord / konkretne okrążenie); zmiana w UI działa od razu.
- Okno pit-stopu (doprecyzowanie §6.6 specu): „najpóźniej na okrążeniu X”, X = bieżące okrążenie + ⌊(FuelLeft − rezerwa × śr. zużycie) / śr. zużycie⌋; brak danych paliwa → ukryte.

## 6. Zapis (TelemetryStore)

- Plik `%APPDATA%\PitChief\sessions.db`, `Microsoft.Data.Sqlite`, tryb WAL, tabela `schema_version`.
- Tabele:
  - `sessions(id, game, track, car, session_type, driver, started_at, last_lap_at)`
  - `laps(id, session_id, number, time_ms, valid, pit, coverage, recorded_at, points BLOB)` — punkty: 500 × [dystans, czas, prędkość, gaz, hamulec, bieg, kierownica, x, z] jako float32
  - `track_cars(game, track, car, length_m, corners JSON, record_lap_id)`
  - `references(game, track, car, kind, lap_id)` — kind: `session_best` | `record` | `lap`
- Ciągłość sesji: nowy SessionKey o tej samej grze, torze, aucie i typie sesji w ciągu 5 minut od `last_lap_at` ostatniej sesji dopisuje się do niej (restart CrewChief przez watchdoga nie rozbija treningu).
- Retencja: w sesji 60 ostatnich okrążeń; zawsze zachowane: najlepsze w sesji, rekord toru i auta, okrążenia wskazane w `references`.
- Replay: przechodzi przez analizę na żywo, **nie** zapisuje do bazy.

## 7. Widoki (Liquid Glass, wzorzec makiety)

**Na żywo:**
- pasek delty (kapsuła: zielona przy zysku, czerwona przy stracie, wartość ±s.mmm, przewidywany czas) + wybór odniesienia;
- karty: pozycja w klasie; okrążenie N/M lub pozostały czas; ostatnie (zielone przy poprawie) i najlepsze (fioletowe) okrążenie; luka przed/za; flaga;
- paliwo: litry, śr. zużycie, okrążenia na zapasie, do mety, okno pit-stopu;
- karta „Ostatnie okrążenie vs odniesienie” (3 zakręty, komentarze);
- mapa toru: kontur z x/z odniesienia, kropka auta, zaznaczone 3 zakręty;
- log radia;
- odświeżanie ~10 Hz; bez telemetrii — „Czekam na telemetrię z gry…”.

**Telemetria:**
- lista sesji (gra, tor, auto, data, liczba okrążeń, najlepszy czas) → okrążenia sesji (oznaczenia: nieważne, pit, najlepsze); aktualizacja na bieżąco w trakcie sesji;
- wybór A i B (B: dowolne okrążenie tego samego toru i auta z dowolnej sesji, najlepsze w sesji, rekord);
- wykresy uPlot (biblioteka dołączona lokalnie, bez CDN), wspólna oś dystansu i kursor: delta, prędkość A/B, gaz, hamulec; zoom zaznaczeniem, reset dwuklikiem;
- mapa toru pokolorowana stratą (zielony → czerwony); klik w zakręt przewija wykresy;
- tabela zakrętów posortowana po stracie.

Pasek boczny: „Na żywo” i „Telemetria” aktywne; „Ustawienia” nadal „wkrótce”.

## 8. Obsługa błędów

| Sytuacja | Reakcja |
|---|---|
| Baza uszkodzona | Przeniesienie do `sessions.db.broken-<data>`, nowa baza, komunikat w Telemetrii i Diagnostyce |
| Baza zablokowana / błąd zapisu | Analiza na żywo działa dalej; zapis ponawiany przy następnym okrążeniu; komunikat |
| Brak x/z | Brak mapy (ekrany działają bez niej) |
| Brak gazu/hamulca | Puste serie; zakręty bez punktów hamowania/gazu (zakres ±30 punktów), strata liczona |
| Skok/cofnięcie `CurrentLap`, zmiana sesji | Bieżące okrążenie odrzucone |

## 9. Testy

- Jednostkowe na danych z nagrań AC (M0 i `session-20261031-220949.pcrec`, skopiowanych jako fixtures): przeliczenie na 500 punktów, kwalifikacja, zakręty (stała liczba i kolejność na Monzy), porównanie z wynikami referencyjnymi, LiveDelta, ciągłość sesji, odrzucanie okrążeń.
- Baza na pliku tymczasowym: zapis, odczyt, retencja, odzysk po uszkodzeniu.
- bUnit: pasek delty, karty, wybór odniesienia, lista sesji i okrążeń.
- Integracyjny: replay nagrania przez most, TelemetryService i analizę — liczba okrążeń, czasy, zakręty.
- Test w grze (AC): kilka okrążeń, delta w trakcie, porównanie po sesji.

## 10. Kolejność budowy

| Etap | Zakres |
|---|---|
| T1 | `PitChief.Telemetry`: LapRecorder, przeliczanie i kwalifikacja |
| T2 | Zakręty i LapAnalyzer |
| T3 | TelemetryStore (SQLite, ciągłość sesji, retencja, odzysk) |
| T4 | TelemetryService: LiveDelta, LapSummary, odniesienia, podpięcie do mostu |
| T5 | Ekran Na żywo |
| T6 | uPlot + ekran Telemetria |
| T7 | Test integracyjny na nagraniu i test w grze |
