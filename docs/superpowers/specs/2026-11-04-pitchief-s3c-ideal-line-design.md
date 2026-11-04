# PitChief S3c: linia idealna wyliczona z toru

- Data: 2026-11-04
- Status: projekt zaakceptowany w rozmowie (2026-11-04), spec do review
- Uzupełnia: `docs/superpowers/specs/2026-11-03-pitchief-s3-comparisons-design.md`. Tam linia liczona fizycznie była
  „poza zakresem”; ten dokument ją dodaje. Tam, gdzie mówi inaczej, obowiązuje ten dokument.
- Kontekst: po S3 PitChief ma krawędzie toru (`TrackGeometry`: linia + lewa/prawa krawędź; AC z `fast_lane.ai`, inne gry
  z korytarza przejazdów, `TrackDataService`), wspólną siatkę okrążeń (`ComparableLap`, 500 punktów), wzorce B
  (`ReferenceCatalog`), mapę z odtwarzaczem (`RacingLineMap`, `LapPlayer`) i trenera (`Coach`).

## 1. Cel

Wyliczyć z samego toru linię jazdy i jej profil prędkości — niezależnie od tego, jak dobrze jeździ kierowca — i
porównać z nią jego okrążenie: na mapie (z „duchem” w odtwarzaczu), na wykresach, w mini-sektorach i w podpowiedziach
trenera. Obecne „Optymalne” (sklejone z najlepszych mini-sektorów rzeczywistych przejazdów) zostaje bez zmian; linia
idealna jest osobnym wzorcem.

### Decyzje użytkownika (2026-11-04)

| Temat | Decyzja |
|---|---|
| Metoda | **Najmniejsza krzywizna** w granicach toru, potem profil prędkości. Optymalizacja czasu okrążenia — poza zakresem (możliwe rozszerzenie później). |
| Osiągi auta | **Z telemetrii kierowcy** (górny zakres tego, co auto pokazało), wartości szacunkowe, gdy danych mało. Zapisane jako osobny, nazwany **profil osiągów auta** — pod przyszły moduł doboru ustawień auta. |
| Użycie | **Tylko analiza** (Telemetria). Podpowiedzi na żywo — razem z własnym spotterem, w osobnym etapie. |

### Poza zakresem

Optymalizacja minimalnego czasu, model opon/aerodynamiki, tory punkt-punkt, podpowiedzi na żywo, zapis historii
profilu osiągów (dojdzie z modułem ustawień).

## 2. Obliczenia

Nowa przestrzeń `PitChief.Telemetry.Ideal`.

### 2.1 Tor dla optymalizacji

- Wejście: `TrackGeometry` z `TrackDataService` (AC: linia AI z `fast_lane.ai` + szerokości; inne: korytarz).
- Linia odniesienia przepróbkowana równomiernie co **5 m** (zamknięta pętla); w każdym punkcie normalna i dostępne
  przesunięcie w bok α ∈ [−szerokość_lewa + **1,0 m**, szerokość_prawa − **1,0 m**] (margines = pół szerokości auta).
- Brakujące krawędzie (NaN) uzupełniane liniowo z sąsiednich punktów; dziura dłuższa niż **3 %** toru → brak linii
  idealnej.

### 2.2 Linia najmniejszej krzywizny (`MinCurvatureLine`)

- Punkt linii: p_i = r_i + α_i·n_i. Minimalizowana suma Σ |p_{i−1} − 2p_i + p_{i+1}|² (przy równych odstępach
  proporcjonalna do sumy kwadratów krzywizny), przy ograniczeniach α_i jak wyżej.
- Rozwiązanie bez zewnętrznych bibliotek: iteracyjnie po punktach (funkcja celu jest kwadratowa względem każdego α_i —
  minimum w postaci zamkniętej, obcięte do granic), na zamkniętej pętli, do zbieżności (zmiana < **1 cm**) albo
  **2000** przejść. Zawsze w granicach toru.
- Wynik: punkty linii (X, Z), krzywizna w każdym punkcie (z trzech sąsiednich), długość łuku.

### 2.3 Profil osiągów auta (`CarPerformance`)

- Z okrążeń gracza danym autem (`game` + `car`, wszystkie tory; nie `Partial`, nie pit), z siatki 500 punktów:
  prędkość v, przyspieszenie wzdłużne a_x = dv/dt (wygładzone ±2 punkty), przyspieszenie boczne a_y = v²·κ (κ z X/Z
  toru jazdy gracza, wygładzone).
- Przedziały prędkości co **20 km/h**; w każdym: boczne a_y,max, hamowanie a_brk,max, przyspieszenie a_acc,max =
  **98. percentyl**. Przedział bez danych — z sąsiednich (interpolacja; poza zakresem — skrajny przedział).
- ≥ **3** okrążenia → `Measured` (z liczbą okrążeń); mniej → `Estimated` z wartościami ogólnymi: boczne **1,2 g**,
  hamowanie **1,0 g**, przyspieszenie **0,4 g** (malejące do 0 przy prędkości maksymalnej z danych albo 250 km/h).
- Prędkość maksymalna auta: 99. percentyl prędkości z okrążeń (szacunkowo 250 km/h).
- Typ jest publiczny i nazwany (`CarPerformance`: przedziały, źródło, liczba okrążeń) — do użycia przez przyszły moduł
  ustawień; teraz liczony w pamięci.

