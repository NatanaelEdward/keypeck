# Vimium Desktop Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a Windows tray app that shows Vimium-style hint labels over visible clickable controls on `Shift+F` (or `Alt+;`), clicks the chosen control, and falls back to a click-anywhere grid when accessibility misses something.

**Architecture:** Pure logic lives in `VimiumDesktop.Core` (labels, matching, grid, geometry, settings, typing/trigger policies). The WPF app (`VimiumDesktop`) owns the low-level keyboard/mouse hooks, typing guard, UIA scanner, action executor, overlays, controller, tray, and settings window. Tests live in `tests/VimiumDesktop.Core.Tests`.

**Tech Stack:** C# 12, .NET 8, WPF + WinForms NotifyIcon, System.Windows.Automation (UIA), Win32 P/Invoke, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-vimium-desktop-design.md`

## Global Constraints

- Target: Windows 11, `net8.0-windows`, .NET SDK 8.0.428.
- Local-only: no network calls, no key logging, no telemetry.
- No new runtime dependencies beyond .NET 8 + Windows Desktop; test-only xUnit packages are allowed.
- Vimium hint alphabet: `sadfjklewcmpgh`; labels fixed-length and prefix-free.
- Trigger keys: `Shift+F` (guarded), `Alt+;` fallback, `Ctrl+Alt+F12` pause toggle.
- Skip list excludes processes from scanning for every trigger; browsers skipped by default: `chrome, msedge, firefox, brave, opera, vivaldi`.
- Hint overlay: click-through, no-activate, topmost, per-monitor; any mouse button or foreground change cancels hint mode.
- UIA scan deadline: 2.5 s; scan timeout or zero targets opens grid mode.
- Max targets: 600.
- No overlay during scanning.
- Exit criteria: Core tests pass, app builds in Release, end-to-end smoke passes on this machine.

## Review Focus

1. **First UIA scan / slow provider:** a cold or busy app can take long or expose fewer controls; hint mode must open labels or grid within 2.5 s and never hang. Pinned by integration smoke (cold start) and the controller timeout path.
2. **Typing guard timeout:** a hung provider must not freeze the keyboard hook; guard waits at most 80 ms and passes Shift+F through on timeout. Pinned by `TypingGuardPolicyTests` and the 80 ms wait in `TypingGuard`.
3. **Mouse click or foreground change while hints are visible:** hints must close, the click must reach the underlying app, and no stale label may fire later. Pinned by integration smoke.
4. **Occluded/background controls:** controls hidden behind another window must not be labeled; visible background-window controls should be labeled and clicked. Pinned by scanner occlusion logic + integration smoke with two overlapping test windows.
5. **Stale element at action time:** a control that disappears after the overlay closes must not crash; fallback click at saved point or graceful no-op. Pinned by `ActionExecutor` catch path + manual smoke.

---

### Task 1: Solution scaffold + hint labels/matcher + trigger policy

**Files:**
- Create: `.gitignore`, `VimiumDesktop.sln`, `src/VimiumDesktop.Core/VimiumDesktop.Core.csproj`, `src/VimiumDesktop.Core/HintLabels.cs`, `src/VimiumDesktop.Core/TriggerPolicy.cs`, `tests/VimiumDesktop.Core.Tests/VimiumDesktop.Core.Tests.csproj`, `tests/VimiumDesktop.Core.Tests/HintMatcherTests.cs`, `tests/VimiumDesktop.Core.Tests/HintLabelsTests.cs`, `tests/VimiumDesktop.Core.Tests/TriggerPolicyTests.cs`

