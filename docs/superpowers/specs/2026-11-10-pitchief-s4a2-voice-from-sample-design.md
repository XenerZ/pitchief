# PitChief S4a2: własne głosy z próbki (Chatterbox, lokalnie)

- Data: 2026-11-10
- Status: projekt zaakceptowany w rozmowie (część 1, 2026-11-10); część 2 (szczegóły poniżej) — do review razem z tą
  specyfikacją.
- Uzupełnia: `docs/superpowers/specs/2026-11-04-pitchief-s4-spotter-design.md` §9 pkt 4. Kontekst: S4a (radio z
  nagranych fraz) jest w `master`; wyniki testu silnika: `docs/superpowers/spikes/2026-11-10-s4a2-chatterbox-spike.md`.

## 1. Cel

Użytkownik wskazuje plik z próbką głosu, a PitChief sam, lokalnie na karcie graficznej, generuje z niej paczkę fraz
(katalog CrewChiefa, PL lub EN). Spotter i inżynier mówią potem tym głosem. Głosów może być kilka, każdy z osobną
paczką; aktywny wybiera się z listy.

### Decyzje użytkownika (2026-11-10)

| Temat | Decyzja |
|---|---|
| Źródło próbki | **Tylko plik** (WAV/MP3). Bez nagrywania w PitChiefie. |
| Języki | **Tylko język głosu** ustawiony w PitChiefie; drugi język — przyciskiem na żądanie. |
| Liczba głosów | **Kilka nazwanych głosów**, każdy z osobną paczką, wybierany z listy. |
| Silnik | **Chatterbox Multilingual** (MIT) jako proces pomocniczy w Pythonie; ustawienia z testu: temperatura **0,5**, CFG **0,3** (wariant C). |
| Pełna paczka Pipera | **Odłożona** (dziś reguły korzystają tylko z fraz, które wbudowany Piper już ma); mechanizm silników pozwala ją dołożyć później. |

### Poza zakresem

Nagrywanie próbki mikrofonem, pełna lokalna paczka Pipera, generowanie na CPU (zbyt wolne: kilkadziesiąt godzin),
edycja pojedynczych nagrań, udostępnianie głosów, S4b (rozmowa).

## 2. Architektura

| Jednostka | Gdzie | Co robi |
|---|---|---|
| `VoiceLibrary` | `PitChief.Voice` | Lista głosów: wbudowany (`voice/<lang>` obok PitChief.exe) + własne w `%LOCALAPPDATA%\PitChief\voices\<id>\`. Dodaje (kopiuje próbkę, zapisuje `voice.json`), usuwa, podaje folder paczki głosu dla języka. |
| `VoiceEngineInstaller` | `PitChief.Voice` | Instaluje silnik do `%LOCALAPPDATA%\PitChief\voicegen\` (tylko po kliknięciu „Pobierz”): `uv`, Python 3.11, pakiety z przypiętego, zahashowanego pliku wymagań, model z przypiętej rewizji. Stan: brak / instaluje (postęp) / gotowy / błąd. |
| `voicegen.py` | `assets/voicegen/` (kopiowany obok PitChief.exe) | Proces pomocniczy: wczytuje model raz, przyjmuje polecenia JSON (wiersz na polecenie) na stdin, odpowiada JSON na stdout. Ustawia `HF_HOME`, `HOME`/`USERPROFILE` procesu na folder silnika (słownik `.pkuseg` nie trafia do profilu użytkownika). |
| `IVoiceEngine` / `ChatterboxEngine` | `PitChief.Voice` | Rozmowa z procesem: `LoadVoiceAsync(sample)`, `SayAsync(text, lang, outFile)`. Nadzór procesu (start, restart, zamknięcie). Fałszywy silnik w testach. |
| `SpeechTrim` | `PitChief.Voice` | Przycina wygenerowane nagranie: od 20 ms przed pierwszą ramką z mową do pierwszej przerwy ≥ 0,35 s, plus 60 ms (ramki 20 ms, mowa = RMS > 0,02). Czysta funkcja na WAV 16-bit. |
| `VoiceGenJob` | `PitChief.Voice` | Kolejka generowania dla (głos, język): najpierw frazy reguł (`PhraseCatalog.RequiredIds`, wszystkie warianty), potem reszta `phrases.<lang>.txt`. Zapisuje nagrania i manifest na bieżąco, wznawia po przerwie, pauza w czasie sesji, przerwanie. |
| `RadioService` (zmiana) | `PitChief.Voice` | Mówi aktywnym głosem; komunikat, którego aktywny głos jeszcze nie ma w całości, mówi głos wbudowany (cały komunikat jednym głosem). Przeładowuje paczkę aktywnego głosu, gdy zadanie dopisze nagrania. |
| Ustawienia → Głos (zmiana) | `PitChief.UI` | Sekcja „Silnik głosu”, lista głosów, „Dodaj głos”, postęp, wstrzymaj/wznów, „Generuj angielski”, „Usuń”. |

`AppSettings.ActiveVoice` (string?, null = wbudowany). `VoiceLanguage` z S4a zostaje i wybiera język paczki.

## 3. Dane na dysku

```
%LOCALAPPDATA%\PitChief\
  voicegen\                      silnik (~8,5 GB): uv\, python\, venv\, hf\ (model), home\ (pliki pomocnicze), installed.json
  voices\<id>\                   id = slug z nazwy + krótki sufiks
    voice.json                   { "id", "name", "engine": "chatterbox", "created", "consent": true, "sample": "sample.wav" }
    sample.<wav|mp3>             kopia próbki użytkownika
    pl\phrases.json + *.wav      paczka w formacie S4a (PhrasePack): FileName(id, wariant), hash = tekst + id głosu + ustawienia
    en\...                       tylko gdy użytkownik wygenerował angielski
