# PitChief S4: własny spotter, inżynier i rozmowa głosowa (zamiast CrewChiefa)

- Data: 2026-11-04
- Status: projekt zaakceptowany w rozmowie (2026-11-04), z jedną zmianą użytkownika (§1, „Zmiana”). Spec do review.
- Kontekst: PitChief bierze dane na żywo z SimHuba (gracz + całe pole z pozycjami X/Z: `SimHubParser`,
  `RaceState`, `DriverState`, `IFieldService`, `GapTimer`, `FuelEstimate`). CrewChief V4 jest dziś używany tylko jako
  spotter (`PitChief.Bridge/Spotter`, `SpotterLaunchStep`). Ten etap zastępuje go własnym.

## 1. Cel

Własny głos w słuchawkach podczas jazdy: spotter (kto jest obok), inżynier (paliwo, odstępy, pozycja, czasy, flagi)
i — w drugim kroku — rozmowa z inżynierem na przycisk, z lokalnym modelem AI. Wszystko działa na komputerze
użytkownika, bez internetu. CrewChief zostaje jako opcja na czas przejścia, potem znika.

### Decyzje użytkownika (2026-11-04)

| Temat | Decyzja |
|---|---|
| Zakres | **Spotter na torze, inżynier wyścigowy, rozmowa głosowa.** |
| Model AI | **Lokalnie na komputerze** (RTX 3080 10 GB, i7-8700K, 32 GB RAM). |
| Głos | **Neuronowy lokalny** (Piper). |
| CrewChief | **Opcjonalny na przejście** — przełącznik w Ustawieniach; usunięcie w S4c. |
| Architektura | **Procesy pomocnicze** (opcja 1): model językowy jako osobny proces `llama-server`; rozpoznawanie mowy w procesie PitChiefa (Whisper.net). |
| **Zmiana** | **Spotter (i inżynier) nie syntezuje głosu na bieżąco.** Mówi wcześniej wygenerowanymi, zapisanymi frazami. |

### Jak rozumiem zmianę (do potwierdzenia przy review)

- Wszystkie komunikaty spottera i inżyniera to **gotowe pliki dźwiękowe**, wygenerowane raz Piperem i dołączone do
  PitChiefa. Podczas jazdy nic nie jest syntezowane, a S4a nie uruchamia w ogóle Pipera ani żadnego procesu
  pomocniczego. To daje natychmiastową reakcję spottera i zero obciążenia GPU/CPU podczas wyścigu.
- Liczby (odstępy, czasy, pozycje, okrążenia paliwa) składa się z nagranych kawałków, tak jak robi to CrewChief.
- **Rozmowa (S4b)** jest jedynym miejscem, gdzie odpowiedź jest swobodnym tekstem modelu, więc tam Piper syntezuje na
  żywo — **tym samym głosem**, którym nagrano frazy, żeby brzmiało spójnie. Jeśli użytkownik woli, żeby i rozmowa
  używała tylko nagrań (model wybiera gotową odpowiedź z listy i wstawia liczby), to jest możliwe kosztem
  swobody odpowiedzi — decyzja przy review tego dokumentu.

### Poza zakresem

Podpowiedzi linii idealnej na żywo (osobny etap po S4), odczyt pamięci gier z pominięciem SimHuba (tylko jeśli
spotter z SimHuba okaże się za wolny — §7), własne nagrania głosu użytkownika, sterowanie strategią pit stopu głosem,
inne języki niż polski i angielski.

## 2. Architektura

```
SimHub ──► RaceState / IFieldService ──► Spotter (reguły) ──┐
                                     └──► Engineer (reguły) ─┤──► RadioQueue ──► PhrasePlayer ──► słuchawki
                                                             │      (priorytety,     (NAudio, pliki z
            Przycisk ──► mikrofon ──► Whisper ──► LLM ───────┘       przerwania,      paczki głosu; S4b:
                         (S4b)        (S4b)     (llama-server,       wygaśnięcie)     + Piper na żywo)
                                                 S4b)
```

