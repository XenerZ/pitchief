# PitChief M3: ekran Ustawienia — uzupełnienie specu

- Data: 2026-11-02
- Status: zaakceptowany projekt, spec do review
- Uzupełnia: `docs/superpowers/specs/2026-10-30-pitchief-design.md` (§6.3 Settings, §6.6 widok Ustawienia, §7 błędy, §8 testy). Tam, gdzie ten dokument mówi inaczej, obowiązuje ten dokument.
- Kontekst: M0 (`docs/superpowers/spikes/2026-10-30-m0-findings.md`, szczególnie E6 bindowania i E7 zapis przy zamknięciu), istniejący `ProfileStore` (`src/PitChief.Settings/ProfileStore.cs`), kroki startu `ProfileLaunchStep` i `BridgeLaunchStep`.

## 1. Cel

Każde ustawienie CrewChief da się znaleźć i zmienić w PitChief, po polsku albo angielsku. Po „Zastosuj” zmiana działa bez ręcznego restartu. PitChief nigdy nie traci ustawień CrewChief.

### Decyzje użytkownika

| Temat | Decyzja |
|---|---|
| Budowa ekranu | Wariant A: schemat w repozytorium + jeden ogólny ekran rysujący kontrolki według typu. |
| Przypisywanie przycisków | Pełne: okno „naciśnij przycisk” z nasłuchem DirectInput, zapis do `Profiles\ControllerData\<profil>.json`. |
| Teksty | PL i EN dla wszystkich kluczy. Polskie etykiety i opisy przygotowuje Claude na podstawie angielskich opisów `#klucz` z profilu. |

### Poza zakresem

Telefon (M6), overlay (M7), pełna stawka i rywale, inżynier AI, motyw jasny. Edycja `user.config` CrewChief (M0/E7: zmienia go sam CrewChief).

## 2. Źródła danych (potwierdzone na tej instalacji)

| Plik | Co daje |
|---|---|
| `<folder CC>\CrewChiefV4.exe.config` | 558 elementów `<setting name=… serializeAs=…><value>…</value>` — klucze, wartości domyślne, typ wywnioskowany z wartości. |
| `Documents\CrewChiefV4\Profiles\<profil>.json` | `{ "userSettings": { klucz: wartość, "#klucz": "opis EN" } }`. Wartości zapisane w profilu nadpisują domyślne. |
| `Documents\CrewChiefV4\Profiles\ControllerData\<profil>.json` | `{ devices: [{deviceName, deviceType, guid}], buttonAssignments: [{action, deviceGuid, buttonIndex, usePovData, povValue, opponentDataCommand, availableAction}] }`. Klawiatura: `guid 6f1d2b61-d5a0-11cf-bfc7-444553540000`, `deviceType 19`. |

Dozwolone wartości list `*_listprop` (np. `tts_setting_listprop`, `interrupt_setting_listprop`, `naudio_output_interface_listprop`, `enable_simple_incident_detection_listprop`) nie występują w tych plikach — wpisujemy je ręcznie w dopiskach schematu.

## 3. Schemat

Dwa pliki w `src/PitChief.Settings/Schema/` (zasoby osadzone):

- **`settings-schema.generated.json`** — tworzony przez `tools/SchemaGen`: `key`, `type` (`bool` / `int` / `float` / `string` / `enum` / `path`), `default`, `games`, `descriptionEn`. `games` z prefiksu klucza (`acc_`, `ace_`, `acs_`/`ac_`, `rf2_`, `lmu_`, `iracing_`, `r3e_`, `ams2_`/`pcars_`, `f1_`, …; tabela prefiksów w kodzie generatora), bez prefiksu = wszystkie gry. Typ `path` dla kluczy kończących się na `_path`, `_exe`, `_folder`.
- **`settings-schema.overrides.json`** — ręczne dopiski: `group`, `level` (`core` / `advanced`, domyślnie `advanced`), `labelPl`, `labelEn`, `descriptionPl`, `options` (dla `enum`: wartość + etykieta PL/EN), `min`/`max`/`step`, `type` (poprawka wniosku generatora), `managed` (patrz §4). Generator nigdy nie nadpisuje tego pliku; wypisuje listę kluczy bez dopisków.

`SchemaCatalog` łączy oba pliki w rekord `SettingDefinition`. Brak `labelEn` → etykieta z klucza (`tts_setting_listprop` → „Tts setting”).

**Grupy** (kolejność stała): Ogólne · Dźwięk i urządzenia · Spotter · Komunikaty · Paliwo i strategia · Opony, hamulce, uszkodzenia · Flagi i kary · Pit-stop i makra · Rozpoznawanie mowy · Sterowanie · Ustawienia gier · Overlay/VR · Zaawansowane · Nowe / nieskategoryzowane.

