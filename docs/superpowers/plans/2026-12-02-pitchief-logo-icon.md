# PitChief logo and app icon — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give PitChief its race-engineer mark (voice wave, racing line, formula car from above) as SVG sources, a generated multi-size `.ico` and PNGs, and use it for the exe, window, tray and sidebar.

**Architecture:** Hand-written SVGs in `assets/brand/` are the single source. `tools/brand/render-icons.ps1` renders them with headless Edge to PNGs and packs `pitchief.ico` (PNG entries). The Host takes the `.ico` as `ApplicationIcon` and as an embedded resource for the window and tray; the sidebar inlines the mark as SVG.

**Tech Stack:** SVG, PowerShell 5.1 + `msedge.exe --headless`, .NET 10 WPF/WinForms (Host), Blazor + bUnit (UI), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-02-pitchief-logo-icon-design.md`

## Global Constraints

- Colours: tile gradient `#FFE08A → #FFB21E`; glyphs `#1B1405`; racing line `#FFF3CC`; dark-background ink `#F4F6FB`.
- The mark: symbol `E2` of `.superpowers/brainstorm/793-1796238385/content/logo-car-v3.html` (64×64 view box) — copied geometry, not redrawn.
- `.ico` sizes: 16, 20, 24, 32, 40, 48, 64, 128, 256; 16–24 from the wave-only SVG.
- No downloads, no new NuGet packages; Edge path `C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe`.
- Subtitle: PL "inżynier wyścigowy", EN "race engineer" (resource key `BrandSubtitle`).
- Tests never touch the real Documents, %APPDATA%, %LOCALAPPDATA%, the registry, games or the network.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; explicit `git add` paths; no push.
- Never start PitChief from the agent's shell for the visual check (MSIX redirection, see HANDOFF) — the user starts it.

## Review Focus

1. The `.ico` at 16 px in the tray on a light taskbar: the amber tile must stay visible (it has its own background — check).
2. A stale icon cache: Explorer may keep showing the old exe icon; the check must use a fresh build path or note it.
3. The sidebar's narrow (icon-only) mode: the SVG mark must keep its 34 px size and stay centred.
4. Headless Edge screenshots include a white page margin or scrollbars unless the page is exactly the PNG size — the PNGs must be transparent outside the rounded tile.
5. High-DPI: the window icon must come from the multi-size `.ico` so Windows picks 20/24/40 px at 125–200 % scaling.

---

### Task 1: Master SVGs

**Files:** Create `assets/brand/pitchief-mark.svg`, `assets/brand/pitchief-mark-small.svg`, `assets/brand/pitchief-logo.svg`, `assets/brand/pitchief-logo-light.svg`.

- [ ] **Step 1:** `pitchief-mark.svg` — standalone SVG (`viewBox="0 0 64 64"`, own `<linearGradient>`), geometry of `E2`: tile, five bars, the line path `M7 47 C 16 47, 19 53, 28 53 S 36 51, 40 51`, the car group `translate(40 51) rotate(-8)`.
- [ ] **Step 2:** `pitchief-mark-small.svg` — tile + the five bars of D1 (centred wave, no line, no car).
- [ ] **Step 3:** `pitchief-logo.svg` (mark + "PitChief", `font-family="Segoe UI Variable Display, Segoe UI"`, weight 600, `#F4F6FB`, transparent background) and `pitchief-logo-light.svg` (same, text `#141B2E`).
- [ ] **Step 4:** Look at all four in the browser pane on dark and light backgrounds. Expected: same shapes as the approved mockup.
- [ ] **Step 5:** Commit `feat: PitChief mark and logotype (SVG)`.

### Task 2: Render script, `.ico` and PNGs

**Files:** Create `tools/brand/render-icons.ps1`, generated `assets/brand/pitchief.ico`, `assets/brand/png/pitchief-{256,512,1024}.png`; test `tests/PitChief.Tests/Core/BrandIconTests.cs`.