| Jednostka | Projekt | Co robi | Zależy od |
|---|---|---|---|
| `Spotter` | `PitChief.Telemetry/Spotter` | Z pozycji X/Z gracza i rywali wylicza, kto jest obok; daje `RadioCall`. Czysta logika. | `RaceState`, czas |
| `Engineer` | `PitChief.Telemetry/Engineer` | Reguły paliwa, odstępów, pozycji, czasów, flag; daje `RadioCall`. Czysta logika. | `RaceState`, `IFieldService`, `GapTimer`, `FuelEstimate` |
| `RadioCall` | `PitChief.Core/Radio` | Komunikat: id frazy, wartości do wstawienia (liczby), priorytet, czas ważności. | — |
| `PhrasePack` | `PitChief.Voice` | Wczytuje paczkę głosu (manifest + pliki) i zamienia `RadioCall` na listę klipów. | pliki paczki |
| `RadioQueue` | `PitChief.Voice` | Kolejka z priorytetami, przerywaniem, wygaśnięciem i czekaniem na wyjście z zakrętu. | `TimeProvider` |
| `PhrasePlayer` | `PitChief.Voice` | Odtwarza klipy (NAudio, wybrane urządzenie wyjścia, głośność). | NAudio |
| `RadioService` | `PitChief.Voice` | Spina wszystko; włącza/wyłącza własny spotter i CrewChiefa według Ustawień. | powyższe |
| `PhraseGen` | `tools/PitChief.PhraseGen` | Narzędzie deweloperskie: z listy fraz generuje Piperem paczkę głosu. | piper.exe (tylko u dewelopera) |
| S4b: `VoiceInput`, `LlmClient`, `ModelManager` | `PitChief.Voice` | Przycisk + mikrofon + Whisper; klient `llama-server`; pobieranie modeli i nadzór procesu. | Whisper.net, llama-server |

`PitChief.Voice` jest nowym projektem; `PitChief.Host` rejestruje `RadioService` w `CompositionRoot`.

## 3. Paczka głosu (gotowe frazy)

### 3.1 Zawartość

- Folder `assets/voice/<język>/` w repozytorium (np. `assets/voice/pl/`), kopiowany do wyjścia PitChiefa.
- `phrases.json` — manifest: wersja paczki, nazwa głosu Pipera, częstotliwość próbkowania, a dla każdej frazy:
  `id`, tekst, plik, długość w ms.
- Pliki WAV, mono, 22 050 Hz, 16 bit (to, co daje Piper). Szacunek: ~300–400 klipów, ~10–15 MB na język.
- Lista fraz do wygenerowania: `assets/voice/phrases.<język>.txt` (`id<TAB>tekst`), wersjonowana w git. To z niej
  `PhraseGen` buduje paczkę; manifest zawsze odpowiada liście.

### 3.2 Frazy

- **Spotter:** „lewa”, „prawa”, „trzy szeroko”, „wciąż lewa”, „wciąż prawa”, „czysto”, „czysto z lewej”, „czysto
  z prawej”.
- **Inżynier — zdania stałe:** „zielone, zielone”, „żółta flaga”, „niebieska flaga”, „pit stop w tym okrążeniu”,
  „ostatnie okrążenie”, „najlepsze okrążenie”, „kara”, itd. (pełna lista w `phrases.pl.txt`, powstaje w planie).
- **Inżynier — zdania z liczbą**, składane z kawałków:
  - odstęp: „przed tobą” / „za tobą” + liczba sekund (0,1–9,9 co 0,1; 10–60 co 1) + „sekundy”/„sekund”
    w poprawnej formie;
  - pozycja: „pozycja” + liczebnik porządkowy 1–40;
  - czas okrążenia: minuty + sekundy + dziesiąte („jeden dwadzieścia trzy i cztery”);
  - paliwo: „paliwa na” + liczba okrążeń 1–30 + „okrążenie/okrążenia/okrążeń”.
- Odmiana liczebników po polsku (1 / 2–4 / 5+, „dwie” vs „dwa”) jest w kodzie `PhrasePack` jako wybór id kawałka,
  nie w syntezie — każdy wariant jest osobnym nagraniem.
- Angielska paczka ma te same id fraz (inna gramatyka liczb, własna reguła w `PhrasePack`). Paczka mowy idzie za
  językiem interfejsu, z możliwością wyboru w Ustawieniach.