**Nieznane klucze** (w profilu, ale nie w schemacie, np. po aktualizacji CC): grupa „Nowe / nieskategoryzowane”, opis EN z `#klucz`, kontrolka po typie wartości JSON. Klucze `#…` nigdy nie są ustawieniami.

## 4. Klucze zarządzane przez PitChief

Kroki startu nadpisują przy każdym starcie CC: `run_immediately`, `minimize_on_startup`, `minimize_to_tray` (`ProfileLaunchStep`) oraz `enable_mqtt_telemetry`, `enable_shared_memory`, `mqtt_topic_drivername`, `update_interval` (`BridgeLaunchStep`). W schemacie mają `managed: true`: ekran pokazuje je tylko do odczytu z podpisem „ustawiane przez PitChief”. Lista w schemacie jest testowana na zgodność z kluczami obu kroków.

## 5. Model wartości i szkic

- Wartość efektywna = szkic ?? profil ?? domyślna ze schematu.
- „Zmienione” = efektywna ≠ domyślna. „Przywróć domyślne” wpisuje do szkicu wartość domyślną.
- `SettingsDraft` (na profil): mapa `klucz → nowa wartość`, licznik N, „Odrzuć zmiany”. Edycja do wartości równej zapisanej w profilu usuwa wpis ze szkicu.
- Zapis zmienia tylko klucze ze szkicu (przez `ProfileStore.ApplyOverrides`); kolejność kluczy, opisy `#…` i nieznane klucze zostają bez zmian.
- Walidacja przy edycji: liczby w `min`/`max`, `enum` tylko z `options`, `path` — ostrzeżenie (nie błąd), gdy ścieżka nie istnieje.
- Szkic przypisań przycisków jest częścią tego samego szkicu (licznik N obejmuje oba).

## 6. Profile

`ProfileManager` (na `ProfileStore`):

- lista; nowy (kopia `defaultSettings.json` albo kopia bieżącego); duplikuj; zmień nazwę; usuń;
- zmiana nazwy i usunięcie obejmują `ControllerData\<profil>.json`;
- nie można usunąć ani przemianować profilu, na którym CC właśnie działa, ani `defaultSettings`;
- nazwy: bez znaków niedozwolonych w nazwie pliku, unikalne bez względu na wielkość liter (polskie znaki i spacje dozwolone — M0/E4);
- usunięcie: kopia do `backups\` przed usunięciem;
- domyślny profil dla gry: `AppSettings.DefaultProfiles` (`gameId → profil`); ekran Start wybiera go po zmianie gry.

## 7. Przypisywanie przycisków

- Lista akcji z `buttonAssignments` profilu (nazwa akcji z dopiskiem PL/EN w schemacie, sekcja `actions` w pliku dopisków). Przy każdej: urządzenie i przycisk albo „nieprzypisane”, „Przypisz”, „Usuń przypisanie”.
- Okno „naciśnij przycisk”: nasłuch wszystkich urządzeń DirectInput (kierownice, pedały, przyciski, klawiatura), pierwszy wciśnięty przycisk albo kierunek POV wygrywa, limit 10 s, Esc anuluje. Gdy ten sam przycisk jest już przypisany do innej akcji — pytanie „Przenieść?”.
- Zapis: `deviceGuid`, `buttonIndex`, `usePovData`, `povValue`; urządzenie dopisywane do `devices`, jeśli go brak (`deviceName`, `deviceType`, `guid` z DirectInput). Pozostałe pola i akcje bez zmian.
- `IButtonListener` w Core (zdarzenie `ButtonPressed(deviceGuid, deviceName, deviceType, buttonIndex, pov)`), implementacja w Host na **Vortice.DirectInput**. Brak urządzeń albo błąd DirectInput → komunikat w oknie; klawiatura działa zawsze.

## 8. Zastosowanie zmian (`ApplyCoordinator`)

Maszyna stanów z §6.3 głównego specu, bez zmian w przejściach:

```
Brak zmian ──edycja──► Szkic ──Zastosuj──┬─ CC nie działa ─► Zapis ─► Brak zmian | Błąd
                                         ├─ poza torem / w boksie ─► Stosowanie
                                         └─ na torze ─► pytanie ─┬─ „Teraz” ─► Stosowanie
                                                                  └─ „W boksie” ─► Oczekuje
