# PitChief S3: porównania — sektory, linia jazdy, okrążenie optymalne, trener

- Data: 2026-11-03
- Status: zaakceptowany projekt (rozmowa 2026-11-03), spec do review
- Uzupełnia: `docs/superpowers/specs/2026-11-02-pitchief-simhub-design.md` §6 (Porównanie sektorów, Linia jazdy) i §9 pkt 3.
  Tam, gdzie ten dokument mówi inaczej, obowiązuje ten dokument.
- Kontekst: po S2 w bazie (schemat v3) są okrążenia gracza (`laps`: 500 punktów × 9 kanałów, sektory) i rywali
  (`field_laps`: surowa ścieżka dystans/czas/X/Z/prędkość ~600 próbek, sektory, flagi). Strona Telemetria porównuje
  okrążenie A gracza z okrążeniem B gracza: wykresy uPlot zsynchronizowane po dystansie (kółko = zoom, RESET), mapa SVG
  z kolorem straty, tabela zakrętów z komentarzami (`LapAnalyzer`: hamowanie wcześniej, wolniej w szczycie, gaz
  później, strata na wyjściu). `FieldService` daje na żywo sektory i okrążenia rywali.

## 1. Cel

Pokazać kierowcy, gdzie i dlaczego traci czas: jego okrążenie na tle własnego najlepszego, najlepszego okrążenia
wybranego rywala, najszybszego zapisanego okrążenia i okrążenia optymalnego — na mapie toru z dwiema liniami,
znacznikami, mini-sektorami i podpowiedziami trenera, oraz porównać sektory kierowców na żywo i po sesji. Wzorem są
aplikacje go-fast.gg i Track Titan (porównanie z szybszymi kierowcami, znaczniki hamowania/minimum/gazu na mapie,
analiza odcinków, wskazanie największych błędów z poradą).

### Decyzje użytkownika (2026-11-03)

| Temat | Decyzja |
|---|---|
| Kto z kim | A = zawsze okrążenie gracza. B do wyboru: moje najlepsze, najlepsze wybranego rywala, najszybsze zapisane (najszybsza linia), optymalne. |
| Optymalne okrążenie | Sklejone z najszybszych mini-sektorów wszystkich zapisanych okrążeń (realny czas, każda gra). Fizycznie liczona linia — poza zakresem. |
| Dane toru | AC: krawędzie i linia AI z pliku toru `fast_lane.ai`. **LMU: pełna linia toru z przejazdów** (korytarz ze wszystkich aut + linia AI z mediany przejazdów AI), bo pliki torów LMU są zaszyfrowane. Każda inna gra jak LMU. |
| Elementy analizy | Znaczniki na mapie, mini-sektory, podpowiedzi trenera, porównanie sektorów na żywo — wszystkie. |
| Wzór | go-fast.gg, Track Titan. |
| Podział | Jedna specyfikacja, dwa plany: **S3a** porównania, **S3b** optymalne + dane toru + trener. |
| Reprezentacja | Okrążenia rywali przeliczane na wspólną siatkę 500 punktów (jak okrążenia gracza). |

### Poza zakresem

Linia liczona fizycznie (min. krzywizna + profil prędkości), gaz/hamulec/kierownica rywali (SimHub ich nie podaje),
odtwarzanie okrążenia jako animacja, wideo, porównanie rywala z rywalem, odszyfrowywanie plików gier.

## 2. Dane i analiza

### 2.1 `ComparableLap` (S3a)

Wspólna postać każdego okrążenia do porównań: `Points` (500 × `LapPoint` na siatce dystansu, jak `RecordedLap`),
`Source` (`PlayerLap`, `FieldLap`, `Optimal`, `AiLine`), `DriverName`, `Car`, `CarClass`, `LapTimeSeconds`,
`Sectors`, `Number`, `SessionId`, `Valid`, identyfikator źródła (id okrążenia w `laps` / `field_laps`).

- Okrążenie gracza: punkty z bazy bez zmian.
- Okrążenie rywala: `FieldLapResampler` przelicza surową ścieżkę na siatkę: czas, prędkość, X, Z interpolowane
  liniowo po dystansie; `Throttle`, `Brake`, `Gear`, `Steering` = NaN. Próbki z NaN pomijane; dziura w siatce dłuższa
  niż 3 % toru → NaN w tym miejscu. Czas ostatniego punktu siatki dociągany do czasu okrążenia.
- Rywal nadaje się do porównania, gdy: nie `Partial`, pokrycie siatki ≥ 85 % (jak `TelemetryService.AnalysisCoverage`),
  ma współrzędne (bez nich nadaje się do wykresów i tabeli, nie do mapy).

