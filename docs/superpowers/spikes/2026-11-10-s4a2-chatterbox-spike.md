# S4a2 spike — Chatterbox Multilingual po polsku na RTX 3080 (2026-11-10)

Pytanie: czy Chatterbox Multilingual (Resemble AI, MIT) da się uruchomić lokalnie, ile trwa zdanie po polsku i czy
brzmi dobrze. Kod testu był tymczasowy (scratchpad sesji), w repozytorium są tylko te wnioski.

## Środowisko, które zadziałało

- `uv` (Astral, jeden plik) → Python **3.11.18** (systemowy Python użytkownika to 3.15 — za nowy dla PyTorch).
- `pip install chatterbox-tts` (0.1.x) ciągnie `torch==2.6.0` **w wersji CPU**. Trzeba wymusić CUDA:
  `torch==2.6.0+cu124 torchaudio==2.6.0+cu124 --index-url https://download.pytorch.org/whl/cu124
  --extra-index-url https://pypi.org/simple --index-strategy unsafe-best-match` (samo `torch==2.6.0` z tym indeksem
  dalej daje CPU).
- `resemble-perth` (znak wodny, wymagany przez model) importuje `pkg_resources` → potrzebny `setuptools<81`.
  Bez tego: `TypeError: 'NoneType' object is not callable` w `PerthImplicitWatermarker()`.
- Model z Hugging Face (`ResembleAI/chatterbox`) — `HF_HOME` wskazane na własny folder. Ładowanie ~15 s.
- **Efekt uboczny:** tokenizer chiński (`spacy-pkuseg`) pobiera słownik do `%USERPROFILE%\.pkuseg` — w produkcie
  trzeba przekierować (zmienna środowiskowa / HOME procesu) do folderu PitChiefa. Ostrzeżenie „Cangjie mapping”
  jest nieszkodliwe (chiński).
- Pamięć karty: szczytowo **3,2–3,4 GB** (RTX 3080 10 GB).

## Wyniki (12 polskich fraz spottera i inżyniera)

| Wariant | Próbka głosu | temp. | CFG | s / zdanie | Uwagi |
|---|---|---|---|---|---|
| domyślny | brak (wbudowany, angielski) | 0,8 | 0,5 | 11,5 | dogadywanie, „żółta flaga” 10 s |
| A | brak | 0,5 | 0,3 | 6,6 | najkrótsze, ale angielski akcent |
| B | brak | 0,5 | 0 | 8,9 | więcej dogadywania |
| **C (wybrany)** | **polska (26 s z Pipera mc_speech)** | **0,5** | **0,3** | **6,4** | użytkownik: dobrze |
| D | polska | 0,5 | 0 | 8,6 | wolniejszy |

- Czas generowania ≈ 2,3 s na sekundę wygenerowanego dźwięku (razem z tym, co model dogaduje).
- **Akcent pochodzi z próbki**: bez polskiej próbki model mówi z angielskim akcentem (ocena użytkownika).
- **Artefakty**: po krótkich frazach model dokłada dźwięki. Lekarstwo, które zadziałało: zostawić dźwięk od 20 ms
  przed pierwszą ramką z mową (RMS > 0,02 w ramkach 20 ms) do pierwszej przerwy ≥ **0,35 s**, plus 60 ms. Przykład:
  „lewa” 2,36 s → 0,46 s. Ryzyko: przerwa na przecinku dłuższa niż 0,35 s ucięłaby frazę — w C użytkownik tego nie
  zgłosił.
- Szacunek dla paczki: frazy reguł (~410 nagrań) ≈ 45 min; cały katalog PL (~3700 zdań) ≈ 6,5 h.

## Czego test nie sprawdził

- Klonu głosu użytkownika (próbka nie została jeszcze podana) — próbka Pipera zastąpiła ją na potrzeby akcentu.
- Angielskiego, długiej pracy (tysiące zdań), równoległej gry na tej samej karcie.
