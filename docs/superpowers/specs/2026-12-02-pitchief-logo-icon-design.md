# PitChief logo and app icon — design (short)

## Intent

PitChief has no real logo or icon: the sidebar shows an amber square with "P", the window and tray use the same "P"
drawn in code (`AppIcon` in `src/PitChief.Host/TrayIcon.cs`), and `PitChief.exe` has no icon at all (Explorer, the
taskbar pin and the Start menu shortcut show the default Windows icon). The user wants a mark that says **race
engineer** at first sight, e.g. on the taskbar next to the game.

## The mark (chosen by the user in mockups, 2026-12-02)

"E2": the current amber tile (rounded square, gradient `#FFE08A → #FFB21E`, glyphs `#1B1405`) with
- a **voice wave**: five rounded vertical bars, tallest in the middle (the engineer on the radio);
- under it a thin light **racing line** (`#FFF3CC`, solid, an S-bend) — the dashed line of the first draft was
  rejected as ugly;
- at its end a small **formula car seen from above** (rear wing, rear and front wheels, body tapering to the nose,
  front wing), turned along the line.

The mockup source is `.superpowers/brainstorm/793-1796238385/content/logo-car-v3.html`, symbol `E2` (git-ignored; the
SVG gets copied into the repo).

## Approaches

1. **One SVG source, everything generated from it** — chosen. Master SVGs in the repo, a script renders PNGs with the
   headless Edge already on Windows (no downloads) and packs a multi-size `.ico`.
2. Drawing the mark in C# (`System.Drawing`) like today's "P" — rejected: the same shape in three places (C#, CSS/SVG,
   files) drifts apart.
3. Hand-pixelled small sizes — only partly taken: at 16–24 px the mark keeps just the wave (line and car turn to a
   smudge there); no hand pixel work.

## Deliverables

- `assets/brand/pitchief-mark.svg` — the mark (64×64 view box).
- `assets/brand/pitchief-mark-small.svg` — the same tile with the wave only, for 16–24 px.
- `assets/brand/pitchief-logo.svg` — horizontal logotype: the mark + "PitChief" (the app's font, Segoe UI Variable
  Display semibold, ink `#F4F6FB` for dark backgrounds) and a dark-ink variant for light backgrounds.
- `assets/brand/pitchief.ico` — 16, 20, 24, 32, 40, 48, 64, 128, 256 px (16–24 from the small SVG).
- `assets/brand/png/` — 256, 512, 1024 px PNGs of the mark (for a README, store pages, a Discord avatar…).
- `tools/brand/render-icons.ps1` — renders the PNGs through `msedge --headless --screenshot` and writes the `.ico`
  (PNG-compressed entries); one command regenerates everything after a change to the SVG.

## Wiring

- `PitChief.Host.csproj`: `<ApplicationIcon>` = `assets/brand/pitchief.ico` (the exe, taskbar, Start shortcut).
- Window icon and tray icon load that `.ico` (embedded resource) instead of drawing the "P"; `AppIcon` drawing code goes.
- Sidebar `.mark` in `NavMenu.razor`: the mark as inline SVG instead of the letter "P" (same 34 px size; the
  tile already is the background, so the CSS gradient box goes).

## My calls (the user can correct them)

- The sidebar subtitle "dla CrewChief" / "for CrewChief" becomes **"inżynier wyścigowy" / "race engineer"**: CrewChief
  is going away (S4c) and the mark now says engineer. Shown this way in the mockups.
- The car and line are not drawn below 32 px (small SVG).
- No animated or alternative-colour versions now.

## Tests and checks

- A unit test that the Host project's icon resource loads and holds the 16, 32 and 256 px sizes.
- bUnit: the sidebar renders the SVG mark (no "P"), the subtitle texts in PL and EN.
- Visual: the rendered PNGs at every size and the app window/taskbar/tray checked by eye (screenshots).

## Not in scope

The Start-page hero orbs, splash screen, installer graphics, a website.