### 2.2 Wzorce B (S3a; „Optymalne” i „Linia AI” w S3b)

Wszystkie z tego samego toru (`game`, `track`) i auta co A; gdy brak — z tej samej klasy (`car_class`); w wyborze
widać, które to auto.

1. **Moje** — dowolne okrążenie gracza (jak dziś), domyślnie najlepsze („Rekord”).
2. **Rywale** — lista kierowców z zapisanych sesji, przy każdym jego najlepsze nadające się okrążenie (rozwijane:
   każde jego okrążenie).
3. **Najszybsze** — najszybsze nadające się okrążenie kogokolwiek (gracz albo rywal).
4. **Optymalne** (S3b) — §4.1.
5. **Linia AI** (S3b) — §4.2/§4.3.

### 2.3 Porównanie i znaczniki

- `LapAnalyzer.Compare(A, B, corners)` bez zmian: delta po dystansie, straty na zakrętach.
- `SpeedMarkers` (nowe): dla każdego zakrętu i każdego okrążenia z samej prędkości — **początek hamowania** (ostatnie
  maksimum prędkości przed szczytem, od którego spadek przekracza 5 km/h), **minimum** (najniższa prędkość w zakręcie)
  i **ponowny gaz** (pierwszy punkt po minimum, od którego prędkość rośnie trwale o ≥ 3 km/h). Dla porównania z
  rywalem komentarze zakrętów („hamujesz N m wcześniej”, „wolniej w szczycie”, „gaz N m później”) liczone z
  `SpeedMarkers` u obu; dla gracz–gracz zostaje obecna logika kanałów gazu/hamulca.
- **Mini-sektory:** 20 równych odcinków dystansu. Dla każdego czas A, czas B, różnica (z delty), minimalne prędkości;
  suma różnic = różnica czasu okrążenia.

## 3. Interfejs (S3a)

### 3.1 Telemetria — linia jazdy

Od góry, pod wyborem sesji i okrążenia A:

1. **Pasek porównania:** A = okrążenie gracza; B: zakładki „Moje”, „Rywale”, „Najszybsze” (S3b: „Optymalne”,
   „Linia AI”). Przy B: czas, kierowca, auto, różnica do A. Nieaktywna zakładka z podpowiedzią, gdy brak okrążeń.
2. **Mapa (duża karta):** linia A (pomarańczowa) i B (niebieska); pod liniami pas mini-sektorów (zielony = A zyskuje,
   czerwony = traci, intensywność od wielkości); znaczniki A i B (▼ hamowanie, ● minimum, ▲ gaz); numery zakrętów.
   Klik zakrętu/mini-sektora → zoom na fragment ±150 m; kółko = zoom wokół kursora, przeciąganie = przesuw, RESET.
   Kursor wspólny z wykresami (najechanie na wykres → kropki A i B na mapie i odwrotnie); zoom mapy = zoom wykresów na
   ten sam fragment dystansu. S3b: krawędzie toru jako szary pas pod liniami, linia AI cienka przerywana (przełącznik).
3. **Wykresy:** u góry prędkość A i B oraz narastająca różnica czasu; niżej gaz, hamulec, bieg, kierownica (B tylko
   gdy B to okrążenie gracza).
4. **Tabela mini-sektorów i zakrętów:** czas A, czas B, różnica, min. prędkość A/B, komentarz; klik → zoom.
5. **Komunikaty:** brak współrzędnych → komunikat zamiast mapy (wykresy, tabela działają); SimHub < 30 Hz → dopisek
   „linie przybliżone”.

### 3.2 Porównanie sektorów

- **Na żywo:** zakładka „Porównanie” w Wynikach. Do 4 kierowców, domyślnie gracz, najszybszy w sesji, auto przed i za
  graczem; każdego można podmienić. Dla każdego: najlepsze S1/S2/S3, teoretycznie najlepsze okrążenie (suma najlepszych
  sektorów), najlepsze okrążenie, 5 ostatnich okrążeń z sektorami; pod każdą liczbą różnica do gracza; kolory jak w
  Wynikach (fiolet / zielony / żółty). Odświeżanie ≤ 4×/s z `FieldService`.
- **Zapisane:** ten sam widok w Telemetrii dla wybranej sesji (z bazy). Klik okrążenia rywala → staje się B.
- Sektory z gry, gdy podaje (LMU, gracz w AC); rywale w AC — z zegara sektorów PitChief. Okrążenia `Partial`, `InLap`,
  `OutLap` nie liczą się do najlepszych; brak sektorów → „—”.