### 3.3 Generowanie (`PhraseGen`)

- Uruchamia deweloper (nie użytkownik): `dotnet run --project tools/PitChief.PhraseGen -- <język> <głos.onnx>`.
- Piper i głos pobiera się raz, tylko za zgodą użytkownika (reguła projektu). Przed generowaniem całości — próbka
  kilku fraz w 2–3 dostępnych polskich głosach Pipera, użytkownik wybiera głos.
- Wynik (WAV + `phrases.json`) jest commitowany. Testy sprawdzają, że każde id używane w kodzie istnieje
  w manifeście każdej paczki, a każdy plik z manifestu istnieje.
- Ponowne generowanie zmienia tylko pliki, których tekst się zmienił (tekst + głos → skrót w manifeście).

## 4. Zachowanie

### 4.1 Spotter

- Kierunek jazdy gracza: z dwóch ostatnich pozycji (min. 1 m ruchu); boki wyliczone w układzie auta.
- Bierze pod uwagę rywali w promieniu 15 m. **Obok** = odstęp wzdłuż auta < 4,5 m i odstęp w bok 1–6 m.
- Mówi „lewa” / „prawa” na początku nakładania; „trzy szeroko”, gdy są auta z obu stron; „wciąż lewa/prawa” co 3 s,
  dopóki trwa; „czysto” (lub „czysto z lewej/prawej”), gdy auto oddaliło się na > 5,5 m przez 0,3 s i nakładanie
  trwało > 0,5 s.
- Milczy w alei serwisowej, poniżej 30 km/h i przez pierwsze 2 s sesji.
- SimHub podaje pozycje rywali ~10 razy na sekundę: spotter dolicza ich ruch z prędkości i kierunku od ostatniej
  próbki (najwyżej 0,3 s do przodu).
- Komunikaty spottera mają najwyższy priorytet: przerywają inżyniera natychmiast i wygasają po 1 s.

### 4.2 Inżynier

- Paliwo: ostrzeżenia przy zapasie 5, 2 i 1 okrążenia (każde raz na stint).
- Odstępy do auta przed i za: co 2 okrążenia albo gdy zmienią się o > 0,5 s od ostatniego komunikatu.
- Pozycja po zmianie (po 3 s spokoju, żeby nie mówić przy każdej wymianie), najlepsze okrążenie, ostatnie okrążenie
  wyścigu, start („zielone”), flagi i kary — tam, gdzie SimHub je podaje (AC: część brak; to akceptujemy).
- Komunikaty zwykłe czekają, aż gracz wyjedzie z zakrętu (zakręty z `CornerDetector`/mapy toru; bez mapy — gdy
  boczne przyspieszenie < 0,3 g przez 1 s) i wygasają po 8 s.

### 4.3 Kolejka i odtwarzanie

- Priorytety: spotter > pilne inżyniera (paliwo 1 okr., kara, flagi) > zwykłe.
- Wyższy priorytet przerywa niższy w trakcie (koniec bieżącego klipu, nie słowa — klipy są krótkie); przerwany
  komunikat zwykły nie wraca.
- Ten sam komunikat (id + wartości) nie wchodzi drugi raz, dopóki pierwszy czeka.
- Wyjście: urządzenie i głośność z Ustawień; między kawałkami jednego komunikatu 40 ms ciszy.

### 4.4 Rozmowa (S4b)

- Przycisk „naciśnij i mów” (z istniejącego przypisywania przycisków, `ButtonPress`), mikrofon z Ustawień.
- Whisper „small”, język polski (lub angielski wg Ustawień), w procesie PitChiefa.
- Model: `llama-server` (llama.cpp, API zgodne z OpenAI) jako proces pomocniczy na GPU; domyślnie Bielik 4.5B Q4
  (~3 GB), do wyboru Qwen 3B i tryb CPU.
- Do modelu idzie stan wyścigu jako JSON (pozycja, odstępy, paliwo, czasy, flagi, okrążenia do końca) i 3 ostatnie
  wymiany. Polecenie systemowe: „Jesteś inżynierem wyścigowym. Odpowiadaj po polsku, najwyżej 2 zdania, tylko na
  podstawie danych.”