**Interfaces:**
- Produces:
  - `VimiumDesktop.Core.HintLabels.Alphabet : string`
  - `HintLabels.Generate(int count) : IReadOnlyList<string>`
  - `enum HintKeyResult { Ignored, Updated, Completed, NoMatch }`
  - `sealed class HintMatcher(IReadOnlyList<string> labels)` with `Prefix`, `VisibleIndices`, `CompletedIndex`, `Type(char) : HintKeyResult`, `Backspace() : bool`
  - `enum TriggerAction { None, ShiftF, AltSemicolon, PauseToggle }`
  - `TriggerPolicy.Classify(int vkCode, bool shift, bool ctrl, bool alt, bool win, bool repeat, bool paused, bool shiftFEnabled, bool altSemicolonEnabled) : TriggerAction`

- [ ] **Step 1: Create repo/solution/projects**

Run `git init`; create `.gitignore` (`bin/`, `obj/`, `.vs/`, `TestResults/`, `dist/`, `*.user`); create the class library and xUnit project; add both to the solution and reference Core from tests.

- [ ] **Step 2: Write failing tests**

`HintLabelsTests`: 0→empty; 1→`["s"]`; 13→all single chars; 14→all 2 chars, first `"ss"`, second `"sa"`; 169→all 2-char; 170→all 3-char; all unique; every label length equals `ceil(log13(count))` (minimum 1); all labels use only `Alphabet`.

`HintMatcherTests`: initial visible = all; typing prefix filters and preserves order; completing a label sets `CompletedIndex`; wrong alphabet char returns `Ignored`; char that leaves zero matches returns `NoMatch`; `Backspace` removes one char, returns false when empty; fixed-length labels never complete early; `"s"` then `"a"` completes index 1 for 14 labels.

`TriggerPolicyTests`: `Shift+F` (vk 0x46) → `ShiftF`; with Ctrl/Alt/Win → `None`; `Alt+;` (vk 0xBA) → `AltSemicolon`; `Ctrl+Alt+;` (AltGr) → `None`; `Ctrl+Alt+F12` → `PauseToggle`; disabled trigger → `None`; paused → only `PauseToggle`; repeat → `None`.

- [ ] **Step 3: Run tests to confirm failure** (`dotnet test`).

- [ ] **Step 4: Implement `HintLabels`, `HintMatcher`, `TriggerPolicy`** per the signatures above. Labels: `length = 1; while (Pow(Alphabet.Length, length) < count) length++;` then base-13 padded with alphabet order. `Type`: lowercase; not in alphabet → `Ignored`; append; zero matches → `NoMatch`; single exact match → `Completed`; else `Updated`. `Classify`: PauseToggle first (vk 0x7B + ctrl + alt, no shift/win); then `Alt+;` if enabled (alt, not ctrl, not win, shift allowed? no: shift false); then Shift+F if enabled (shift, no ctrl/alt/win); paused blocks ShiftF/AltSemicolon; repeat blocks all.

- [ ] **Step 5: Run tests; commit** (`git add -A && git commit -m "scaffold core hint logic"`).

---

### Task 2: Grid layout + pointer nudge

**Files:**
- Create: `src/VimiumDesktop.Core/PixelRect.cs`, `src/VimiumDesktop.Core/GridLayout.cs`, `tests/VimiumDesktop.Core.Tests/GridLayoutTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct PixelRect(int X, int Y, int Width, int Height)` with `Right`, `Bottom`, `Contains(int x, int y)`, `Intersects(PixelRect other)`, `Intersect(PixelRect other)`
  - `readonly record struct GridCell(int Column, int Row, PixelRect Bounds, string Label)`
  - `GridLayout.Create(PixelRect monitorBounds) : IReadOnlyList<GridCell>`
  - `enum NudgeDirection { Left, Right, Up, Down }`
  - `PointerNudge.Move(int x, int y, NudgeDirection direction, bool shift, bool alt, PixelRect bounds) : (int X, int Y)` — 10 px normal, 50 px shift, 1 px alt (alt wins if both), clamped to bounds.

- [ ] **Step 1: Write failing tests**

