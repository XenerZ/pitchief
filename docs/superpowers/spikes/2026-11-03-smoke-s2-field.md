# S2 smoke test — the whole field (AC, 2026-11-03)

AC, ks_monza66-junior, Mazda MX5 Cup, race with 7 AI, 4 laps. PitChief build `8edabdb` (feat/s2-field).

| Check | Result |
|---|---|
| Database migrated to schema 3, `sessions.db.v2.bak` made | OK — version 3, backup next to the file, earlier sessions and laps kept |
| Rival laps saved | OK — 7 drivers × 4 laps = 28 `field_laps`, each with a path of ~600 samples |
| Lap 1 (standing start behind the line) | OK — flagged partial, as designed |
| Rival sectors in AC (from the sector clock) | OK — from lap 2 on; S1+S2+S3 within ~20 ms of the game's lap time (e.g. 23.111 + 18.187 + 20.100 = 61.398 vs 61.414) |
| Player lap sectors | OK — stored for every lap (e.g. 23.277 / 18.646 / 20.031 = 61.954) |
| Standings: drivers, positions | OK |
| Standings: gaps | **Not OK** — looked larger than the game's. The user compared the game's gap to the car ahead with "Do lidera" (to the leader); also SimHub's AC gaps are estimates: against gaps timed from positions in the AC recording they are up to ~2 s off either way (5.73 vs 7.87 s, 8.02 vs 6.69 s). Fixed: gaps are now timed from the cars' positions (how long ago the car ahead / the leader / the player was where this car is), SimHub's only until that is known; the gap to the car ahead ("Do auta przed") comes before "Do lidera". Needs a re-check in game. |
| Live: table of all rivals | Not reported separately; uses the same timed gap to the player now |
| Diagnostics: delete rival data | OK — deletes and reports the count |
| Radio test on Start (left over from S1) | **Not OK** — CrewChief says nothing. The user set it aside for now. |