Oczekuje ──(InPitlane albo brak telemetrii > 10 s)──► Stosowanie
Stosowanie: stop CC → kopia + zapis profilu i ControllerData → start CC (ta sama gra i profil) ──► Brak zmian | Błąd
```

- „Na torze”: telemetria płynie, `InPitlane=false`, sesja trwa.
- Stop i start przez istniejący supervisor; watchdog nie traktuje tego restartu jako awarii.
- Kopie: `backups\` (10 ostatnich na profil, osobno dla `ControllerData`), zapis atomowy (plik tymczasowy + zamiana). Przycisk „Cofnij ostatnie zastosowanie” przywraca kopię tą samą ścieżką (stop → zapis → start).
- Zmiany profilu, na którym CC nie działa, zapisują się od razu, bez restartu.
- Pasek „Oczekujące zmiany: N” widoczny na wszystkich stronach, z „Zastosuj teraz” i „Anuluj”.
- Edycja w stanie „Oczekuje” dokłada się do szkicu; w stanie „Stosowanie” edycja jest zablokowana.

## 9. Ustawienia PitChief

Sekcja „PitChief” na tej samej stronie, bez szkicu — zapis od razu (`AppSettingsStore`): język (PL/EN), folder CrewChief (z walidacją: jest `CrewChiefV4.exe`), port MQTT (1024–65535; zmiana działa przy następnym starcie CC — podpis), nazwa kierowcy w temacie MQTT, domyślne profile dla gier, podmiana skrótów (istniejąca akcja z ekranu Start).

## 10. Interfejs `/settings`

- Pasek boczny: „Ustawienia” aktywne.
- Góra: wybór gry (filtr: ustawienia tej gry + wspólne), wybór profilu z menu profili (nowy, duplikuj, zmień nazwę, usuń, ustaw jako domyślny dla gry), wyszukiwarka (etykieta PL i EN, opis, nazwa klucza), przyciski „Odrzuć” i „Zastosuj (N)”.
- Lewa kolumna: grupy z liczbą zmienionych; „Przyciski” i „PitChief” jako osobne pozycje.
- Treść grupy: najpierw `core`, potem zwinięte „Zaawansowane”. Wiersz: etykieta, opis (rozwijany), kontrolka (przełącznik / pole liczby lub suwak przy `min`+`max` / lista / pole tekstowe / ścieżka z „Przeglądaj”), znaczek „zmienione”, „przywróć domyślne”, nazwa klucza drobnym drukiem.
- Wygląd zgodny z resztą aplikacji (Liquid Glass, ciemny motyw).

## 11. Błędy

| Sytuacja | Zachowanie |
|---|---|
| Brak folderu CC albo `exe.config` | Ekran pokazuje komunikat i odsyła do sekcji „PitChief”; schemat działa bez wartości domyślnych z instalacji (domyślne ze schematu). |
| Uszkodzony JSON profilu albo `ControllerData` | Nie zapisujemy; komunikat z propozycją przywrócenia ostatniej kopii. |
| Błąd zapisu | Szkic zachowany, CC startuje na poprzednim stanie profilu, komunikat z przyczyną, wpis w logu. |
| CC nie wstaje po zastosowaniu | Istniejąca ścieżka watchdoga (3 próby w 5 min); szkic już zapisany, kopia dostępna przez „Cofnij”. |
| Profil zmieniony z zewnątrz w trakcie edycji | Przed zapisem porównanie z odczytem z chwili otwarcia; przy różnicy szkic nakłada się na nowy stan pliku (zmieniamy tylko klucze szkicu). |

## 12. Testy

**Jednostkowe** (xUnit, pliki tylko w katalogach tymczasowych):

- odczyt → zapis bez zmian daje plik semantycznie identyczny (kopie `Assetto.json`, `LMU.json`, `defaultSettings.json` i ich `ControllerData` jako dane testowe);
- `SchemaGen` na kopii `exe.config` i profilu: liczba kluczy, typy, gry z prefiksów, nienadpisywanie dopisków;
- `SchemaCatalog`: łączenie, nieznane klucze, klucze `#…`, lista `managed` zgodna z krokami startu;
- `SettingsDraft`: wartość efektywna, „zmienione”, przywracanie, walidacja;
- `ProfileManager`: wszystkie operacje, blokady, kopie;
- `ControllerBindings`: przypisanie, przeniesienie, usunięcie, dopisanie urządzenia;
- `ApplyCoordinator`: każde przejście z §8, błąd zapisu, „Cofnij”.

**UI** (bUnit): wyszukiwarka, filtr gry, „Zaawansowane”, licznik „Zastosuj (N)”, pytanie na torze, pasek „Oczekujące zmiany”, okno przycisku z atrapą `IButtonListener`, sekcja PitChief.

**Ręczny test w grze** (AC): zmiana ustawienia na torze z „W boksie”, przypisanie przycisku na kierownicy i sprawdzenie w oknie CrewChief, „Cofnij”.

## 13. Kolejność prac (do planu)

1. Schemat: `SchemaGen`, pliki schematu, `SchemaCatalog` (z dopiskami PL/EN).
2. `SettingsDraft` i wartości efektywne.
3. `ProfileManager`.
4. `ControllerBindings` i `IButtonListener` (Vortice.DirectInput).
5. `ApplyCoordinator` i pasek „Oczekujące zmiany”.
6. Strona `/settings`: ustawienia CC.
7. Strona `/settings`: profile, przyciski, sekcja PitChief, domyślny profil na ekranie Start.
8. Test w grze i raport.