`GridLayoutTests`: 1920×1080 → 160 cells (16×10), all 2-char labels, unique; 3840×2160 → 160 cells; 1280×1024 → ≤169 cells and 2-char labels; 300×200 → >0 cells, ≤169; cells tile the monitor without gaps/overlaps (check right/bottom edges and neighbor adjacency); labels row-major from `HintLabels.Generate(count)`; negative-origin monitor (`X=-1920`) works. `PointerNudge`: 10 px steps, shift 50, alt 1, clamped at bounds, alt+shift → 1 px.

- [ ] **Step 2: Run tests, confirm failure.**
- [ ] **Step 3: Implement `PixelRect`, `GridLayout`, `PointerNudge`.** Grid: `rows = clamp(round(sqrt(169.0 * height / width)), 1, 13)`, `cols = min(169 / rows, max(1, width))`; cap cols so `cols*rows <= 169`; cell bounds use integer division and last cell reaches monitor edge; labels = `HintLabels.Generate(cols*rows)`.
- [ ] **Step 4: Run tests; commit.**

---

### Task 3: Badge placement geometry

**Files:**
- Create: `src/VimiumDesktop.Core/BadgePlacer.cs`, `tests/VimiumDesktop.Core.Tests/BadgePlacerTests.cs`

**Interfaces:**
- Produces: `BadgePlacer.Place(PixelRect target, int badgeWidth, int badgeHeight, PixelRect bounds, IReadOnlyList<PixelRect> occupied) : PixelRect` and `BadgePlacer.IntersectsAny(PixelRect candidate, IReadOnlyList<PixelRect> occupied) : bool`.

- [ ] **Step 1: Write failing tests**: first choice top-left inside target; moves to top-right/bottom-left/bottom-right when occupied; moves above/below/center when all four corners occupied; result always fully inside bounds; falls back to clamped first choice when no free candidate; intersects uses half-open rectangles (touching edges do not intersect).
- [ ] **Step 2: Run tests, confirm failure.**
- [ ] **Step 3: Implement `BadgePlacer`**: candidates in order `(left+2, top+2)`, `(right-w-2, top+2)`, `(left+2, bottom-h-2)`, `(right-w-2, bottom-h-2)`, `(left, top-h-2)`, `(left, bottom+2)`, `(centerX-w/2, centerY-h/2)`; clamp each to bounds; return first non-intersecting; else return clamped first.
- [ ] **Step 4: Run tests; commit.**

---

### Task 4: Settings + process skip + typing guard policy

**Files:**
- Create: `src/VimiumDesktop.Core/AppSettings.cs`, `src/VimiumDesktop.Core/SettingsStore.cs`, `src/VimiumDesktop.Core/TypingGuardPolicy.cs`, `tests/VimiumDesktop.Core.Tests/SettingsTests.cs`, `tests/VimiumDesktop.Core.Tests/TypingGuardPolicyTests.cs`

**Interfaces:**
- Produces:
  - `sealed class AppSettings { bool UseShiftF = true; bool UseAltSemicolon = true; bool SkipBrowsers = true; List<string> ExtraSkippedProcesses = new(); bool ShouldSkipProcess(string processName); }`
  - `SettingsStore(string path)` with `Load() : AppSettings`, `Save(AppSettings)`, `static GetDefaultPath()` (`%LOCALAPPDATA%\VimiumDesktop\settings.json`).
  - `enum FocusKind { Unknown, Edit, ComboBox, DataItem, Document, Button, Other }`
  - `readonly record struct FocusSnapshot(FocusKind Kind, string? LegacyClassName, bool TimedOut = false)`
  - `TypingGuardPolicy.ShouldPassThrough(FocusSnapshot snapshot) : bool`
  - `TypingGuardPolicy.IsLegacyEditClass(string? className) : bool`

- [ ] **Step 1: Write failing tests**