### 2.4 Profil prędkości (`SpeedProfile`)

- Granica w zakręcie: v_i ≤ √(a_y,max(v) / |κ_i|) (iteracyjnie, bo a_y,max zależy od v), ≤ prędkość maksymalna.
- Przejście do przodu: v_{i+1}² ≤ v_i² + 2·a_acc(v)·√(1 − (a_y/a_y,max)²)·Δs; do tyłu: v_{i−1}² ≤ v_i² +
  2·a_brk(v)·√(1 − (a_y/a_y,max)²)·Δs (elipsa przyczepności); pętla zamknięta (dwa obiegi).
- Czas: Σ Δs / v̄; czas teoretyczny okrążenia.

### 2.5 Wynik jako okrążenie (`IdealLapBuilder`)

- `ComparableLap` ze źródłem **`ComparableSource.Ideal`**, na siatce gracza (i·L/500): dystans każdego punktu linii
  idealnej = rzut na linię odniesienia, przeskalowany do długości toru A; X, Z, prędkość, czas z profilu.
- Kanały pedałów z profilu: **Brake = 1** tam, gdzie auto hamuje na limicie (a_x < −**0,3 g**), **Throttle = 1** tam,
  gdzie przyspiesza albo jedzie z prędkością maksymalną, inaczej 0; bieg i kierownica NaN. Dzięki temu działają
  znaczniki, komentarze zakrętów i trener.
- Dodatkowo: `IdealSummary` (czas, źródło osiągów, liczba okrążeń w profilu).
- Wynik zapamiętany w pamięci według (gra, tor, auto, liczba punktów i długość krawędzi, liczba okrążeń w profilu,
  długość toru A).

## 3. Interfejs (Telemetria)

- Zakładka B **„Idealna”** (`#ref-tab-ideal`) obok „Optymalne” i „Linia AI”; wyłączona z podpowiedzią, gdy nie ma
  krawędzi toru („Potrzebne krawędzie toru: plik toru gry albo kilka okrążeń”).
- Podsumowanie pod paskiem (`#ideal-summary`): „Idealna 1:00,84 · potencjał −1,09 s · osiągi auta: zmierzone
  (12 okrążeń)” / „szacunkowe”. Potencjał względem najlepszego ważnego okrążenia gracza (jak przy „Optymalne”).
- Mapa: linia idealna jako B, jej punkty hamowania jako kreski w poprzek toru; w odtwarzaczu „duch” B jedzie po linii
  idealnej z teoretyczną prędkością; przycisk B w legendzie ją chowa; „Linia AI” pozostaje osobnym przełącznikiem.
- Wykresy, mini-sektory, tabela zakrętów i trener — względem linii idealnej, bez zmian w ich kodzie.
- Etykieta B: „Idealna”.

## 4. Błędy

| Sytuacja | Zachowanie |
|---|---|
| Brak krawędzi (LMU < 3 okrążeń, AC bez pliku i przejazdów) | Zakładka wyłączona z podpowiedzią. |
| < 3 okrążeń tym autem | Linia liczona, prędkości szacunkowe; dopisek „szacunkowe”. |
| Dziura w krawędziach > 3 % toru | Brak linii idealnej, zakładka wyłączona z podpowiedzią. |
| Tor nie jest zamkniętą pętlą | Brak linii, wpis w logu. |
| Brak zbieżności | Limit przejść, najlepszy wynik (zawsze w granicach). |
| Błąd danych / wyjątek | Wpis w logu, zakładka wyłączona; reszta porównania działa. |

## 5. Testy

- Okrąg o stałym promieniu z szerokością: linia na zewnętrznej krawędzi (minus margines), prędkość = √(a/κ) wszędzie.
- Prosta → nawrót → prosta: szczyt przy wewnętrznej krawędzi, wejście i wyjście po zewnętrznej; hamowanie kończy się
  przed szczytem, gaz po nim.
- Linia nigdy poza krawędziami minus margines; NaN w krawędziach uzupełniane, dziura > 3 % → brak.
- `CarPerformance` z syntetycznych okrążeń o znanym a_y i hamowaniu → wartości ±5 %; < 3 okrążenia → `Estimated`.
- Elipsa przyczepności: hamowanie w zakręcie słabsze niż na prostej.
- `IdealLapBuilder`: siatka 500 punktów, czas monotoniczny, kanały pedałów zgodne z profilem.
- Ręcznie (plik gry poza repozytorium): Monza 66 junior + profil MX5 gracza → czas teoretyczny szybszy od najlepszego
  (62,1 s), w przedziale 56–62 s; podgląd mapy (headless Edge).
- bUnit: zakładka wyłączona bez krawędzi, aktywna z krawędziami; podsumowanie z „zmierzone”/„szacunkowe”.
- Test w grze z użytkownikiem.

## 6. Etapy

Jeden plan S3c: (1) `CarPerformance`, (2) `MinCurvatureLine`, (3) `SpeedProfile`, (4) `IdealLapBuilder` + katalog
wzorców, (5) UI, (6) test w grze. Po S3c: własny spotter z modelem AI zamiast CrewChiefa (decyzja użytkownika
2026-11-04), tam także podpowiedzi linii idealnej na żywo.