- Limit 80 tokenów, 6 s; cel ≤ ~3 s od puszczenia przycisku. Odpowiedź czyta Piper na żywo (ten sam głos co paczka),
  z priorytetem „pilne inżyniera”; spotter może ją przerwać.
- Model wyładowuje się po 10 min bez rozmowy; ładuje przy pierwszym naciśnięciu (lub od startu sesji, wg Ustawień).
- `ModelManager`: pobieranie Whispera, modelu, `llama-server` i Pipera **tylko po kliknięciu „Pobierz”** (pokazuje
  nazwę, źródło, rozmiar) do `%LOCALAPPDATA%\PitChief\models`, ze sprawdzeniem SHA-256; nadzór procesów; wybór GPU/CPU.

### 4.5 Ustawienia — sekcja „Głos”

- Własny spotter: wł./wył.; inżynier: wł./wył.; CrewChief jako spotter: wł./wył. (domyślnie: własny wł., CrewChief
  wył.; oba naraz są dozwolone tylko z ostrzeżeniem, że będą mówić jednocześnie).
- Urządzenie wyjścia, głośność, przycisk „Test głosu” (odtwarza „lewa… czysto”), język paczki.
- S4b: przycisk rozmowy, mikrofon, model (z rozmiarem i stanem: brak / pobieranie / gotowy), GPU/CPU,
  „Pobierz” / „Usuń”.

## 5. Błędy

| Sytuacja | Zachowanie |
|---|---|
| Brak paczki głosu lub pliku z manifestu | Komunikat pominięty, wpis w logu (raz na id); Ustawienia pokazują „Paczka głosu niekompletna”. |
| Brak urządzenia wyjścia / odłączone słuchawki | Odtwarzanie na domyślnym urządzeniu; gdy i go brak — ciche pominięcie z logiem, ponowna próba co 5 s. |
| Brak danych rywali (np. AC bez CrewChiefEx) | Spotter nieaktywny, inżynier działa bez odstępów; informacja w Ustawieniach. |
| Własny spotter wyłączony | CrewChief działa jak dziś (przełącznik). |
| S4b: brak plików modelu / Whispera | Rozmowa nieaktywna, przycisk „Pobierz”. |
| S4b: `llama-server` pada lub brak VRAM | Restart; po 3 nieudanych — rozmowa wyłączona do restartu PitChiefa; spotter i inżynier działają dalej. |
| S4b: brak mikrofonu lub przycisku | Rozmowa nieaktywna, informacja w Ustawieniach. |
| S4b: przekroczony czas odpowiedzi | Nagrana fraza „Nie wiem, powtórz”. |
| S4b: Piper pada | Restart; do tego czasu odpowiedzi tylko nagraną frazą „Nie mam teraz głosu”. |

## 6. Testy

- **Spotter:** przypadki syntetyczne (auto z lewej, z prawej, trzy szeroko, wyprzedzanie, zakręt, aleja, mała
  prędkość, rzadkie próbki 10 Hz) i nagrania `ac-field` / `lmu-field` (brak fałszywych „lewa” na prostej bez rywali).
- **Inżynier:** reguły na sztucznym `RaceState` (progi paliwa raz na stint, odstępy co 2 okr./> 0,5 s, czekanie na
  wyjście z zakrętu, wygaśnięcie).
- **Paczka:** odmiana liczebników (1, 2, 5, 12, 22, 0,1, 1,5), składanie czasu okrążenia; każde id z kodu jest
  w manifeście obu paczek; każdy plik z manifestu istnieje.
- **Kolejka:** priorytety, przerwanie, brak duplikatów, wygaśnięcie — na `StoppedTimeProvider`/sztucznym zegarze.
- **Odtwarzanie:** `IAudioOutput` z fałszywą implementacją w testach (testy nie grają dźwięku).
- **S4b:** fałszywe STT/LLM/TTS, `ModelManager` z fałszywym procesem i fałszywym pobieraniem (testy nic nie pobierają
  i nie piszą do prawdziwego `%LOCALAPPDATA%`).
- **UI:** bUnit dla sekcji „Głos”.
- **W grze:** lista kontrolna w `docs/superpowers/spikes/` (AC Monza z AI: lewa/prawa/trzy szeroko, czysto, odstępy,
  paliwo, przełącznik CrewChiefa).