`SettingsTests`: defaults; missing file → defaults; corrupt JSON → defaults; save/load round-trip; process names normalized (trim, lowercase, strip `.exe`, drop blanks/dupes); browsers skipped when `SkipBrowsers`; extra process skipped; browser not skipped when toggle off; extra skip still applies. `TypingGuardPolicyTests`: Edit/ComboBox/DataItem → pass; Document/Button/Other → don't pass; Unknown → pass; TimedOut → pass; legacy `Edit`, `RichEdit20W`, `Scintilla`, `WindowsForms10.EDIT.app...` → pass; `Chrome_WidgetWin_1` → false.

- [ ] **Step 2: Run tests, confirm failure.**
- [ ] **Step 3: Implement** with `System.Text.Json` (indented, case-insensitive, defaults on error); sanitize process list on load/save; `ShouldPassThrough` = `TimedOut || Kind is Unknown/Edit/ComboBox/DataItem || IsLegacyEditClass(LegacyClassName)`.
- [ ] **Step 4: Run tests; commit.**

---

### Task 5: App shell — WPF project, manifest, tray, settings window, help

**Files:**
- Create: `src/VimiumDesktop/VimiumDesktop.csproj`, `src/VimiumDesktop/app.manifest`, `src/VimiumDesktop/App.xaml`, `src/VimiumDesktop/App.xaml.cs`, `src/VimiumDesktop/TrayIcon.cs`, `src/VimiumDesktop/SettingsWindow.xaml`, `src/VimiumDesktop/SettingsWindow.xaml.cs`

**Interfaces:**
- Produces: tray events `PauseToggled`, `SkipBrowsersToggled(bool)`, `SettingsRequested`, `HelpRequested`, `QuitRequested`; `TrayIcon.SetPaused(bool)`, `SetSkipBrowsers(bool)`; `SettingsWindow(AppSettings current, Action<AppSettings> onSave)`.

- [ ] **Step 1: Create project** (`net8.0-windows`, `UseWPF`, `UseWindowsForms`, `OutputType=WinExe`, reference Core); manifest with `PerMonitorV2` and `asInvoker`; `App.xaml` `ShutdownMode=OnExplicitShutdown`, no `StartupUri`.
- [ ] **Step 2: Implement `TrayIcon`** with runtime-drawn yellow "f" icon, context menu items, double-click opens settings, tooltip.
- [ ] **Step 3: Implement `SettingsWindow`** with checkboxes (Shift+F, Alt+; fallback, skip browsers), multiline extra skip list, Save/Cancel; Save validates at least one trigger enabled, persists via `SettingsStore`, invokes callback; Cancel closes.
- [ ] **Step 4: Implement `App` startup** (single-instance mutex, load settings, create tray, open settings/help on tray events, save/apply skip-browser toggle; services wired in Task 8; for now placeholder no-op so app builds and starts). Add `How to use` text: Shift+F hints, type label, Esc cancel, Backspace, `;` grid, arrows/hjkl nudge, Enter/Space click, Alt+; fallback, Ctrl+Alt+F12 pause, tray Pause, browser skip note.
- [ ] **Step 5: Build** (`dotnet build VimiumDesktop.sln -c Release`), fix compile errors, commit.

---

### Task 6: Win32 interop + keyboard hook + typing guard

**Files:**
- Create: `src/VimiumDesktop/Native/NativeMethods.cs`, `src/VimiumDesktop/ProcessNames.cs`, `src/VimiumDesktop/KeyboardHook.cs`, `src/VimiumDesktop/TypingGuard.cs`, `src/VimiumDesktop/MouseHook.cs`

