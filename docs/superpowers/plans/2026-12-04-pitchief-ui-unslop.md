# PitChief UI restyle (unslop) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the "Liquid Glass" look with a quiet graphite interface (amber accent, mono timing figures) without changing screens, texts or element ids.

**Architecture:** Style swap. `glass.css` (tokens, shell) and `app.css` (components, pages) are rewritten in place. Class names such as `.glass`, `.glass-lite`, `.card` stay, so the ~20 `.razor` files barely change; only the markup that carries slop (the scene blobs, the status orb) is edited.

**Tech Stack:** Blazor in WebView2, plain CSS, xUnit + bUnit (`tests/PitChief.Tests/UI`).

**Spec:** `docs/superpowers/specs/2026-12-04-pitchief-ui-unslop-design.md`

## Global Constraints

- Palette (dark only): sidebar `#0f0f10`, page `#141415`, card `#19191b`, raised and input `#232325`, hairline `rgba(237,237,237,.08)`; text `#ededed` / `#a1a1a6` / `#85858b`; accent `#FFB21E`, text on accent `#1B1405`; positive `#4cc38a`, negative `#e5484d`.
- Type: Segoe UI Variable Text and Cascadia Mono only (no web fonts, offline). Sizes 12, 13, 14, 15, 22, then figures 20-40. Weights 400 and 500 only. Sentence case, `letter-spacing: 0` under 16 px.
- 4 px grid for margins, paddings, gaps, heights. Radius: cards and panels 12, buttons / inputs / rows 8, tags 4-6. No `999px` pills.
- No blur, no `box-shadow` glows, no hue gradients (a tone shift inside one neutral is allowed), no looping animation except a real live indicator.
- Motion: `cubic-bezier(.22, 1, .36, 1)`, 120-180 ms, transition only color, background, border-color, opacity, transform; press `scale(.98)`.
- All element `id`s and the classes the tests select (`.window`, `.idle`, `.maximized`, `.brand small`, `.nav-link.soon`, `.session-item`, `.lap-row`, `.voice-row`, `.phrase-*`, `.settings-group`, `.map-key`, `.track-*`, `.line-*`, `.corner-mark`, `.mini-sector*`, `.rival-row`, `.driver-laps`) stay.
- The icon-only sidebar below 820 px keeps working. Test commands run from `E:\GRY\PitChief`: `dotnet test tests/PitChief.Tests --filter "FullyQualifiedName~UI"`.
- The agent cannot start PitChief; no task may rely on launching the app.

## Review Focus