## 7. Ryzyka

- **Częstotliwość danych rywali w SimHubie (~10 Hz)** może dawać spóźnione „czysto” lub migotanie przy dużych
  prędkościach. Ograniczamy to doliczaniem ruchu i histerezą; jeśli test w grze wypadnie źle, kolejny krok to
  bezpośredni odczyt pamięci gry (osobny etap).
- **Jakość polskich głosów Pipera** — dlatego wybór głosu na próbkach przed wygenerowaniem paczki.
- **Rozmiar repozytorium** — paczki WAV (~10–15 MB na język). Akceptowalne; gdyby rosło, przejście na Opus/OGG.
- **NAudio** (nowa zależność NuGet, odtwarzanie) i w S4b **Whisper.net** — dodanie pakietów wymaga zgody na pobranie.

## 8. Etapy

1. **S4a** — paczka głosu (`PhraseGen`, wybór głosu, `assets/voice/pl` i `en`), spotter, inżynier, kolejka,
   odtwarzanie, sekcja „Głos”, przełącznik CrewChiefa, test w grze. Bez modeli AI i bez syntezy na żywo.
2. **S4b** — rozmowa: przycisk, Whisper, `llama-server`, Piper na żywo, `ModelManager` z pobieraniem.
3. **S4c** — usunięcie CrewChiefa (kod `PitChief.Bridge/Spotter`, `SpotterLaunchStep`, ustawienia, licencja), gdy
   S4a sprawdzi się w grze.

## 9. Zmiany po decyzjach użytkownika (2026-11-04, w trakcie S4a)

1. **Frazy na wzór CrewChiefa.** Katalog fraz = komunikaty CrewChiefa (folder `sounds/voice/<kategoria>/<komunikat>`
   z `subtitles.csv`, licencja MIT) z tym samym id (`fuel/one_lap_fuel`) i **wszystkimi wariantami** (PitChief
   losuje wariant przy odtwarzaniu). Kategorie: acknowledge, conditions, damage_reporting, engine_monitor, flags,
   frozen_order, fuel, incidents, lap_counter, lap_times, mandatory_pit_stops, multiclass, opponents,
   overtaking_aids, pearls_of_wisdom, penalties, position, push_now, race_time, radio_check, spotter, strategy,
   timings, tyre_monitor, watched_opponents. Pominięte: rajdowy pilot (codriver, pace_notes), nazwy zakrętów
   (corners), alarm_clock, battery, driver_swaps, licence, rants, alternatywne głosy (`spotter_*`, `radio_check_*`).
   Teksty angielskie z CrewChiefa, polskie — tłumaczenie PitChiefa. Liczby nadal z `NumberGrammar` (własne id).
   Komunikat bez napisów (`subtitles.csv`) jest pomijany.
2. **Paliwo:** progi **4, 2, 1** okrążenia (CrewChief ma `four_laps_fuel`, `two_laps_fuel`, `one_lap_fuel`; nie ma
   komunikatu o 5).
3. **Paczki generowane lokalnie.** Pełny katalog (~3900 zdań na język) to ~280 MB nagrań na język — nie trafia do
   repozytorium. W repozytorium jest tylko **mała paczka Pipera, głos `pl_PL-mc_speech-medium`** (domyślny, wybór
   użytkownika) i `en_GB-alan-medium`, z frazami używanymi przez reguły S4a (wszystkie ich warianty + liczby).
4. **Głos z próbki w PitChiefie = etap S4a2** (osobna spec i plan): w Ustawieniach → Głos użytkownik wskazuje
   nagranie 10–30 s (potwierdza „to mój głos lub mam zgodę”), PitChief generuje całą paczkę lokalnie (Chatterbox
   Multilingual, MIT, polski, GPU; Python + model ~4–5 GB pobierane po kliknięciu „Pobierz” do
   `%LOCALAPPDATA%\PitChief\models`), w tle, z postępem i przerwaniem, najpierw frazy używane przez reguły, pauza w
   czasie sesji. Tam też: pełna paczka zwykłym głosem Pipera generowana lokalnie.
