# KeyPeck Phase 1B-1 Coverage & Visuals Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish the Phase 1B non-settings coverage work: grid subgrid-in-nudge + HUD + monitor cycling, high-contrast palette + badge scale, foreground-only scanning, debug-log setting wiring, and "No accessible controls — grid mode" feedback.

**Architecture:** Add pure Core helpers (`GridLayout.CreateSubgrid`, `NudgeHudLayout`, `OverlayTheme`, `OverlayMetrics`, `TargetPolicy` scan-market scope), extend `HintController`/`OverlayManager`/`LayeredOverlay` for subgrid/HUD/palette/scale, apply `OnlyForeground` in `UiaScanner`, make `DebugLog` runtime-toggleable from settings, and raise fallback notices. Phase 1B-2 will cover the Settings window redesign, per-app picker, onboarding/tray polish, docs/demo, and remaining settings UI wiring.

**Tech Stack:** C# 12, .NET 10 LTS (`net10.0-windows`), NativeAOT `win-x64`, xUnit, GDI+ (`System.Drawing.Common 10.0.0`), hand-written COM UIA vtables, Win32.

**Spec:** `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (Phase 1 sections 3, 4, 5–6 non-UI parts)

## Global Constraints

- Target `net10.0-windows`; NativeAOT `win-x64`; one NuGet package `System.Drawing.Common 10.0.0`; no network, telemetry, WPF, WinForms, or new runtime dependency.
- Keyboard hook callback never does file I/O, `SendInput`, UIA, process lookup, unbounded locking, or collection growth. Only read cached snapshots/keymaps, classify and post/return.
- Preserve Phase 0/1A behavior and all existing tests; no new background polling loop; keep overlay failures canceling sessions and memory bounded (reuse persistent surfaces/fonts/brushes per overlay).
- Grid/nudge behavior: keep flat ≤196-cell grid and immediate nudge; single 3×3 subgrid inside selected cell, not recursive; subgrid labels use only letters that never collide with nudge directions `h/j/k/l`, right-click `R`, monitor `M`, or pause: `sadfewcpg` row-major (9 single-char labels); typing a sub-label snaps pointer to sub-cell center and stays in nudge mode; Backspace still returns to flat grid; HUD shows crosshair + monitor/cell/pointer info; `M` cycles monitors in Grid (re-render grid) and Nudge (switch to Grid on next monitor).
- High contrast: when Windows high-contrast is on, overlay uses system colors (highlight/highlight-text/window-text) instead of yellow theme; badge scale setting `BadgeScale` clamps 0.8–2.0 and scales badge geometry/fonts/border consistently with DPI; overlays remain no-activate/tool/click-through.
- OnlyForeground: when true, label only the foreground window (and its controls); skip other windows, taskbar unless foreground, and desktop icons unless foreground is desktop shell; when false preserve current all-visible-windows behavior.
- Grid fallback notice: timeout/busy/zero-target auto-grid fallback shows "No accessible controls — grid mode" info notice (throttled), not on manual `;`; grid still works.
- DebugLog setting: `settings.DebugLog` enables the same queued debug log as `KEYPECK_DEBUG=1`; env var still enables it; disabled path stays a cheap volatile bool check.
- Local machine lacks MSVC/Windows SDK: NativeAOT publish/live checks deferred to CI/manual release; use Debug/JIT live checks with controlled foreground windows; never touch `dist\KeyPeck.exe` or existing user process PID 13888. Local git commits approved; never push without explicit approval. Update README/design/HANDOFF where behavior changes; plain language.

## Review Focus

- High-contrast Windows theme: overlay badges stay readable using system highlight/text colors; badge scale 2.0 scales fonts/geometry without clipping or overlap (Task 3).
- Nudge subgrid: sub-labels `sadfewcpg` never collide with `h/j/k/l` movement, `R` right-click, `M` monitor cycle, Backspace-to-grid; typed sub-label snaps to sub-cell center and stays in nudge (Tasks 1, 2).
- `OnlyForeground=true`: only foreground window targets appear; taskbar/desktop icons hidden unless foreground is taskbar/desktop shell (Task 4).
- `DebugLog` setting on/off toggles queued logging without env var; off path is cheap on hook/worker (Task 4).
- Timeout/empty scan auto-grid fallback emits "No accessible controls — grid mode" notice while grid still works; manual `;` does not show notice (Tasks 2, 4).

---

### Task 1: Core grid subgrid, HUD layout, and scan-scope helpers

**Files:**
- Modify: `src/KeyPeck.Core/GridLayout.cs`, `src/KeyPeck.Core/TargetPolicy.cs`
- Create: `tests/KeyPeck.Core.Tests/GridSubgridTests.cs`, `tests/KeyPeck.Core.Tests/NudgeHudLayoutTests.cs`, `tests/KeyPeck.Core.Tests/ScanScopePolicyTests.cs` (or extend `TargetPolicyTests`)

**Interfaces:**
- Consumes: `PixelRect`, `GridCell`, `NudgeDirection`, `PointerNudge`, `HintLabels` semantics.
- Produces:
  ```csharp
  // GridLayout additions
  public const int SubgridRows = 3;
  public const int SubgridCols = 3;
  public const string SubgridAlphabet = "sadfewcpg"; // row-major 9 labels; excludes h/j/k/l/r/m/pause
  public static IReadOnlyList<GridCell> CreateSubgrid(PixelRect cellBounds);
  public static (int X, int Y) CenterOf(PixelRect bounds);

  // NudgeHudLayout
  public readonly record struct NudgeHud(PixelRect BadgeRect, string Text, int PointerX, int PointerY);
  public static class NudgeHudLayout
  {
      public const int HudHeight = 22;
      public static NudgeHud Create(PixelRect monitorBounds, PixelRect cellBounds, int pointerX, int pointerY, string cellLabel, int monitorNumber);
      public static PixelRect OverlayBounds(PixelRect cellBounds, PixelRect hudBadgeRect);
  }
  // Text format: $"M{monitorNumber} {cellLabel} {pointerX},{pointerY}"
  // Badge width: Math.Max(80, (Text.Length * 7) + 12); place inside/near cell:
  // prefer above cell (cell.Y - height - 4) if >= monitor.Y, else below cell (cell.Bottom + 4) if <= monitor.Bottom - height,
  // else inside cell top-left +4; clamp X within monitor and Y within monitor; BadgeRect clamp to monitor work bounds.
  // TargetPolicy additions
  public static bool IsDesktopShellClass(string? className); // "Progman"/"WorkerW"
  public static bool IsInForegroundOnlyScope(bool isForeground, bool onlyForeground); // !onlyForeground || isForeground
  ```
- GridLayout.CreateSubgrid: validate cellBounds width/height >0 (throw ArgumentOutOfRangeException), 3×3 cells with exact integer division edge handling (long arithmetic), labels `SubgridAlphabet` row-major (`s a d`, `f e w`, `c p g`), negative origins supported.
- Tests: 3×3 count/labels/row-major order; bounds cover cell exactly (sum/edges no gaps); negative origin; zero/negative bounds throw; `CenterOf` odd/even sizes; NudgeHud text format, placement above/below/inside/clamping, OverlayBounds union; `TargetPolicy.IsDesktopShellClass` case-insensitive/null, IsInForegroundOnlyScope truth table.

- [ ] **Step 1: Write failing tests** per cases above.
- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~GridSubgridTests|FullyQualifiedName~NudgeHudLayoutTests|FullyQualifiedName~ScanScopePolicyTests"`
Expected: FAIL (types/members missing).

