# Vimium Desktop

Vimium-style hint clicking for the whole Windows desktop.

Press **Shift+F** (or **Alt+;**), labels appear on clickable things across visible windows, type a label, and it clicks. When Windows accessibility cannot see something, press **;** for a grid and click any pixel.

Desktop shortcuts and icons are included; activating one opens it with a double-click.

## Requirements

- Windows 11
- .NET 8 Runtime (already installed). The .NET 8 SDK is only needed to build.

## Run

Build and publish (single-file exe, ~1.1 MB):

```powershell
dotnet publish src/VimiumDesktop -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

Start `dist\VimiumDesktop.exe`. It lives in the notification area (tray) as a yellow **f**. There is no main window. Run `dist\VimiumDesktop.exe --settings` to open Settings directly.

To start it automatically, put a shortcut to `VimiumDesktop.exe` in `shell:startup`.

## Lightweight build

The app is a plain Win32 .NET 8 tray process: no WPF, no WinForms, no WindowsDesktop framework reference, no GPU renderer.

- Tray, menus, settings, and help use native Win32 (`Shell_NotifyIconW`, `TrackPopupMenuEx`, a native settings window, `MessageBoxW`).
- Hints and grid use one Win32 layered popup per monitor (`UpdateLayeredWindow` with a 32bpp GDI+ bitmap), sized to the union of badges for hints and to the monitor only for grid; overlay windows and bitmaps are destroyed when hints close.
- Accessibility uses raw COM `IUIAutomation` (`Interop.UIAutomationClient`) with cached properties only (`AutomationElementMode_None`) — no live element references are kept, and no `PresentationFramework`/`PresentationCore` assemblies are loaded.
- Desktop icons are read directly from the desktop list view.

Measured on this machine (1920×1080 @ 125%):

| State | Before | Now |
|---|---:|---:|
| Idle working set / private | 59 MB / 14 MB | ~27–30 MB / ~7 MB |
| Hints visible working set / private | 155 MB / 111 MB | ~52–55 MB / ~11 MB |
| Grid visible working set / private | — | ~56 MB / ~11 MB |
| After hints close | 155–170 MB / 111–131 MB | ~44–50 MB / ~11–14 MB |
| GPU driver DLLs loaded | yes (WPF) | none |

Idle memory rises to ~44 MB after the first hint because UIAutomationCore and GDI+ load on first use.

## How to use

| Input | Action |
|---|---|
| `Shift+F` | Show hints when not typing in a text field. Passes through as a capital F when a text field is focused. |
| `Alt+;` | Always show hints (unless paused or a hint session is active). |
| Type a label | Click/invoke the matching thing. Labels are fixed-length home-row letters like Vimium (`sadfjklewcmpgh`). |
| Hold `Shift` + label | Right-click the matching thing instead. |
| `Backspace` | Remove one typed character; cancels if nothing is typed. |
| `Esc` | Cancel hints or grid. |
| `;` | While hints are showing: switch to grid mode. |
| Grid: type label | Move the pointer to that cell and enter nudge mode. |
| Nudge: arrows or `h/j/k/l` | Move pointer 10 px (`Shift` = 50 px, `Alt` = 1 px). |
| Nudge: `Enter` or `Space` | Left-click at the pointer. |
| Nudge: `R` or `Shift+Enter`/`Shift+Space` | Right-click at the pointer. |
| Nudge: `Backspace` | Go back to the grid. |
| `Ctrl+Alt+F12` | Pause or resume hints. |
| Mouse click / app switch | Cancels the current hint session. The click still reaches the app. |

Tray menu:

- **Pause hints / Resume hints**
- **Skip web browsers** (checked by default)
- **Settings...** — enable/disable triggers, browser skipping, and extra skipped apps.
- **How to use**
- **Quit**

### Browsers

Chrome, Edge, Firefox, Brave, Opera, and Vivaldi are skipped by default so an installed Vimium extension keeps handling web pages without the two fighting. Uncheck **Skip web browsers** in Settings (or the tray menu) to label browser controls with this app instead.

### Settings file

`%LOCALAPPDATA%\VimiumDesktop\settings.json`

```json
{
  "UseShiftF": true,
  "UseAltSemicolon": true,
  "SkipBrowsers": true,
  "ExtraSkippedProcesses": ["notepad"]
}
```

Process names are normalized (lowercase, no `.exe`). Skipped apps are excluded from scanning for every trigger.

## What v1 does and does not do

V1 focuses on the Shift+F hint-to-click flow plus the grid fallback. It does **not** implement the rest of Vimium (tabs, Vomnibar, marks, visual mode, find, history, zoom, copy link URL, open link in new tab).

Known limits:

- **Accessibility coverage varies.** Standard Win32/WPF/WinUI apps, Chrome/Edge 138+, and many Electron apps expose controls. Canvas/games, custom-drawn apps, and apps that do not implement accessibility may expose few or no controls — use grid mode.
- **Desktop icons depend on Explorer.** They are read from the desktop list view and skipped if `explorer` is added to the skip list (which also skips the taskbar).
- **Elevated windows are not covered.** Apps running as administrator, UAC prompts, the lock screen, and secure desktop cannot be reached by a normal-integrity process.
- **Exclusive fullscreen games** block topmost overlays; borderless windowed mode works better.
- **Shift+F typing guard is heuristic.** Standard text fields, Chrome's address bar, and legacy edit controls pass through. Spreadsheet cells, terminals, custom editors, or apps that do not expose focus correctly may still misfire. Escape hatches: per-app skip list, turning off Shift+F and using `Alt+;`, or tray Pause.
- **Occluded controls are skipped.** Controls hidden behind another window are not labeled. Visible background-window controls are labeled and clicking them activates that window.
- **Background clicks move the pointer** and use a real mouse click. Foreground buttons use UI Automation patterns when available, falling back to a real click.
- **Scan deadline is 2.5 seconds.** If accessibility does not finish in time, the scan is abandoned and grid mode opens.
- **Mixed-DPI multi-monitor** is designed for (per-monitor overlays and DPI scaling) but only tested on a single 1920×1080 display at 125% scaling.
- **Unsigned build.** Fine locally; downloaded copies may trigger SmartScreen. Antivirus may flag global hooks.
- **No network, no telemetry, no key logging.** An optional debug log is written to `%TEMP%\VimiumDesktop-debug.log` only when `VIMIUMDESKTOP_DEBUG=1` is set.

## Development

```powershell
dotnet test VimiumDesktop.sln
dotnet build VimiumDesktop.sln -c Release
dotnet publish src/VimiumDesktop -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

Projects:

- `src/VimiumDesktop.Core` — pure logic: labels/matcher, grid/nudge, badge placement, settings, typing/trigger policies.
- `src/VimiumDesktop` — native Win32 tray app: keyboard/mouse hooks, typing guard, raw COM UIA scanner, action executor, GDI+ layered overlays, controller, tray, settings window.
- `tests/VimiumDesktop.Core.Tests` — xUnit tests for Core.

Design and plan:

- `docs/superpowers/specs/2026-12-22-vimium-desktop-design.md`
- `docs/superpowers/specs/2026-12-22-lightweight-rewrite.md`
- `docs/superpowers/plans/2026-12-22-vimium-desktop.md`