**Interfaces:**
- Produces:
  - `NativeMethods`: hooks, message loop, key state, foreground window, enum windows, window rect/class, cloaked check, monitor info, DPI, cursor, SendInput, window styles, WindowFromPoint/GetAncestor, GUI thread info, `SetWindowPos`.
  - `KeyboardHook` with `IsPaused`, `IsOverlayActive`, `ShouldPassShiftF`, `ShiftFEnabled`, `AltSemicolonEnabled` callbacks; events `ShiftFTriggered`, `AltSemicolonTriggered`, `PauseHotkeyTriggered`, `OverlayKeyDown(int vkCode)`; `Start()`, `Dispose()`. Dedicated thread with message loop; static hook callback; tracks modifier state, pressed keys, trigger latch; suppresses slow-path only; while overlay active swallows keys, ignores repeats, forwards non-modifier keydowns; injected events pass.
  - `TypingGuard(Func<AppSettings> settings)` with `ShouldPassShiftF() : bool` (foreground process skip / own process / legacy edit class → pass; UIA `FocusedElement` snapshot with 80 ms timeout → `TypingGuardPolicy.ShouldPassThrough`; timeout/error → pass).
  - `MouseHook` install/uninstall on UI thread; `Action? CancelRequested`; passes all events through; fires on any mouse button down.
  - `ProcessNames.GetName(int pid) : string` (cached, strips `.exe`, lowercase, never throws).

- [ ] **Step 1: Implement NativeMethods** with `LibraryImport`/`DllImport`; structs `KBDLLHOOKSTRUCT`, `MSLLHOOKSTRUCT`, `POINT`, `RECT`, `MONITORINFOEX`, `GUITHREADINFO`, `INPUT`/`MOUSEINPUT`; `SendInput` click helper.
- [ ] **Step 2: Implement ProcessNames + TypingGuard** per interfaces.
- [ ] **Step 3: Implement KeyboardHook** using `TriggerPolicy.Classify` on keydown; on trigger: suppress + latch vk until keyup + raise event; Shift+F passes untouched when `ShouldPassShiftF()` is true or paused; `Ctrl+Alt+F12` toggles pause event even when paused; overlay-active keys forwarded only when `IsOverlayActive()` true. Keep callback non-blocking.
- [ ] **Step 4: Implement MouseHook**; build Release; commit.

---

### Task 7: UIA scanner + action executor + overlays

**Files:**
- Create: `src/VimiumDesktop/HintTarget.cs`, `src/VimiumDesktop/UiaScanner.cs`, `src/VimiumDesktop/ActionExecutor.cs`, `src/VimiumDesktop/MonitorInfo.cs`, `src/VimiumDesktop/OverlayWindow.cs`, `src/VimiumDesktop/OverlayManager.cs`

**Interfaces:**
- Produces:
  - `sealed record HintTarget(AutomationElement Element, IntPtr WindowHandle, PixelRect Bounds, int ClickX, int ClickY, IntPtr MonitorHandle, bool IsForeground, string ControlTypeName, string Name);`
  - `sealed class UiaScanner { Task<IReadOnlyList<HintTarget>> ScanAsync(IntPtr foregroundHwnd, CancellationToken ct); }` — EnumWindows z-order; skips self/skipped processes/invisible/minimized/cloaked/zero-area; foreground first, taskbar last; UIA condition `IsControlElement && ControlType in {Button, Hyperlink, TabItem, MenuItem, CheckBox, RadioButton, ComboBox, Edit, ListItem, TreeItem, SplitButton, DataItem}`; filter enabled, !IsOffscreen, rect ≥4×4, intersects virtual screen, occlusion hit-test at center/quarter points (`WindowFromPoint` → `GetAncestor(GA_ROOT)` equals target hwnd); cap 600; check cancellation between windows/elements.
  - `sealed class ActionExecutor { Task ExecuteAsync(HintTarget target, bool isForeground); }` — foreground: Edit/ComboBox/DataItem → click; others try Invoke → Toggle → SelectionItem.Select → ExpandCollapse.Expand; fallback click. Background: click. Stale-element exceptions caught → fallback click; click = `SetCursorPos` + 15 ms + `SendInput` left down/up.
  - `sealed class MonitorInfo { IntPtr Handle; PixelRect Bounds; bool IsPrimary; }`
  - `OverlayManager`: enumerate monitors; `ShowHints(targets, labels, prefix)`, `ShowGrid(monitor, cells, prefix)`, `HideAll()`, `IsVisible`; per-monitor `OverlayWindow`.
  - `OverlayWindow`: click-through (`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`), topmost, no-activate, covers monitor physical bounds via `SetWindowPos`; renders badges/grid lines in local DIPs using per-window DPI; no focus theft.