- [ ] **Step 3: Implement Core helpers** as specified; keep existing methods intact.
- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~GridSubgridTests|FullyQualifiedName~NudgeHudLayoutTests|FullyQualifiedName~ScanScopePolicyTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/GridLayout.cs src/KeyPeck.Core/TargetPolicy.cs tests/KeyPeck.Core.Tests/GridSubgridTests.cs tests/KeyPeck.Core.Tests/NudgeHudLayoutTests.cs tests/KeyPeck.Core.Tests/ScanScopePolicyTests.cs tests/KeyPeck.Core.Tests/TargetPolicyTests.cs
git commit -m "add subgrid HUD and scan scope helpers"
```

---

### Task 2: Grid/nudge subgrid, HUD, and monitor cycling integration

**Files:**
- Modify: `src/KeyPeck/HintController.cs`, `src/KeyPeck/OverlayManager.cs`, `src/KeyPeck/LayeredOverlay.cs`, `src/KeyPeck/Native/NativeMethods.cs` (only if needed)
- Tests: Core tests already in Task 1; add Core tests only if extracting additional pure logic (e.g., nudge key classification if desired).

**Interfaces:**
- Consumes: `GridLayout.CreateSubgrid`, `GridLayout.CenterOf`, `NudgeHudLayout.Create/OverlayBounds`, `NudgeHud`, `HintMatcher`, `OverlayManager`, `LayeredOverlay.TryRender`, `WindowsKeyboardLayout`/`Keymap` from 1A, `settings.SubgridInNudge`.
- Produces:
  - `OverlayManager.NextMonitor(IntPtr currentHandle)` returns next monitor cyclically (enumerates `Monitors.Enumerate()`; deterministic sorted order by X then Y then Handle; if current not found returns first; empty returns null).
  - `OverlayManager.ShowNudge(MonitorInfo monitor, PixelRect cellBounds, IReadOnlyList<GridCell> subgridCells, string prefix, IReadOnlySet<int>? visibleIndices, NudgeHud hud, double badgeScale = 1.0)` returns bool; reuses persistent per-monitor overlay; renders window bounds = `NudgeHudLayout.OverlayBounds(cellBounds, hud.BadgeRect)`; passes `cells: subgridCells`, `dim:false`, scaleX/Y, hud.
  - `LayeredOverlay.TryRender(...)` new optional parameter `NudgeHud? hud = null` (Task 3 will add optional badgeScale/palette after it; keep parameter order stable: `..., NudgeHud? hud = null` in Task 2; Task 3 extends signature carefully). Draw:
    - Grid lines clipped to union of `cells` bounds (not whole overlay window) so HUD area is not crossed; existing full-grid call still covers full monitor.
    - Subgrid cell badges centered via existing badge draw; labels `sadfewcpg` with prefix highlighting.
    - HUD: small rounded/rect badge at `hud.BadgeRect` with `hud.Text` using grid font, palette colors (Task 3 palette; use current default palette until then), and crosshair lines at `hud.PointerX/Y` across the selected cell bounds (clipped to cell bounds), using a 1px pen.
  - `HintController`:
    - `_settings` getter already present; use `_settings.SubgridInNudge`; store `_subgridCells`, `_subgridMatcher`, `_selectedCell`, `_nudgeHud`; session `StartHintMode` unchanged except Reset clears subgrid state.
    - `StartNudge(cellIndex)`: set pointer to cell center (`GridLayout.CenterOf`), store cell; if `settings.SubgridInNudge` create `_subgridCells = GridLayout.CreateSubgrid(cell.Bounds)` and `_subgridMatcher` with labels (uppercase mapping consistent with `HintMatcher` contract), else empty; show nudge overlay via `_overlays.ShowNudge(_activeMonitor, cell.Bounds, _subgridCells, prefix "", visible all, hud, _settings.BadgeScale)`; compute HUD with monitor index (find `_activeMonitor` index in `Monitors.Enumerate()` order or `1` fallback), cell.Label, pointer; if ShowNudge returns false Cancel. Keep `_session` phase Nudge (current behavior).
    - `ProcessNudgeKey(vk, shift, alt)` order:
      1. Backspace: existing return to flat grid (hide nudge overlay, `_gridMatcher` rebuilt, ShowGrid) — preserve existing behavior.
      2. R / Shift+Enter/Space: right click; Enter/Space: left click (existing).
      3. M key (`_sessionKeymap.TryGetLabelCharacter(vk, out ch) && ch == 'm' && !alt`): cycle monitor via `_overlays.NextMonitor`; if Grid: rebuild `_gridCells`/`_gridMatcher` for new monitor, reset prefix, ShowGrid; if Nudge: switch to Grid on new monitor (phase Grid, rebuild grid cells/matcher, ShowGrid); (M handled in Grid and Nudge; `ProcessGridKey` also handles M before matcher).
      4. Nudge direction: arrows or h/j/k/l via `_sessionKeymap.MatchesNudgeKey(vk, modifiersFromShiftAlt, out direction)`; existing `PointerNudge.Move`; update pointer/hud; re-render nudge overlay.
      5. Subgrid label typing: if `_subgridMatcher != null` and `_sessionKeymap.TryGetLabelCharacter(vk, out ch)`: feed uppercase char to `_subgridMatcher.Type`; Ignored/NoMatch → ignore (do NOT cancel); Updated → re-render nudge with visible indices/prefix; Completed → snap pointer to `_subgridCells[completedIndex].Bounds` center (via `GridLayout.CenterOf`), reset `_subgridMatcher` to fresh all-labels (clear prefix), update HUD/render; stay Nudge. Do not route arrows/hjkl/m/r/enter/space/backspace/esc here.
      6. Other keys: ignore as before.
    - `ProcessGridKey` handles `M` (cycle monitor, rebuild grid/prefix, ShowGrid) before matcher; label/grid matching remains keymap-aware (Phase 1A).
    - Add `public event Action<string>? StatusNotice`; raise `"No accessible controls — grid mode"` when automatic grid fallback happens due to scan timeout, busy, or zero targets (in RunScanAsync timeout/busy and OnScanCompleted zero-target paths, posted on UI thread/once per session; NOT when user presses `;` manually). App wiring/notices in Task 4 (Task 2 may expose event only; compile fine).
  - `OverlayManager.ShowHints`/`ShowGrid`/`ShowNudge` badge sizes multiply by `badgeScale` (task 3 will centralize via `OverlayMetrics`; Task 2 can pass 1.0/`settings.BadgeScale` with existing size formulas; ensure no break).
- Live Debug/JIT check: controlled foreground window: `;` grid, type cell label, nudge shows 3×3 subgrid + HUD/crosshair; type sublabel (e.g., `s` or `d`) pointer snaps to sub-cell center and stays nudge; arrows/hjkl still nudge; R right-clicks; Backspace returns grid; M cycles monitors only if multiple monitors available (single monitor check M re-renders same grid without crash); grid fallback zero-target emits StatusNotice string (if harness). No NativeAOT; clean up.

- [ ] **Step 1: Implement Task 1 helpers usage in OverlayManager/LayeredOverlay/LayeredOverlay.HUD and HintController** preserving existing behavior when `SubgridInNudge=false` and single monitor.
- [ ] **Step 2: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all existing + new tests pass, 0 warnings/errors.

- [ ] **Step 3: Live Debug/JIT check** per above; record evidence/limitations.
- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/HintController.cs src/KeyPeck/OverlayManager.cs src/KeyPeck/LayeredOverlay.cs
git commit -m "add grid subgrid nudge HUD and monitor cycling"
```

