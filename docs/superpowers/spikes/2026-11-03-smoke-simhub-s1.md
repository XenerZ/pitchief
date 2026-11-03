# Test w grze — S1 (SimHub jako źródło), 2026-11-03

Gałąź `feat/s1-simhub`, PitChief zbudowany z `995e373`. Wykonał użytkownik.

| Sprawdzenie | Wynik |
|---|---|
| AC: Na żywo, Diagnostyka, okrążenia w Telemetrii, CrewChief jako spotter | działa |
| Telemetria: tabela „Zakręty według straty czasu” | **błąd**: kolumna „Uwagi” wychodziła poza tabelę w wąskiej karcie; poprawione w `acaee36` (uwagi w osobnym wierszu pod zakrętem) |
| Diagnostyka: test radia | **zniknął** (działał przez MQTT); użytkownik chce go z powrotem na ekranie Start; przywrócony w `4a696a3` przez przycisk CrewChief „powtórz ostatni komunikat” (klawisz F15), bez MQTT — **do sprawdzenia w grze** |
| LMU | nie testowane (decyzja użytkownika) |

Nierozstrzygnięte (do kolejnego testu): czy po ponownym uruchomieniu SimHub PitChief zaczyna nową sesję; czy okrążenie ze ścięciem zakrętu zapisuje się jako nieważne; czy CrewChief reaguje na F15 wysłany przez `SendInput`.