- [ ] **Step 1: Implement MonitorInfo + OverlayWindow/OverlayManager** with badge drawing (yellow `#FFF785`, border `#E3BE23`, dark bold text, prefix chars grayed), `BadgePlacer` for hint labels, centered badges + faint grid lines for grid mode, hide/re-show, DPI conversion.
- [ ] **Step 2: Implement UiaScanner** per rules.
- [ ] **Step 3: Implement ActionExecutor** per rules.
- [ ] **Step 4: Build Release; commit.**

---

### Task 8: Hint controller + wiring + integration smoke

**Files:**
- Create: `src/VimiumDesktop/HintController.cs`; modify `src/VimiumDesktop/App.xaml.cs`, `src/VimiumDesktop/TrayIcon.cs` if needed; create `README.md`

**Interfaces:**
- Produces: `HintController` with `bool IsActive { get; }`, `void RequestHintMode()`, `void RequestCancel()`, `void HandleHookKey(int vkCode)`, `void TogglePause()`, `bool IsPaused { get; }`, `void Dispose()`.

- [ ] **Step 1: Implement controller state machine** per design: `Idle/Scanning/Hints/Grid/Nudge`; RequestHintMode sets `IsActive` synchronously then dispatches start; 2.5 s scan deadline → cancel + grid; zero targets → grid; labels via `HintLabels.Generate`; `HintMatcher`; overlay updates; Backspace/Esc/`;`; completion → hide overlays, 40 ms delay, `ActionExecutor.ExecuteAsync`; grid → pick cell → SetCursorPos + hide overlay + nudge; Enter/Space click; Backspace back to grid; foreground poll timer 150 ms; mouse hook cancel while active.
- [ ] **Step 2: Wire App**: create settings/guard/scanner/executor/overlays/controller/tray/hooks; hook events call controller (via dispatcher); pause toggle updates tray; skip-browsers toggle saves settings; settings save updates live; help dialog; shutdown disposes hooks/controller/tray; start hook.
- [ ] **Step 3: Build Release**; fix errors.
- [ ] **Step 4: Integration smoke on this machine** using a temporary WinForms test target (two buttons, checkbox, text box; button writes `clicked.txt`): run app + target; bring target foreground; send `Shift+F` via PowerShell `SendInput`; screenshot to confirm labels at 125% scaling; type first label; verify `clicked.txt`; test Esc; test typing guard (focus textbox, Shift+F → "F" typed, no overlay); test `Alt+;`; test `;` grid + nudge + click blank area; test mouse-click cancel; test foreground-change cancel; test skip list (add test target process, Shift+F passes through). Fix bugs and re-run.
- [ ] **Step 5: Publish Release** (`dotnet publish src/VimiumDesktop -c Release -r win-x64 --self-contained false -o dist`), write `README.md` (usage, settings, limitations, build/run), final `dotnet test`, commit.

---

## Self-review notes

- Spec coverage: tray/settings/help (Task 5), hook/typing guard/fallback/pause (Task 6), UIA hints/grid/overlay/action (Tasks 2,3,7,8), skip-list semantics (Tasks 4,7,8), mouse/focus cancel (Task 8), scan deadline (Task 8), tests/smoke/publish (Tasks 1–4, 8).
- Type names consistent across tasks: `PixelRect`, `HintTarget`, `GridCell`, `HintMatcher`, `TypingGuardPolicy`, `MonitorInfo`.
- Review Focus items each map to a task test or smoke step.