---

### Task 3: High-contrast palette and badge scale

**Files:**
- Create: `src/KeyPeck.Core/OverlayTheme.cs`, `tests/KeyPeck.Core.Tests/OverlayThemeTests.cs`
- Modify: `src/KeyPeck/LayeredOverlay.cs`, `src/KeyPeck/OverlayManager.cs`, `src/KeyPeck/HintController.cs`, `src/KeyPeck/Native/NativeMethods.cs`

**Interfaces:**
- Consumes: `AppSettings.BadgeScale`, `LayeredOverlay` palette/scale, `OverlayManager` sizes, `NativeMethods` SPI/GetSysColor.
- Produces:
  ```csharp
  public readonly record struct OverlayPalette(int BadgeBack, int BadgeText, int BadgePrefix, int Border, int Dim, int GridLine); // ARGB ints
  public static class OverlayTheme
  {
      public static OverlayPalette Default { get; } // current yellow theme: 0xFFFFF785, 0xFF111111, 0xFF7A6000, 0xFFE3BE23, 0x24000000, 0x80FFFFFF
      public static OverlayPalette HighContrast(int window, int windowText, int btnFace, int btnText, int highlight, int highlightText);
      // high contrast: BadgeBack=highlight, BadgeText=highlightText, BadgePrefix=highlightText, Border=windowText, Dim=0x40000000, GridLine=windowText (ensure contrasts; tests assert exact)
  }
  public static class OverlayMetrics
  {
      public const double MinBadgeScale = 0.8;
      public const double MaxBadgeScale = 2.0;
      public static double NormalizeBadgeScale(double value); // non-finite/<=0 => 1.0; clamp 0.8..2.0
      public static (int Width, int Height) HintBadgeSize(string label, double dpiX, double dpiY, double badgeScale);
      public static (int Width, int Height) GridBadgeSize(string label, double dpiX, double dpiY, double badgeScale);
      // current formulas * badgeScale: Hint ((9*len+12)*dpiX, 19*dpiY); Grid ((10*len+16)*dpiX, 24*dpiY); ceil, min 1.
  }
  ```