## 4. S3b

### 4.1 Okrążenie optymalne

- Ze wszystkich nadających się okrążeń (gracz + rywale) toru i auta (brak → klasy), z wszystkich sesji.
- Dla każdego z 20 mini-sektorów najszybszy przejazd; punkty sklejone z tych odcinków (na stykach linia może przeskoczyć),
  czas = suma czasów najlepszych odcinków (narastająco). Każdy mini-sektor pamięta źródło („Frison, okr. 3”).
- Pokazywane: czas optymalny, „potencjał” względem najlepszego gracza, źródło przy mini-sektorach. Wzorzec B
  „Optymalne”. Mniej niż 2 nadające się okrążenia → nieaktywne.

### 4.2 Dane toru z AC

- `AcTrackData`: czytnik `content/tracks/<tor>/<wariant>/ai/fast_lane.ai`. Folder AC wykrywany z bibliotek Steam
  (`libraryfolders.vdf`), do zmiany w Ustawieniach → PitChief („Folder Assetto Corsa”). `TrackId` z SimHub
  (`ks_monza66-junior`) dzielony na tor i wariant na kolejnych `-`, aż istnieje folder z `ai/fast_lane.ai`; bez wariantu
  `content/tracks/<tor>/ai/fast_lane.ai`.
- Z pliku: punkty linii AI (X, Z, dystans), prędkość AI w punkcie i szerokości toru w lewo/w prawo → krawędzie
  (dwie polilinie). Linia AI jako wzorzec B: punkty na siatkę, czas wyliczony z prędkości po dystansie.
- Pierwszy krok planu: sprawdzić na nagraniu gracza, że współrzędne pliku pokrywają się z SimHub (oczekiwane: te same
  współrzędne świata gry; w razie przesunięcia/odbicia osi — przekształcenie wykryte i zapisane w specu).
- Plik brak / uszkodzony → model z przejazdów (§4.3) i wpis w logu; nigdy błąd w UI.

### 4.3 Tor z przejazdów (LMU i każda gra bez pliku toru)

- **Korytarz:** wszystkie zapisane linie na torze (gracz + rywale) względem linii odniesienia (mediana linii); dla
  każdego punktu siatki rozrzut boczny; krawędzie = skrajne przejazdy (percentyle 1–99 % + 0,5 m). Model per
  `game` + `track` w bazie, przeliczany po każdej sesji (rośnie z danymi). To krawędzie wykorzystywanego toru (z
  tarkami), nie geometria z plików gry. Mniej niż 3 pełne okrążenia → bez krawędzi, dopisek „krawędzie pojawią się po
  kilku okrążeniach”.
- **Linia AI z przejazdów:** mediana linii najszybszych okrążeń kierowców AI (każdy kierowca raz); prędkość i czas z
  tych okrążeń. Na mapie „Linia AI (z przejazdów AI)”. Czy SimHub oznacza AI — sprawdza pierwszy krok planu S3b; jeśli
  nie, AI = wszyscy rywale w sesjach offline (single player).
- AC bez `fast_lane.ai` korzysta z tego samego modelu.
- **Schemat v4:** tabela `track_models(game, track, edges BLOB, ai_line BLOB, laps_used, updated_at, PRIMARY KEY (game,
  track))` (float32 LE jak ścieżki). Migracja v3 → v4 jak v2 → v3: raz kopia `sessions.db.v3.bak`, jedna transakcja,
  nieudana → `MigrationFailed`, plik nietknięty. Okrążenia i retencja bez zmian.

### 4.3a Ustalenia z kroku 0 (2026-11-04, na danych użytkownika — obowiązują zamiast §4.2/§4.3 tam, gdzie się różnią)

- `fast_lane.ai` (Monza 66 junior): wersja 7; nagłówek `int version, int count, int lapTime, int sampleCount`; potem
  `count` × `(float x, y, z, float length, int id)`; potem `int extraCount` (= count) × 18 float. Reszta pliku (siatka
  AI) nieużywana. Współrzędne X/Z i kierunek dystansu **takie same jak w SimHub** (różnica 1–3 m = inna linia; długość
  2394 m w pliku vs 2391 m SimHub) — bez przekształcenia.
- Szerokości: extra[6] leży po stronie normalnej `(-tz, tx)` (t = kierunek jazdy w X/Z), extra[5] po przeciwnej
  (99 % punktów 4 okrążeń gracza w korytarzu ±0,5 m; odwrotnie 88 %).
