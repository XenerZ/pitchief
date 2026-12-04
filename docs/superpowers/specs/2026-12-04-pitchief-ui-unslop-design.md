# PitChief UI without the "AI slop" — design (short)

## Intent

The user finds the current "Liquid Glass" look generic AI slop and wants a nicer, more readable UI. The goal is a
quiet interface where the race data (times, deltas, charts) carries the colour, not the chrome.

## Audit (what goes)

- Drifting blurred colour blobs and the track outline behind everything (`.scene`, `.blob`, `drift`, MainLayout).
- Glass on every panel: backdrop blur, white sheen, gradient fill, big shadows (`.glass`, `.glass::before`,
  `.glass-lite`).
- Glossy gradient pill buttons; coloured glows on primary and danger buttons; the glow under the logo tile.
- The status orb that pulses and spins (`.orb`, `pulse`, `spin`); glowing, blinking dots (`blink`).
- Uppercase, letter-spaced labels (`status-label`, `delta-label`, `stat-label`, `changed-badge`).
- Off-grid sizes (11, 18, 22, 26 px; 12.5 / 13.5 / 14.5 px type), radius 28 px on cards and 999 px on everything else.
- Gradient fills on the delta bar and on pending setting rows; `transition` on everything.

## Direction

- **Product.** A Polish sim-racing companion: a spotter and engineer on the radio, live timing, telemetry
  comparison.
- **Character.** Matter-of-fact, quick, workshop-like.
- **World.** The pit wall at night: timing screens, the pit board, amber garage light.
- **Moments.** The last-lap time with the delta bar on Live, and the lap chart and racing-line map on Telemetry.
  Everything else stays quiet.
- **Signature.** Every timing figure in Cascadia Mono with tabular digits, like a timing screen, plus a thin amber
  "on air" mark when the own spotter is on.

## Approaches

1. **Swap the styles, keep the screens.** Chosen by the user on 2026-12-04. Rewrite `glass.css` and `app.css`,
   touch the markup only where slop lives in it.
2. A full layout rebuild of Start, Live and Telemetry. Rejected for now: several times the work and many UI tests to
   rewrite.

## The design

- **Neutrals.** Graphite ramp from the unslop tokens:
  - sidebar `#0f0f10`, page `#141415`, card `#19191b`, raised and input `#232325`;
  - hairline: primary text at 8 %;
  - text: primary `#ededed`, secondary `#a1a1a6`, muted `#85858b`.
- **Accent.** Brand amber `#FFB21E`, flat, used on the primary button, the active nav item's icon, focus rings and
  one key figure per screen (e.g. the position on Live). Text on amber is `#1B1405`.
- **Semantic colours.** Toned down: positive `#4cc38a`, negative `#e5484d`, warning stays amber. Cyan and violet
  survive only where they carry meaning, e.g. in charts and the racing-line map.
- **Depth.** Surface steps and hairlines, no shadows and no blur. The active nav row is a raised surface with a
  `inset 0 1px 0 rgba(255,255,255,.08)` top line.
- **Type.**
  - Fonts stay Segoe UI Variable plus Cascadia Mono; both ship with Windows, so nothing is downloaded and everything
    works offline.
  - Scale: 12 meta, 13 secondary, 14 body and nav, 15 logo, 22 page title, 20–40 figures.
  - Weights 400 and 500. Sentence case, no tracking.
  - All times, gaps and counts are mono with `tabular-nums`.
- **Shape.**
  - Everything sits on a 4 px grid.
  - Radius: 12 px on cards and panels, 8 px on buttons, inputs and rows, 4–6 px on tags. Segmented controls
    follow the same rule; there are no pills.
  - Nav rows are 32–36 px tall.
  - Buttons:
    - primary: amber fill, dark text;
    - default: raised surface with a hairline;
    - danger: red text on the raised surface;
    - press: scale 0.98.
- **Logo.** Stays exactly as chosen on 2026-12-02 (amber gradient tile, wave, line, car). Its glow goes. It is a
  real brand mark, so the gradient inside it stays.
- **Start / own spotter.** The orb is replaced by a plain status heading plus the amber "on air" bar when on.
  Green, red and amber state colours stay on the status text.
- **Motion.**
  - One curve `cubic-bezier(.22,1,.36,1)`, 120–180 ms on hover and press.
  - Only colour, background, border, opacity and transform animate.
  - No loops, except a live indicator that really is live.
- **Window.** `Theme.Background` (`src/PitChief.UI/Theme.cs`) changes to the new page colour, so the native window
  and WebView2 match without a flash.
- **Copy.** Keep all texts. Fix only uppercase styling and any exclamation marks or trailing periods found on labels.

## Constraints

- No new dependencies, no web fonts (offline WebView2).
- Element `id`s stay, because the bUnit tests find elements by them. Classes the tests check get renamed together
  with the tests.
- Contrast: body text at least 4.5:1 on its surface. Muted `#85858b` on the card `#19191b` is about 4.8:1.
- The narrow, icon-only sidebar (`max-width: 820px`) keeps working.

## Left to the builder

- Exact values per component inside the rules above.
- Whether `glass.css` is renamed. Proposed: keep the file name, change its header comment.
- Final check in the running app by the user (the agent cannot start PitChief).