- Contrast: muted text `#85858b` on `#19191b` and on `#232325` stays at least 4.5:1 (measure, don't assume).
- The native window and WebView2 start colour equals the page colour (no flash): `Theme.Background`, `MainWindow.xaml`.
- State colours still distinguish running / stopped / error without the orb (text colour plus the on-air bar, not colour alone).
- Dense Live and Telemetry screens: nothing overflows at 1100 px and at the 820 px icon-only layout.
- Focus ring is visible on every control (amber, 2 px, offset 2).
- `prefers-reduced-motion` still disables transitions.

---

### Task 1: Tokens, shell and the scene

**Files:**
- Modify: `src/PitChief.UI/wwwroot/glass.css` (rewrite; keep the file name, change the header comment to "PitChief graphite theme")
- Modify: `src/PitChief.UI/Layout/MainLayout.razor` (remove the `.scene` block, its blobs and the track SVG)
- Modify: `src/PitChief.UI/Layout/NavMenu.razor` (no code change expected; verify the nav icons keep `class="ico"`)
- Modify: `src/PitChief.UI/Theme.cs`, `src/PitChief.Host/MainWindow.xaml` (background `#07090F` becomes `#141415`; `Theme.Accent` becomes `#FFB21E`, `Green` `#4cc38a`, `Red` `#e5484d`; update the XML comments)
- Test: `tests/PitChief.Tests/UI/GlassLayoutTests.cs`

**Interfaces:**
- Produces: CSS variables `--bg --surface-0 --surface-1 --surface-2 --line --ink --ink-2 --ink-3 --accent --on-accent --ok --bad --r-card --r-ctl --font --mono --ease`. Later tasks use these names. Keep the old names `--ink`, `--ink-2`, `--ink-3`, `--amber`, `--green`, `--red`, `--cyan`, `--violet`, `--r-md`, `--r-lg`, `--r-xl`, `--r-pill`, `--well`, `--edge`, `--edge-soft` as aliases to the new values, so unmigrated rules keep working (task 4 removes the aliases).

- [ ] **Step 1: Write the failing test.** In `GlassLayoutTests` add `The_layout_has_no_animated_scene_behind_the_content`: render `MainLayout` the way the existing tests do and assert `cut.FindAll(".scene, .blob").Count == 0`, and that `.window`, `.titlebar`, `.side` and `.main` are still present.
- [ ] **Step 2: Run it to verify it fails** with `dotnet test tests/PitChief.Tests --filter "FullyQualifiedName~GlassLayoutTests"`. Expected: the new test FAILS (scene found), the others pass.
- [ ] **Step 3: Implement.** In `glass.css`:
  - define the tokens above, `html, body` on `--bg`;
  - delete `.scene`, `.blob`, `.track`, `@keyframes drift`, `.glass::before`;
  - `.glass` becomes a flat card: `background: var(--surface-1); border: 1px solid var(--line); border-radius: var(--r-card)`, no filter or shadow; `.glass-lite` the same with `--surface-2`;
  - `.side`: `--surface-0` background, 1 px right hairline, 240 px wide, padding 16 12, no radius;
  - `.nav-link`: 36 px tall, gap 8, radius 8, 14 px; active row = `--surface-2` plus `inset 0 1px 0 rgba(255,255,255,.08)`, icon in `--accent`; icons 16 px, stroke 1.5;
  - `.brand`: 16 px wordmark, weight 500, `.mark` without `box-shadow`;
  - caption buttons: 8 px radius squares, the close hover is flat `--bad`;
  - `.seg` and `.seg button.lang`: 8 px radius, active = `--surface-2`;
  - scrollbar thumb solid `rgba(237,237,237,.16)`;
  - keep `.window.idle` and the `prefers-reduced-motion` rule.
  Remove the scene markup from `MainLayout.razor`. Set the new colours in `Theme.cs` and `MainWindow.xaml` (both places that hold `#07090F`).
- [ ] **Step 4: Run the UI tests** (`--filter "FullyQualifiedName~UI"`). Expected: PASS, no new failures.
- [ ] **Step 5: Commit**

```bash
git add src/PitChief.UI/wwwroot/glass.css src/PitChief.UI/Layout/MainLayout.razor src/PitChief.UI/Theme.cs src/PitChief.Host/MainWindow.xaml tests/PitChief.Tests/UI/GlassLayoutTests.cs
git commit -m "ui: graphite tokens and shell, no animated scene"
```

---

### Task 2: Buttons, fields, text, cards, notices, logs (`app.css` lines 1-146 and 228-347)

**Files:**
- Modify: `src/PitChief.UI/wwwroot/app.css`
- Test: `tests/PitChief.Tests/UI/StyleGuardTests.cs` (create)

**Interfaces:**
- Consumes: the Task 1 variables.
- Produces: `StyleGuardTests.Rules_without(string pattern)`, a helper that reads `app.css` and `glass.css` the way `DiagnosticsPageTests.Player_rows_are_tinted_…` finds the repo root; Tasks 3-4 add `[Fact]`s to the same class.

- [ ] **Step 1: Write the failing tests** in `StyleGuardTests`: `No_stylesheet_rule_uses_blur_or_glow` (neither file contains `backdrop-filter`, `filter: blur` or a `box-shadow` with a `0 0 <n>px` blur on a colour), `No_label_is_uppercase_or_tracked` (no `text-transform: uppercase`, no `letter-spacing` above `0.01em`), `No_pill_radius_remains` (no `999px` and no `var(--r-pill)` usage outside `.dot`).
- [ ] **Step 2: Run them to verify they fail** (`--filter "FullyQualifiedName~StyleGuardTests"`). Expected: FAIL, listing the rules found. At this task they still fail on later-task lines; the file tracks progress, so mark the not-yet-fixed ones `[Fact(Skip = "task 3/4")]` and un-skip each in its own task.
- [ ] **Step 3: Implement** in the listed ranges:
  - `button` = raised surface (`--surface-2`), hairline, radius 8, 36 px min height, 14 px, weight 500, hover = a step lighter (`#2a2a2d`), press `scale(.98)`;
  - `.primary` = flat `--accent` fill, `--on-accent` text, no shadow;
  - `.danger` = `--surface-2`, text `--bad`, hover border `--bad`;
  - `.big` 44 px; `.ghost` = transparent with a hairline; `.small` 28 px;
  - inputs and selects 36 px, 8 px radius, `--surface-2`, hairline, focus = 2 px `--accent` outline (no glow);
  - h1 22 px weight 500, `.sub` and `.hint` 13 px `--ink-3`;
  - `.card` radius 12, padding 20; `h2` 14 px weight 500 `--ink-2`, no tracking; `h3` 13 px;
  - `.notice` / `.banner` = `--surface-1` with a hairline; warn/banner variants carry a 3 px left bar in `--bad` / `--accent` (set `border-radius: 0` on that bar side by using `box-shadow: inset 3px 0 0 <colour>`), no gradient;
  - `.dot` = flat 8 px, animation only on `.dot.live`; fix `.chip`, `.radio-entry .who` to 4-6 px radius, mono 12 px;
  - logs: `--bg` background, no inset shadow.
- [ ] **Step 4: Run the UI tests.** Expected: PASS, guard tests green for the rules covered here.
- [ ] **Step 5: Commit** (`git add src/PitChief.UI/wwwroot/app.css tests/PitChief.Tests/UI/StyleGuardTests.cs`, message `ui: flat buttons, fields, cards and notices`).

---

### Task 3: Start screen without the orb

**Files:**
- Modify: `src/PitChief.UI/Components/OwnSpotterCard.razor`, `src/PitChief.UI/wwwroot/app.css` (lines 146-227)
- Delete: `src/PitChief.UI/Pages/OrbGlyph.razor`
- Modify tests: `tests/PitChief.Tests/UI/GlassLayoutTests.cs` (lines ~141-153), `tests/PitChief.Tests/UI/OwnSpotterCardTests.cs` (lines 25, 43)

**Interfaces:**
- Keeps `OrbState` (enum, used by the card's state logic) and the ids `own-spotter-card`, `own-spotter-status`, `own-spotter-toggle`, `own-spotter-test`, `own-spotter-engineer`, `own-spotter-language`, `own-spotter-test-message`.
- Produces: `#own-spotter-onair`, an `aria-hidden` 3 × 24 px bar element with class `onair on` / `onair off` / `onair bad`.

- [ ] **Step 1: Rewrite the tests first.** Replace the `#own-spotter-orb` assertions with `Assert.Contains("on", cut.Find("#own-spotter-onair").ClassList)` (running), `"off"` (stopped), `"bad"` (no voice pack), and keep the `status ok / bad / idle` assertions. Rename `GlassLayoutTests` case data from `orb-running` / `orb-stopped` to `on` / `off`, and its `Assert.Single(... StartsWith("orb-"))` to the matching new rule.
- [ ] **Step 2: Run them to verify they fail** (element not found).
- [ ] **Step 3: Implement.** In `OwnSpotterCard.razor` replace the orb `div` and `<OrbGlyph>` with `<span id="own-spotter-onair" class="onair @(state switch {...})" aria-hidden="true"></span>`; delete `OrbGlyph.razor`. CSS: `.hero` = flat card, 24 padding, grid `auto 1fr auto`; `.onair` = 3 × 40 px bar, radius 2, colour `--ink-3` (off) / `--accent` (on) / `--bad` (bad); `.status-label` 13 px `--ink-3` no uppercase; `.status-text` 22 px weight 500; delete every `.orb*`, `@keyframes pulse` and `@keyframes spin` rule and the `.orb` entries inside the reduced-motion block.
- [ ] **Step 4: Run the UI tests.** Expected: PASS. Un-skip `No_pill_radius_remains` if no pill is left.
- [ ] **Step 5: Commit** (`git add src/PitChief.UI/Components/OwnSpotterCard.razor src/PitChief.UI/wwwroot/app.css tests/PitChief.Tests/UI/GlassLayoutTests.cs tests/PitChief.Tests/UI/OwnSpotterCardTests.cs`, plus `git rm src/PitChief.UI/Pages/OrbGlyph.razor`; message `ui: status heading and on-air bar instead of the orb`).

---

### Task 4: Live, Telemetry, Standings, Settings, pending changes (`app.css` lines 353-866)

**Files:**
- Modify: `src/PitChief.UI/wwwroot/app.css`
- Modify (only where inline slop exists): `src/PitChief.UI/Components/DeltaBar.razor`, `src/PitChief.UI/Pages/Live.razor`
- Test: `tests/PitChief.Tests/UI/StyleGuardTests.cs`

**Interfaces:**
- Consumes: Task 1 variables. Removes the legacy aliases once nothing references them (`grep -c "var(--amber)\|var(--cyan)\|var(--violet)\|--r-pill\|--edge\|--well" app.css` must be 0, or each remaining use is a deliberate chart colour defined as its own variable `--series-a`, `--series-b`).

- [ ] **Step 1: Un-skip the three guard tests** and add `Timing_figures_use_the_mono_font_with_tabular_digits`: `.stat-value`, `.delta-value`, `.lap-row .time` (or the existing selectors for last/best lap, gaps, laps) all contain `font-family: var(--mono)` and `tabular-nums`. Run: FAIL.
- [ ] **Step 2: Implement.**
  - **Live:** `.stat-label` 12 px sentence case `--ink-3`; `.stat-value` mono 20-24 px weight 500, with the position (`#live-position`) in `--accent`; last-lap figure 40 px mono; `.best` in `--ok`, `.improved` in `--ok`; the delta bar `--surface-2` track, 8 px, a zero tick, fill flat `--ok` / `--bad` (no gradients), `.delta-label` 12 px sentence case; flag swatch keeps the chequered pattern and the existing flag colours but loses glows.
  - **Telemetry, Standings, field table:** table headers 12 px `--ink-3` sentence case, rows 36 px, zebra none, `.me` row = `--surface-2`; chart and map colours keep their meaning, defined once as `--series-a` (`#FFB21E`), `--series-b` (`#5BD6FF`), `--ideal` (`#ededed`); the grid muted, labels mono 12 px.
  - **Settings and pending changes:** `.setting-row.pending` and `.binding-row.pending` = `--surface-2` with a 3 px accent inset bar, no gradient; `.changed-badge` = 12 px mono text, no border pill, no uppercase; `.pending-bar .dot` flat, no glow.
  - Sweep every remaining off-grid value (11, 18, 22, 26 px and the like) to the 4 px scale (type sizes follow the type scale), and every `transition` to the named-property form with `var(--ease)` at 150 ms.
- [ ] **Step 3: Run the UI tests.** Expected: PASS, including the existing `Player_rows_are_tinted_with_a_colour_that_exists_outside_the_orb` (its `.me` rules keep a `background` and no `var(--orb)`).
- [ ] **Step 4: Commit** (`git add src/PitChief.UI/wwwroot/app.css src/PitChief.UI/Components/DeltaBar.razor src/PitChief.UI/Pages/Live.razor tests/PitChief.Tests/UI/StyleGuardTests.cs`, message `ui: quiet Live, Telemetry, Standings and Settings`).

---

### Task 5: Verify, measure and document

**Files:**
- Modify: `docs/HANDOFF.md`
- Test: `tests/PitChief.Tests/UI/StyleGuardTests.cs`

- [ ] **Step 1: Add `Muted_text_has_enough_contrast`**: compute the WCAG ratio of `--ink-3` against `--surface-1` and `--surface-2` from the values parsed out of `glass.css`, assert at least 4.5. If `#85858b` on `#232325` misses, lighten `--ink-3` in `glass.css` until it passes (record the final value).
- [ ] **Step 2: Run the whole suite** (`dotnet test tests/PitChief.Tests`), then `dotnet build src/PitChief.Host -c Release` and read the output. Expected: all tests pass, 0 warnings, 0 errors. If PitChief is running the build shows file-lock warnings: ask the user before closing it.
- [ ] **Step 3: Grep sweep** for leftovers in `src/PitChief.UI`: `backdrop-filter`, `filter: blur`, `text-transform: uppercase`, `999px`, `animation:`; each remaining hit must be a deliberate live indicator or be removed.
- [ ] **Step 4: Update `docs/HANDOFF.md`** with a "2026-12-04, UI restyle" bullet: what changed, the new tokens, the renamed or removed classes (`.scene`, `.blob`, `.orb*`, `OrbGlyph`), the suite result, and "needs a visual check in the running app by the user".
- [ ] **Step 5: Commit** (`git add docs/HANDOFF.md src/PitChief.UI/wwwroot/glass.css tests/PitChief.Tests/UI/StyleGuardTests.cs`, message `ui: contrast guard and handoff for the restyle`). Do not merge: the user decides after looking at the real app.