- NativeMethods: add `IsHighContrastOn()` using `SystemParametersInfoW(SPI_GETHIGHCONTRAST=0x0042, uiParam=size, ref HIGHCONTRASTW, 0)` with padded struct (cbSize=12 docs, pad to 64), `HCF_HIGHCONTRASTON=0x1`; add `GetSysColor(int index)` P/Invoke (user32) and constants (`COLOR_WINDOW=5`, `COLOR_WINDOWTEXT=8`, `COLOR_BTNFACE=15`, `COLOR_BTNTEXT=18`? Verify: COLOR_WINDOWTEXT=8, COLOR_BTNTEXT=18, COLOR_HIGHLIGHT=13, COLOR_HIGHLIGHTTEXT=14, COLOR_BTNFACE=15). Log failures with DebugLog when enabled.
- `OverlayManager`: compute palette per Show* call (`HighContrast` if `NativeMethods.IsHighContrastOn()` else `Default` using `GetSysColor`); pass `badgeScale` (from caller) and palette to `LayeredOverlay.TryRender`; `HintBadgeSize`/`GridBadgeSize` delegate to `OverlayMetrics` with monitor DPI and badgeScale.
- `LayeredOverlay.TryRender(PixelRect windowBounds, IReadOnlyList<OverlayBadge> badges, IReadOnlyList<GridCell>? cells, bool dim, double scaleX, double scaleY, NudgeHud? hud = null, double badgeScale = 1.0, OverlayPalette? palette = null)`: make brushes/pens instance state updated by `EnsurePalette(palette ?? Default)` (dispose old when changed); fonts scaled by `scaleY * badgeScale` (hint 12px, grid 13px; border pen width max(1, scaleX * badgeScale)); badge geometry passed already scaled by OverlayManager; Dim/GridLine/Crosshair use palette; HUD uses palette. Default existing call behavior when badgeScale=1/palette=null must render same as before.
- `HintController`: pass `_settings.BadgeScale` to `ShowHints`/`ShowGrid`/`ShowNudge` (OverlayManager overloads accept badgeScale param with default 1.0). No new UI toggle until 1B-2 (settings file supports BadgeScale).
- Tests Core `OverlayThemeTests`: Default values; HighContrast exact mapping; NormalizeBadgeScale (NaN/Inf/0/negative→1; 0.5→0.8; 3→2; 1.25 stays); Hint/Grid sizes at dpi 1/1.25/2 and badgeScale 1/1.5/2, ceil/min; no overflow weirdness.
- Live Debug/JIT: normal theme matches screenshots; simulate high contrast if safe via SPI? Do not leave system changed; can test `IsHighContrastOn`/`GetSysColor` returns expected baseline and use Core palette test; optionally harness calls LayeredOverlay.TryRender with HighContrast palette and BadgeScale 2.0 into a test overlay and validates true/visible without leaking handles; clean up.

