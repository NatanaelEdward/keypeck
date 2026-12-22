# Vimium Desktop — Design

Date: 2026-12-22
Status: Approved scope (user said "build it, as your recommendation")

## Intent

Give the user Vimium's core pleasure — press **Shift+F**, see labels on clickable things, type a label, click — across the Windows desktop, not just inside Chrome. The user already has Vimium installed in Chrome and wants to use less mouse everywhere.

## Goals (v1)

- A Windows tray app (C#/.NET 8, WPF) that runs in the background.
- Press `Shift+F` (when not typing) to label clickable controls on all visible windows using Windows UI Automation (UIA).
- Type a label to invoke/click that control. `Esc` cancels, `Backspace` edits the typed prefix.
- Press `;` while hints are up, or when no targets are found, to switch to a grid overlay over the active monitor. Type a cell label, nudge the pointer with arrows or `h/j/k/l`, then `Enter`/`Space` to click. This is the fallback for anything UIA cannot see.
- Do not break normal typing: if a text-entry control is focused, `Shift+F` is passed through as a capital F. Provide a safe second trigger (`Alt+;`), per-app skip list, browser skip toggle, and tray Pause.
- Tray menu: Pause/Resume, Skip browsers toggle, Settings, How to use, Quit.
- Single instance. Local-only; no network, no key logging.

## Non-goals (v1)

- Full Vimium clone (tabs, Vomnibar, marks, visual mode, find, history, zoom, URL hierarchy, copy link URL, open link in new tab).
- Browser extension or DOM-level web hinting.
- Exclusive-fullscreen games, anti-cheat-protected apps, UAC/secure desktop, lock screen, elevated windows (unless app is run elevated manually, not a supported flow).
- Vision/computer-vision detection (possible later fallback).
- Installer, auto-update, auto-start, code signing.
- Mixed-DPI multi-monitor verification (code should be DPI-aware; this machine has one display).

## Constraints and findings

- Windows 11 build 26300, .NET SDK 8.0.428, Chrome 159, Edge 159, single 1920×1080 display at 125% scaling.
- UIA returns physical pixels; WPF uses DIPs. Local probe showed WinForms (DPI-unaware) seeing 1536×864 while UIA saw 1920×1080.
- UIA `IsOffscreen` ignores occlusion by other windows; we must hit-test candidate points with `WindowFromPoint` against the top-level window.
- Chrome 138+ has native UIA (works locally); Electron apps can expose UIA trees. Some controls are unnamed or mis-typed (local probe saw a `Group` advertising `Invoke`); filter to actionable control types, not every `Invoke`-capable node.
- Taskbar app buttons expose only `ScrollItem`; clicking must fall back to simulated mouse input.
- Shift+F is a typing key. There is no universal "typing" flag; guard = skip list + Win32 focus class + UIA focused element, with pass-through on timeout/uncertainty.
- UIA scans can block on hung apps and are slower on busy windows. Scan off the UI thread with a soft timeout and allow Esc/grid while scanning.
- Low-level keyboard hook callback must be fast; Windows silently removes slow hooks.
- Existing tools: Hunt & Peck (Windows, UIA, old/sporadic), Vimium Everywhere (Linux, Windows broken), Neverclick (vision-first, closed source), Vimac/Homerow/Shortcat (macOS). None is a complete Vimium-for-Windows.

## Approaches considered

1. One native Windows app, accessibility-first with grid fallback — chosen.
2. Hybrid: real Vimium in Chrome + native app for other apps — effectively what we ship by skipping browsers by default; the desktop app is the same.
3. Vision-first app — more universal but heavier, less precise, and not needed for v1; optional later fallback.

## Architecture

Solution `VimiumDesktop.sln`:

- `src/VimiumDesktop.Core` — pure logic, no WPF/Win32 UI dependencies:
  - hint label generation (fixed-length base-14 labels from Vimium's 14-character `sadfjklewcmpgh`; all labels same length: 1 char for ≤14 targets, 2 for ≤196, 3 above)
  - prefix matching and target ordering
  - grid layout (≤196 cells, roughly square, active-monitor dimensions in physical pixels)
  - geometry helpers (clamping, label collision avoidance)
  - settings model and JSON persistence
  - typing-target classification from a small `FocusedTarget` snapshot
- `src/VimiumDesktop` — WPF app (net8.0-windows, UseWPF + UseWindowsForms for tray):
  - `KeyboardHook`: `WH_KEYBOARD_LL` on a dedicated thread. Inactive: handles Shift+F (with typing guard) and Alt+; fallback. Active overlay: captures all keys, forwards to controller. Handles `Ctrl+Alt+F12` to toggle pause. Ignores injected keys. Tracks key repeats.
  - `TypingGuard`: skip list → pass; legacy focus class (`Edit`, `RichEdit*`, `Scintilla`) → pass; UIA `FocusedElement` with 80 ms timeout → pass for `Edit`, `ComboBox`, `DataItem`; timeout/error → pass. Runs only when Shift+F is pressed.
  - `UiaScanner`: enumerates visible, non-minimized, non-cloaked top-level windows in z-order, skipping our process and skipped processes (skipped processes are excluded for **every** trigger, including `Alt+;`); scans each with a UIA condition for actionable control types; filters disabled/offscreen/tiny/occluded elements; collects `HintTarget` with element, hwnd, physical rect, click point, monitor, priority (foreground first), name/type for diagnostics. Caps at 600 targets. Scans on a worker thread with a 2.5 s deadline; if the deadline passes, the scan is abandoned and grid mode opens instead.
  - `DesktopIconScanner`: Windows accessibility exposes the desktop's `SysListView32` only as an empty `FolderView` pane, so desktop icons are read directly from that list view (`LVM_GETITEMCOUNT`, `LVM_GETITEMRECT`, `LVM_GETITEMTEXTW` through a remote buffer in Explorer's process). Icons get the same occlusion hit-test and ordering (active-window priority when the desktop is foreground, otherwise after other app windows and before the taskbar); activating one sends a real double-click. Skipped when `explorer` is in the skip list.
  - `OverlayWindow` + `OverlayManager`: one transparent, topmost, no-activate, click-through (`WS_EX_TRANSPARENT`) tool window per monitor; covers that monitor; draws Vimium-style yellow hint badges and faint grid lines in grid mode. Never takes focus. No overlay is shown during scanning, so occlusion checks see the real desktop; overlays appear once targets are ready (or grid opens at the 2.5 s deadline).
  - `HintController`: state machine (`Idle` → `Scanning` → `Hints` → `Grid`/`Nudge`), owns targets, prefix, overlays. On completion: hide overlays, wait ~40 ms, run action on worker thread. Foreground targets use UIA patterns where appropriate (`Invoke`, `Toggle`, `SelectionItem.Select`, `ExpandCollapse.Expand`), falling back to mouse click; `Edit`/`ComboBox` focus via click; background-window targets and pattern-less controls use real mouse click. Grid/nudge uses `SetCursorPos` + `SendInput` click. While active, any mouse button press or foreground-window change cancels hint mode (the mouse event itself passes through); a `WH_MOUSE_LL` hook and a 150 ms foreground poll implement this.
  - `ActionExecutor`: pattern actions + `SendInput` mouse click; `SetCursorPos`; catches stale elements and falls back to saved click point.
  - `AppSettings` + `SettingsWindow`: checkboxes for Shift+F trigger, Alt+; fallback, skip web browsers (default on: chrome, msedge, firefox, brave, opera, vivaldi), and a text box of extra process names; saved to `%LOCALAPPDATA%\VimiumDesktop\settings.json`.
  - `TrayIcon` (WinForms NotifyIcon): Pause/Resume, Skip browsers toggle, Settings…, How to use, Quit. Runtime-drawn yellow "f" icon.
  - `App`: named mutex single instance, WPF `Application` with no main window, owns hook/controller/tray; `ShutdownMode=OnExplicitShutdown`.
- `tests/VimiumDesktop.Core.Tests` — xUnit tests for labels, matching, grid layout, settings, typing classification, geometry.

## Key behavior details

- Labels: fixed-length, prefix-free; targets ordered active window first, then other windows in z-order, taskbar last; within a window in UIA tree order. Typed prefix filters visible labels; full label triggers action. Wrong letters that cannot match any label cancel hint mode; Backspace pops one character (and cancels if prefix is empty in hint mode).
- Hint keys: alphabet chars `s a d f j k l e w c m p g h`; Shift ignored while typing labels; modifiers alone ignored; all non-modifier keys swallowed while overlay is active.
- Grid: active monitor of the foreground window; columns/rows chosen so `cols * rows <= 196` and roughly match screen aspect; each cell labeled with 2 chars. After picking a cell, pointer moves to cell center; arrow keys/`h j k l` nudge 10 px (Shift = 50 px, Alt = 1 px); `Enter`/`Space` clicks; `Backspace` returns to grid; `Esc` cancels.
- Trigger semantics: `Shift+F` when not typing opens hints; if foreground is in skip list or guard says typing, it passes through untouched. `Alt+;` bypasses the typing guard and opens hints unless paused or overlay is active, but still excludes skipped processes from scanning; if only skipped apps are visible it falls back to grid. `Ctrl+Alt+F12` toggles pause. Skipped browsers are passed through so the installed Vimium extension keeps handling Chrome pages.
- Target rule: include enabled, on-screen UIA elements of type `Button`, `Hyperlink`, `TabItem`, `MenuItem`, `CheckBox`, `RadioButton`, `ComboBox`, `Edit`, `ListItem`, `TreeItem`, `SplitButton`, or `DataItem`; exclude `Group`, `Pane`, `Document`, `Window`, `Text`, `Image`, `Slider`, `Spinner`, and `Custom` even if they advertise `Invoke`. Type membership is sufficient (patterns are optional, because taskbar buttons only expose `ScrollItem`); a candidate must be at least 4×4 px, intersect a monitor, and pass the occlusion hit-test at its center or one of four quarter points. Active window targets first, then other windows in z-order, taskbar last; cap 600.
- Mouse/focus while active: overlay is click-through; any mouse button down cancels hint mode and still reaches the underlying app; any foreground-window change (Alt+Tab, app switch, focus stolen) cancels hint mode.
- If scan yields zero targets, grid opens automatically. If scan has not finished at 2.5 s, it is abandoned and grid opens instead.

## Testing

- Unit tests for all Core logic.
- Manual/integration smoke on this machine:
  - small WinForms test target with buttons, checkbox, text box; run app; Shift+F; verify overlay screenshot; type label; verify target action fired; Esc cancels.
  - typing guard: focus text box, Shift+F types "F" and no overlay.
  - Alt+; fallback opens hints; grid mode clicks a blank area; Backspace/Esc behavior.
  - DPI check at 125%: labels land on controls in screenshot.
  - process skip: add target process to skip list, Shift+F passes through.
  - build/publish Release.
- Not verified here: elevated windows, exclusive fullscreen games, mixed-DPI multi-monitor, real Firefox, long-running/hung apps, code-signed distribution.

## Risks

- Shift+F guard can still misfire in custom editors/grids/terminals; escape hatch is skip list, Alt+; fallback, tray Pause.
- UIA coverage/latency varies by app; grid is slower but always clicks.
- Windows may silently remove a slow hook; callback stays minimal and does UIA only on Shift+F.
- Antivirus/SmartScreen may flag unsigned builds with global hooks; local use only in v1.

## Open items left to the builder

- Exact WPF overlay layout/collision placement details.
- Progman desktop icons: resolved after testing — UIA does not expose items, so `DesktopIconScanner` reads the desktop `SysListView32` directly and opens icons with a double-click.
- Runtime icon rendering details.
- Smoke-test harness details (temporary WinForms target).