- [ ] **Step 1: Write the failing test** — finds the repo root by walking up from `AppContext.BaseDirectory` to the folder holding `assets/brand`, reads `pitchief.ico`:
  - `Icon_file_has_every_size_as_png` — ICONDIR type 1, 9 entries; widths (0 = 256) are exactly {16, 20, 24, 32, 40, 48, 64, 128, 256}; each entry's data starts with the PNG signature `89 50 4E 47`.
  - `Pngs_exist_in_the_big_sizes` — `png/pitchief-256.png`, `-512`, `-1024` exist and their IHDR width/height match the name.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~BrandIconTests` → FAIL (file missing).
- [ ] **Step 3: Implement `render-icons.ps1`** — for each size writes a temp HTML (`<body style="margin:0;background:transparent">` + the SVG at `width=height=size`), runs `msedge --headless=new --disable-gpu --hide-scrollbars --default-background-color=00000000 --window-size=<size>,<size> --screenshot=<png> <html>`, uses `pitchief-mark-small.svg` for ≤ 24 px; then writes the `.ico` (ICONDIR + ICONDIRENTRY per PNG, width/height byte 0 for 256). Temp files in `$env:TEMP`.
- [ ] **Step 4: Run the script**, then the test → PASS. Look at the 16/32/256 PNGs (transparent corners, no margin).
- [ ] **Step 5:** Commit `feat: icon render script, pitchief.ico and PNGs`.

### Task 3: Host uses the icon

**Files:** Modify `src/PitChief.Host/PitChief.Host.csproj`, `src/PitChief.Host/TrayIcon.cs` (`AppIcon`), `src/PitChief.Host/MainWindow.xaml.cs`.

- [ ] **Step 1:** csproj: `<ApplicationIcon>..\..\assets\brand\pitchief.ico</ApplicationIcon>`; `<EmbeddedResource Include="..\..\assets\brand\pitchief.ico" LogicalName="PitChief.Host.pitchief.ico" />`.
- [ ] **Step 2:** `AppIcon` becomes `public static Stream OpenIco()` (the embedded resource) and `public static Icon CreateIcon()` = `new Icon(OpenIco(), SystemInformation.SmallIconSize)`; the drawing code (`CreatePng`) goes. `MainWindow`: `Icon = BitmapFrame.Create(AppIcon.OpenIco(), …, BitmapCacheOption.OnLoad)` (WPF picks the frame per DPI).
- [ ] **Step 3:** Build Host — 0 warnings; the built `PitChief.exe` shows the mark in Explorer (check the file's icon via `[System.Drawing.Icon]::ExtractAssociatedIcon`, saved to PNG and viewed).
- [ ] **Step 4:** Commit `feat: the exe, window and tray use pitchief.ico`.

(No unit test: the test project does not reference the Host; Task 2's test covers the file, Step 3 the wiring.)

### Task 4: Sidebar mark and subtitle

**Files:** Modify `src/PitChief.UI/Layout/NavMenu.razor`, `src/PitChief.UI/wwwroot/glass.css` (`.mark`), `src/PitChief.UI/Resources/Strings.resx` + `Strings.pl.resx` (`BrandSubtitle`); test `tests/PitChief.Tests/UI/BrandMarkTests.cs`.

- [ ] **Step 1: Write the failing tests** (`UiTestContext`, render `NavMenu`):
  - `Sidebar_shows_the_svg_mark` — `.brand .mark svg` exists, `.brand .mark` text is empty (no "P").
  - `Subtitle_says_race_engineer` — PL `"inżynier wyścigowy"`, after `State.SetCulture(AppState.English)` `"race engineer"`.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement** — inline the mark SVG (from `pitchief-mark.svg`, gradient id `pc-mark-grad`) inside `.mark`; `.mark` keeps 34×34, drops its gradient/text styles (`background:none; box-shadow: 0 6px 18px rgba(255,178,30,.45); border-radius:11px`), `svg { width:100%; height:100%; display:block }`; resource texts.
- [ ] **Step 4: Run** → PASS; full suite green; visual check of the sidebar wide and narrow (bUnit markup + `glass.css`/`app.css` in the browser pane).
- [ ] **Step 5:** Commit `feat: the sidebar shows the mark; subtitle "race engineer"`.

### Task 5: Check in the real app and handoff

- [ ] **Step 1:** Build Host; ask the user to start PitChief from the shortcut and look at the taskbar, tray, window title and Start menu (a stale Explorer icon cache may need a sign-out).
- [ ] **Step 2:** `docs/HANDOFF.md`: a "Brand" line (files, the script command, where the icon is used); commit `docs: logo and icon in handoff`.