```

Paczka własnego głosu na język: ~3700 nagrań, ~280 MB (WAV 16-bit 24 kHz, po przycięciu mniej).

## 4. Silnik

### 4.1 Instalacja (`VoiceEngineInstaller`)

1. Pytanie o zgodę z nazwą, źródłem i rozmiarem: „Pobieranie silnika głosu: ok. 6 GB (PyTorch CUDA, model Chatterbox
   Multilingual z Hugging Face), na dysku ok. 8,5 GB, folder `%LOCALAPPDATA%\PitChief\voicegen`”.
2. `uv` (Astral) — przypięta wersja (spike: 0.13.7) z GitHub Releases, sprawdzony SHA-256 archiwum.
3. `uv python install 3.11` do `voicegen\python` (`UV_PYTHON_INSTALL_DIR`), `uv venv`.
4. `uv pip install --require-hashes -r assets/voicegen/requirements.txt` (`uv pip compile --generate-hashes` z
   przypiętymi wersjami ze spike'u: `chatterbox-tts==0.1.7`, `torch==2.6.0+cu124`, `torchaudio==2.6.0+cu124`,
   `setuptools==80.10.2`, `numpy==1.26.4`, `transformers==5.2.0`, `resemble-perth==1.0.1`; indeks
   `download.pytorch.org/whl/cu124` + PyPI, `--index-strategy unsafe-best-match`).
5. Model: `voicegen.py --download` pobiera `ResembleAI/chatterbox` w przypiętej rewizji
   (`5bb1f6ee58e50c3b8d408bc82a6d3740c2db6e18`) do `voicegen\hf`.
6. Próba: `hello` → `device=cuda`. Bez CUDA (brak karty NVIDIA / sterownika) instalacja kończy się komunikatem
   „Silnik wymaga karty NVIDIA” i nic nie zostaje oznaczone jako gotowe.
7. `installed.json` (wersje, data). Postęp kroków na pasku; przerwanie usuwa niedokończony krok; ponowne „Pobierz”
   wznawia od pierwszego niezakończonego kroku.

### 4.2 Protokół `voicegen.py`

Jeden JSON na wiersz. Polecenia i odpowiedzi:

| Polecenie | Odpowiedź |
|---|---|
| `{"cmd":"hello"}` | `{"ok":true,"version":1,"device":"cuda","vram_total_gb":10.0}` |
| `{"cmd":"voice","sample":"C:\\...\\sample.wav"}` | `{"ok":true,"seconds":21.4}` albo `{"ok":false,"error":"..."}` |
| `{"cmd":"say","text":"lewa","lang":"pl","out":"C:\\...\\x.wav","temperature":0.5,"cfg":0.3}` | `{"ok":true,"ms":6200,"seconds":2.36}` (surowe, nieprzycięte, 16-bit PCM 24 kHz) |
| `{"cmd":"quit"}` | proces kończy się |

stderr idzie do logu PitChiefa (pierwsze 2000 znaków na błąd). `voice` przyjmuje WAV i MP3 (dekoduje torchaudio) i
sprawdza długość: 5–60 s, inaczej błąd „próbka za krótka / za długa”.

### 4.3 Nadzór

- Proces startuje przy pierwszym zadaniu i kończy się po zadaniu (oraz po 5 min bezczynności).
- Odpowiedź na `say` czeka najwyżej 120 s; przekroczenie albo padnięcie procesu → restart i ponowienie tego zdania;
  po 3 restartach z rzędu zadanie zatrzymuje się ze stanem „błąd silnika” (log, komunikat w Ustawieniach).
- Zdanie z `ok:false` jest pomijane (log), zadanie idzie dalej; 20 pominiętych z rzędu → zatrzymanie z błędem.

## 5. Generowanie (`VoiceGenJob`)

- Jedno zadanie na raz (kolejka głos × język).
- Kolejność: wszystkie warianty id z `PhraseCatalog.RequiredIds()` (frazy reguł + liczby) w kolejności listy, potem
  pozostałe wiersze `phrases.<lang>.txt`.
- Każde nagranie: `say` → `SpeechTrim` → zapis `FileName(id, wariant)` w folderze języka → wpis do manifestu.
  Manifest zapisywany atomowo co 10 nagrań i na końcu/przerwaniu. Nagranie z tym samym hashem już istnieje → pominięte
  (wznowienie po zamknięciu PitChiefa, po restarcie silnika).
- **Pauza w czasie sesji**: gdy `RaceState.InSession`, zadanie kończy bieżące zdanie i czeka; rusza 10 s po końcu
  sesji. Pauza ręczna „Wstrzymaj” / „Wznów”. Zamknięcie PitChiefa = pauza (wznowienie przy następnym starcie, jeśli
  zadanie było w toku).
- Postęp: `(zrobione, wszystkie, czy frazy reguł gotowe)`; zdarzenie co nagranie; szacunek czasu z ostatnich 20 zdań.
- Gdy frazy reguł są gotowe, Ustawienia pokazują „Głos gotowy do jazdy”, reszta katalogu generuje się dalej.

## 6. Radio z własnym głosem

- `RadioService` ładuje dwie paczki: aktywnego głosu (dla `VoiceLanguage`) i wbudowaną (Piper, ten sam język).
- Komunikat: najpierw cały z paczki aktywnego głosu; jeśli choć jednego klipu brak — cały z wbudowanej. Brak w
  paczce aktywnego głosu nie jest logowany (paczka może być w trakcie generowania); brak w obu — jak w S4a (log raz).
- Zdarzenie zadania „dopisano nagrania” (najwyżej raz na 30 s) → przeładowanie paczki aktywnego głosu.
- Usunięcie aktywnego głosu → `ActiveVoice = null` (wbudowany).

## 7. Ustawienia → Głos

- **Silnik głosu**: stan (brak / instaluje z paskiem i krokiem / gotowy / błąd z opisem), „Pobierz” (z pytaniem o
  zgodę, rozmiarem i folderem), „Usuń silnik” (z potwierdzeniem; głosy zostają).
- **Głosy**: lista (wbudowany „Piper mc_speech” + własne), wybór aktywnego (radio). Przy własnym głosie: nazwa,
  postęp języka („PL 412 / 3728 — frazy do jazdy gotowe”), szacowany czas, „Wstrzymaj / Wznów”, „Generuj angielski”
  (gdy brak paczki EN), „Usuń” (z potwierdzeniem, usuwa folder głosu).
- **Dodaj głos**: nazwa, wybór pliku (WAV/MP3), pole „To mój głos albo mam zgodę osoby, której głos to jest”
  (bez zaznaczenia przycisk nieaktywny), „Dodaj i generuj”. Aktywne tylko z gotowym silnikiem.
- Karta „Spotter PitChief” na Start: chip „Głos” pokazuje nazwę aktywnego głosu.

## 8. Błędy

| Sytuacja | Zachowanie |
|---|---|
| Brak karty NVIDIA / CUDA | Instalacja kończy się komunikatem; silnik nie jest oznaczony jako gotowy. |
| Brak miejsca na dysku (< 10 GB przed instalacją, < 500 MB przed generowaniem) | Komunikat, nic nie startuje. |
| Pobieranie przerwane / błąd sieci / zły hash | Krok oznaczony jako niezakończony, komunikat; „Pobierz” ponawia od niego. |
| Próbka za krótka/długa, zły format | `voice` zwraca błąd → głos nie zostaje dodany, komunikat w formularzu. |
| Proces silnika pada / brak odpowiedzi 120 s | Restart i ponowienie zdania; 3 razy z rzędu → zadanie zatrzymane „błąd silnika”. |
| Brak pamięci karty (CUDA OOM, np. gra obok) | Traktowane jak padnięcie procesu; w czasie sesji zadanie i tak stoi. |
| Usunięty/uszkodzony plik nagrania | Radio jak w S4a (klip nieczytelny → pominięty); następne zadanie tego głosu dogeneruje plik (hash bez pliku). |
| Aktywny głos bez potrzebnych nagrań | Komunikat mówi głos wbudowany. |

## 9. Testy

- `SpeechTrim`: cisza na brzegach, dogadany dźwięk po przerwie 0,4 s obcięty, przerwa na przecinku 0,2 s zostaje,
  nagranie bez mowy bez zmian.
- `VoiceLibrary`: dodanie (kopia próbki, `voice.json`, zgoda wymagana), usunięcie, lista z wbudowanym, foldery w
  katalogu tymczasowym (nigdy prawdziwy `%LOCALAPPDATA%`).
- `VoiceGenJob` z fałszywym silnikiem: kolejność (reguły najpierw), wznowienie (pomija istniejące z tym samym
  hashem), pauza w sesji i wznowienie po 10 s, przerwanie, pominięcie błędnego zdania, zatrzymanie po 20 błędach,
  manifest co 10 nagrań.
- `ChatterboxEngine` z fałszywym procesem (skrypt-atrapa odpowiadający JSON-em): protokół, limit 120 s, restart,
  3 restarty → błąd.
- `VoiceEngineInstaller` z fałszywym pobieraniem i fałszywym uruchamianiem poleceń: kolejność kroków, wznowienie,
  zły hash, brak CUDA, brak miejsca. Testy nic nie pobierają.
- `RadioService`: komunikat z aktywnego głosu, przejście na wbudowany przy braku klipu, przeładowanie po zdarzeniu.
- bUnit: sekcja silnika (stany), lista głosów, formularz z wymaganą zgodą, postęp, usunięcie.
- Ręcznie: prawdziwa instalacja na tym komputerze (za zgodą), głos z próbki użytkownika, frazy reguł, test w grze.

## 10. Ryzyka

- **Czas**: ~6,4 s na zdanie → frazy reguł ~45 min, cały katalog PL ~6,5 h (generowanie rozłożone na kilka dni z
  pauzami w sesjach).
- **Przycinanie** może uciąć frazę z długą przerwą na przecinku (próg 0,35 s z testu; do korekty po odsłuchu).
- **Zgodność wersji** (PyTorch / CUDA / sterownik): przypięte wersje ze spike'u; nowszy sterownik NVIDIA zwykle działa
  ze starszym CUDA 12.4.
- **Rozmiar**: silnik ~8,5 GB, każdy głos ~280 MB na język.

## 11. Etapy

Jeden plan (S4a2): biblioteka głosów i radio z przejściem na wbudowany → silnik (protokół, nadzór, `SpeechTrim`) →
zadanie generowania → instalator → Ustawienia → ręczna instalacja i głos z próbki użytkownika → test w grze.