- [ ] **Step 1: Write failing Core tests** per cases.
- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~OverlayThemeTests`
Expected: FAIL.

- [ ] **Step 3: Implement Core + app palette/scale changes**.
- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all pass, 0 warnings/errors.

- [ ] **Step 5: Live Debug/JIT check** (baseline + high-contrast/scale via harness if feasible; never leave OS high-contrast toggled); record.
- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck.Core/OverlayTheme.cs tests/KeyPeck.Core.Tests/OverlayThemeTests.cs src/KeyPeck/LayeredOverlay.cs src/KeyPeck/OverlayManager.cs src/KeyPeck/HintController.cs src/KeyPeck/Native/NativeMethods.cs
git commit -m "add high contrast palette and badge scale"
```

---

### Task 4: Foreground-only scanning, debug-log setting, and grid fallback notice

**Files:**
- Modify: `src/KeyPeck/UiaScanner.cs`, `src/KeyPeck/DebugLog.cs`, `src/KeyPeck/App.cs`, `src/KeyPeck/HintController.cs` (StatusNotice wiring), `src/KeyPeck/TrayIcon.cs` (only if notice API needed), `src/KeyPeck.Core/TargetPolicy.cs` (if not done Task 1)
- Tests: extend `tests/KeyPeck.Core.Tests/TargetPolicyTests.cs` (or ScanScopePolicyTests) for Task 1 helpers if needed; add tests if extracting debug log enable policy? App-layer no test project.