- extra[0] (prędkość AI) **nie nadaje się na czas**: 43–100 km/h tam, gdzie gracz jedzie 79–186 km/h; czas z niej
  125 s zamiast ~62 s. Dlatego z pliku AC tylko **geometria** (krawędzie + linia AI na mapie); **czasowy wzorzec
  „Linia AI”** w każdej grze z przejazdów rywali (§4.3).
- SimHub nie oznacza AI (brak pola w leaderboardzie AC ani LMU, `GameSpecificData` bez takiej informacji) — AI =
  wszyscy rywale (gra offline).
- Linia AI z przejazdów zależy od auta A (ta sama reguła aut co „Rywale”), więc liczona przy porównaniu, nie zapisywana;
  `track_models` trzyma tylko korytarz toru.
- Fixture `fast_lane.ai` w testach: plik syntetyczny w tym formacie (pliki gry nie trafiają do repozytorium).
- Identyfikator gry AC w bazie: `AssettoCorsa`; `TrackId` dzielony na `-` (i `:` ze starszych sesji).

### 4.4 Trener

- Karta na górze Telemetrii: 3 największe straty A względem B (zakręt albo mini-sektor), każda z przyczyną i
  wskazówką z reguł na `SpeedMarkers` i liniach: „Hamuj ~N m później — B hamuje przy ▼”, „Szybciej przez szczyt: B ma
  +N km/h”, „Gaz N m wcześniej”, „Inny tor: B jedzie do N m szerzej na wejściu” (odległość między liniami). Tylko
  straty ≥ 0,05 s; klik → zoom na mapie. Teksty PL + EN.
- Działa z każdym wzorcem B, w każdej grze.

## 5. Błędy

| Sytuacja | Zachowanie |
|---|---|
| B bez współrzędnych | Zamiast mapy komunikat; wykresy, tabela, trener działają. |
| Brak okrążeń do wzorca | Zakładka B nieaktywna z podpowiedzią („Brak okrążeń rywali na tym torze tym autem”). |
| `fast_lane.ai` brak / uszkodzony / niezgodna wersja | Tor z przejazdów; wpis w logu; bez błędu w UI. |
| Folder AC nie znaleziony | Tor z przejazdów; w Ustawieniach podpowiedź do wskazania folderu. |
| Za mało danych na korytarz | Mapa bez krawędzi z dopiskiem. |
| Za mało okrążeń na optymalne | Zakładka „Optymalne” nieaktywna. |
| Baza niedostępna | Jak dziś (komunikat magazynu); porównania z pamięci sesji, gdzie to możliwe. |

## 6. Testy

- `FieldLapResampler`: na nagraniach AC i LMU czas z siatki = czas okrążenia (±0,05 s), dziury → NaN.
- `SpeedMarkers`: syntetyczny zakręt; okrążenie gracza i rywala z tego samego nagrania dają zbliżone znaczniki.
- Mini-sektory: suma różnic = różnica czasu okrążenia.
- Wybór wzorców B: auto, potem klasa; nadające się okrążenia; „Najszybsze” z gracza i rywali.
- Optymalne: czas = suma najlepszych mini-sektorów; źródła mini-sektorów; < 2 okrążeń → brak.
- `AcTrackData`: prawdziwy plik Monza 66 junior jako fixture (przycięty, jeśli duży); plik uszkodzony; mapowanie
  `TrackId` → folder; zgodność współrzędnych z nagraniem gracza.
- Tor z przejazdów: na nagraniu LMU (17 aut) krawędzie obejmują ≥ 98 % próbek, linia AI blisko linii rywali.
- Trener: reguły na syntetycznych parach okrążeń; próg 0,05 s.
- bUnit: zakładki B, mapa (linie, znaczniki, krawędzie, przełącznik linii AI), zoom przez zakręt, tabela, porównanie
  sektorów na żywo i zapisane, komunikaty braków.
- Test w grze z użytkownikiem po S3a i po S3b (AC; LMU jeśli użytkownik zechce).

## 7. Etapy

1. **S3a — porównania:** `ComparableLap`, `FieldLapResampler`, wzorce B (moje, rywale, najszybsze), `SpeedMarkers`,
   mini-sektory, nowa linia jazdy w Telemetrii (mapa z dwiema liniami, znaczniki, zoom, kursor wspólny, wykres
   różnicy), tabela, porównanie sektorów na żywo i zapisane.
2. **S3b — optymalne, tor, trener:** okrążenie optymalne, `AcTrackData` (krawędzie + linia AI, folder AC w
   Ustawieniach), tor z przejazdów (korytarz + linia AI dla LMU i innych gier), trener.