**Interfaces:**
- Consumes: `AppSettings.OnlyForeground`, `AppSettings.DebugLog`, `TargetPolicy.IsInForegroundOnlyScope/IsDesktopShellClass`, `HintController.StatusNotice`, `TrayIcon.ShowInfo`, existing notice throttle helper in App.
- Produces:
  - `UiaScanner.EnumerateWindows`: when `settings.OnlyForeground`, skip windows where `!TargetPolicy.IsInForegroundOnlyScope(hwnd == foregroundHwnd, true)` (only foreground regular window); still add occluders if needed; ensure foreground window class names still captured.
  - `UiaScanner.Scan`: desktop icons only when `!settings.OnlyForeground || TargetPolicy.IsDesktopShellClass(NativeMethods.GetClassName(foregroundHwnd))`; if foreground is taskbar (`TargetPolicy.IsTaskbarWindowClass`) its targets still included via foreground window; background taskbar targets excluded by scope filter.
  - `DebugLog`: `public static bool Enabled { get; private set; }` (volatile), initialized true if `KEYPECK_DEBUG=1`; add `public static void SetEnabled(bool settingsEnabled)` → `Enabled = EnvEnabled || settingsEnabled`; all existing checks keep working; writer/queue starts lazily as today; no behavior change when env disabled & setting off.
  - `App`: after loading settings and in `ApplySettings`/save paths call `DebugLog.SetEnabled(_settings.DebugLog)`; wire `_controller.StatusNotice += msg => _dispatcher.Post(() => ShowStatusNotice(msg))`; `ShowStatusNotice` uses `_tray?.ShowInfo("KeyPeck", msg)` with same/similar 2s consecutive throttle as context blocked (don't spam on repeated scans; message exact `"No accessible controls — grid mode"`). Ensure notice only on automatic fallback via HintController StatusNotice (Task 2), not manual `;`.
  - `HintController`: ensure `StatusNotice` raised on timeout/busy/zero-target fallback (Task 2 implemented; verify and add if missing).
- Live Debug/JIT checks:
  - OnlyForeground true: controlled foreground window + background test window -> scan labels only foreground (or Desktop shell handling); false labels both; taskbar/desktop behavior per setting.
  - DebugLog setting: settings JSON with `"DebugLog": true` (without env var) creates/writes debug log (async queue); false + env unset leaves no log/cheap; env `KEYPECK_DEBUG=1` still enables even if setting false.
  - Fallback notice: zero-target canvas/controlled window triggers StatusNotice text/log/tray info attempt; manual `;` does not raise StatusNotice.
  - Cleanup settings/processes/foreground/cursor; leave PID 13888/dist untouched.

- [ ] **Step 1: Implement OnlyForeground filter + DebugLog runtime toggle + App status notice wiring**.
- [ ] **Step 2: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all pass, 0 warnings/errors.

- [ ] **Step 3: Live Debug/JIT checks** per above; record evidence/limitations.
- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/UiaScanner.cs src/KeyPeck/DebugLog.cs src/KeyPeck/App.cs src/KeyPeck/HintController.cs src/KeyPeck/TrayIcon.cs src/KeyPeck.Core/TargetPolicy.cs tests/KeyPeck.Core.Tests/TargetPolicyTests.cs tests/KeyPeck.Core.Tests/ScanScopePolicyTests.cs
git commit -m "add foreground-only scan debug log setting and fallback notice"
```

---

### Task 5: Docs and Phase 1B-1 validation

**Files:**
- Modify: `README.md`, `docs/design.md`, `HANDOFF.md`, `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (status only if appropriate)

**Interfaces:**
- Consumes: Tasks 1–4.
- Produces: accurate docs for subgrid/HUD/monitor cycling, high contrast/badge scale, OnlyForeground, DebugLog setting, fallback status; updated test counts/live notes/limits.

- [ ] **Step 1: Update docs**
  - README: grid/nudge section subgrid labels `sadfewcpg`, HUD/crosshair, M monitor cycle, Backspace behavior; high contrast/badge scale behavior (badge scale via settings.json until 1B-2 UI), OnlyForeground setting (settings.json until 1B-2 UI), DebugLog setting (settings.json until 1B-2 UI), grid fallback notice; limits updated (multi-monitor monitor cycling only single monitor locally tested; high contrast palette Core/harness tested; NativeAOT pending).
  - docs/design.md: files/architecture additions (`OverlayTheme`, `OverlayMetrics`, `NudgeHudLayout`, `SubgridAlphabet`, status/notice/DebugLog), behavior sections, verification.
  - HANDOFF: branch/commit? (record main base fda8350 + Phase 1A merge c40a0df? actual main before Phase 1B = c40a0df; branch keypeck-phase1b), files table additions, test count after tasks (record actual), live checks/limits, Phase 1B-2 next steps.
  - Spec status: Phase 0+1A+1B-1 implemented; 1B-2/2/3 pending.
- [ ] **Step 2: Full verification**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all tests pass (record count), 0 warnings/errors.
- [ ] **Step 3: Live Debug/JIT smoke** covering grid subgrid/HUD/M, high contrast palette/scale harness, OnlyForeground, DebugLog setting, fallback notice (reuse Task 2–4 evidence or rerun safe subset); cleanup; record limitations; do not touch dist/PID 13888.
- [ ] **Step 4: Commit**

```powershell
git add README.md docs/design.md HANDOFF.md docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md
git commit -m "document phase 1B-1 coverage and visuals"
```

---

## Phase 1B-1 exit checklist

- [ ] Full tests/build green (record count).
- [ ] Grid subgrid (3×3 `sadfewcpg`), HUD/crosshair, monitor cycling `M`, Backspace-to-grid work; SubgridInNudge=false preserves flat nudge.
- [ ] High contrast palette + badge scale (0.8–2.0) wired through overlay rendering; Core tests pass; no handle/brush leaks.
- [ ] OnlyForeground scope honored by scanner/desktop/taskbar.
- [ ] DebugLog setting mirrors env var; disabled cheap; no hook-path logging added.
- [ ] Auto-grid fallback emits "No accessible controls — grid mode" notice; manual `;` does not.
- [ ] Docs/HANDOFF accurate; no NativeAOT claims; cleanup done; Phase 1B-2 (Settings window UI/per-app picker/onboarding/tray polish) still next.
