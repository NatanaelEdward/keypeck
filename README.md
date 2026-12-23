# KeyPeck

Press a key, type a short label, and click whatever is on your Windows screen.

KeyPeck puts Vimium-style hints on the whole desktop. Hit `Shift+F`, and labels appear on buttons, links, text fields, tabs, taskbar icons, and desktop shortcuts. Type the label and KeyPeck clicks it. If Windows accessibility can't see something, switch to a grid and click it anyway.

It's a small Win32 tray app. No WPF, no WinForms, no browser extension, and no background polling.

![KeyPeck hint labels over a demo window](docs/screenshots/hints.png)

## Install

Download `KeyPeck.exe` from the [Releases](https://github.com/NatanaelEdward/keypeck/releases) page and run it. It's a native 64-bit Windows exe, so there's no .NET runtime to install.

KeyPeck has no main window. Look for the yellow **f** in the notification area, or under the hidden-icons arrow on the taskbar.

Run `KeyPeck.exe --settings` to open Settings directly. If KeyPeck is already running, this opens its Settings window.

To start it with Windows, tick **Start KeyPeck with Windows** in Settings, or put a shortcut to `KeyPeck.exe` in `shell:startup`.

## How to use

### Global shortcuts

These work when you're not typing in a text field, KeyPeck isn't paused, and the app isn't on the skip list. Browsers are skipped by default, so Vimium handles these inside Chrome and Edge; skipped apps' windows are also left out of hint scans. If you're in a text field and want to scroll, use `Alt+J` / `Alt+K`, which scrolls at the center of the foreground window.

`g` waits up to 600 ms for `i`. If an ordinary key follows, KeyPeck replays the `g` and that key in order. An enabled trigger (`Shift+F`, `Alt+;`) or a global shortcut (`j`/`k`, `H`/`L`, `Alt+J`/`Alt+K`) runs normally and drops the pending `g` instead of replaying it. Switching apps or the typing guard changing before the timeout drops the pending `g`; pausing clears it immediately.

When a text field has focus, keys type normally (`Shift+F` types `F`). Press `Esc` to leave the field; the app still receives `Esc` first, then KeyPeck moves focus out of the field so shortcuts work again. `gi` focuses the first text input, including modern Notepad's editor. `gi` waits for modifiers to be released like other clicks and rechecks the foreground window before clicking.

| Keys | Action |
|---|---|
| `j` / `k` | Scroll down / up in the foreground window. |
| `Alt+J` / `Alt+K` | Scroll down / up even while typing in a text field, at the window center. |
| `g` then `i` | Focus the first text input in the foreground window. |
| `H` / `L` | Go back / forward (`Alt+Left` / `Alt+Right`). |

### Hints

| Keys | Action |
|---|---|
| `Shift+F` | Show hints when you're not typing in a text field. In a text field it types a capital `F` as usual. |
| `Alt+;` | Show hints without the typing check, unless paused or a session is already open. Skipped apps' windows are left out of the scan. |
| Type a label | Click or activate that item. Labels use the Vimium home-row letters `sadfjklewcmpgh`. |
| Hold `Shift` + type a label | Right-click that item. |
| Hold `Alt` + type a label | Single-click that item. In File Explorer this selects the file or folder instead of opening it. |
| `Backspace` | Delete the last typed character. Cancels if nothing is typed. |
| `Esc` | Cancel hints. When no hints are open and a text field has focus, leave the text field. |
| `;` | Switch to grid mode. |
| Mouse click or scroll wheel | Cancels hints. The click or scroll still reaches the app underneath. |
| `Ctrl`/`Win` shortcuts, `Alt+Tab`, or switching to another app | Cancels hints and passes the shortcut to the app (an app switch proceeds). |

Hints and grid cells use the same fixed-length labels: 1 character for up to 14 targets or cells, 2 characters for up to 196, and 3 above that. Grid mode has at most 196 cells, so its labels are never longer than two characters. A letter that matches nothing cancels hints or grid.

Desktop shortcuts work too. A normal label opens the shortcut with a double-click. `Shift` + label opens its right-click menu. Files and folders in File Explorer open with a double-click when you type their label, the same way desktop shortcuts do.

### Grid mode

Press `;` while hints are up, or let KeyPeck open the grid for you when a scan finds nothing or takes longer than 2.5 seconds.

![KeyPeck grid mode](docs/screenshots/grid.png)

| Keys | Action |
|---|---|
| Type a cell label | Move the pointer to that cell and enter nudge mode. |
| Arrow keys or `h/j/k/l` | Nudge the pointer 10 px. Hold `Shift` for 50 px, or `Alt` for 1 px. |
| `Enter` or `Space` | Left-click at the pointer. |
| `R` or `Shift+Enter` / `Shift+Space` | Right-click at the pointer. |
| `Backspace` | In nudge mode, go back to the grid. In grid mode, delete a typed character; cancels if empty. |
| `Esc` | Cancel. |

### Pause, tray, and settings

`Ctrl+Alt+F12` pauses and resumes hints. It works even while hints or the grid are open. Pausing cancels an open session and clears a pending `g`.

Right-click the tray icon for **Pause/Resume**, **Skip web browsers**, **Settings…**, **How to use**, and **Quit**. Double-click the tray icon to open Settings. Settings supports `Tab` / `Shift+Tab`, `Enter` to save, and `Esc` to cancel.

![KeyPeck Settings](docs/screenshots/settings.png)

Chrome, Edge, Firefox, Brave, Opera, and Vivaldi are skipped by default, so Vimium can keep handling web pages. Turn off **Skip web browsers** in Settings if you'd rather have KeyPeck label browser controls. You can also add other apps to the skip list there.

Settings are stored in `%LOCALAPPDATA%\KeyPeck\settings.json`. If the file is corrupt, KeyPeck copies it to `settings.json.corrupt` and starts with defaults. If the file can't be read because it is locked or access is denied, KeyPeck warns, runs read-only with defaults, and won't overwrite the file until you fix it and restart.

## How light it is

KeyPeck builds as a .NET 10 NativeAOT WinExe with a native Win32 tray, settings window, and layered overlay. It doesn't need the .NET runtime and doesn't load WPF, WinForms, or GPU driver DLLs.

The table is the last measurement from v0.5.3, built with .NET 8, on a 1920×1080 display at 125% scaling:

| State | Framework-dependent .NET build | NativeAOT build |
|---|---:|---:|
| Idle working set / private | 27 MB / 7 MB | 14 MB / 4.2 MB |
| Hints visible | 52 MB / 10.5 MB | 34.5 MB / 6.6 MB |
| Grid visible | 55 MB / 11 MB | 34.7 MB / 6.7 MB |
| After closing hints | 44 MB / 10.5 MB | 26.8 MB / 6.6 MB |
| Published size | 1.04 MiB single exe | 3.39 MiB native exe |

The .NET 10 NativeAOT build hasn't been re-measured yet; that needs the Visual Studio C++ build tools and Windows SDK, which CI has. A framework-dependent .NET 10 Release JIT build on the same display measured 27.3 MB / 6.9 MB idle, 62.5 / 19.8 MB with hints, 63.1 / 20.0 MB in grid mode, and 47.9 / 12.3 MB after closing hints (working set / private, `KEYPECK_DEBUG` unset). It is a different build type, so don't compare those numbers row for row with the v0.5.3 table.

The exe is bigger because the runtime is inside it. On the v0.5.3 build, launch to keyboard hook ready averaged about 15 ms, down from 87 ms.

UIAutomationCore and GDI+ load the first time you open hints, so memory stays higher after that. Hint overlays are sized to the labels on screen and destroyed when the session closes. Grid mode uses a full-monitor bitmap.

Accessibility goes through raw COM `IUIAutomation` with cached properties only, using hand-written vtable calls. KeyPeck keeps no live element references between scans.

## Limits

- **Accessibility varies by app.** Standard Win32, WPF, WinUI, UWP apps hosted in `ApplicationFrameHost`, Chrome/Edge 138+, and many Electron apps expose controls. Canvas-heavy apps, games, and custom-drawn UIs may expose little or nothing; grid mode still works there.
- **Elevated windows are out of reach.** Apps running as administrator, UAC prompts, the lock screen, and the secure desktop can't be reached from a normal-integrity process. KeyPeck passes shortcuts through when the foreground window is elevated above its own integrity level.
- **Exclusive fullscreen games block the overlay.** Borderless windowed mode works better.
- **The `Shift+F` typing guard is a best guess.** It passes through for standard text fields, editable documents such as modern Notepad's editor, legacy edit controls, UWP apps (KeyPeck resolves the hosted app process behind `ApplicationFrameHost`), and when an IME layout is active or the foreground app is elevated above KeyPeck. Spreadsheet cells, terminals, and custom editors can still trip it, and CJK IME pass-through has not been live-tested. Add the app to the skip list, use `Alt+;`, or pause KeyPeck.
- **Hidden controls aren't labeled.** KeyPeck skips windows fully covered by another visible window (including KeyPeck's own windows, which occlude but are never labeled) and keeps a target only if its center or a quarter point still resolves to that window. Visible controls in background windows are labeled, and clicking one brings that window forward.
- **The build is unsigned.** Running it locally is fine. Downloaded copies may trigger SmartScreen, and antivirus tools sometimes flag global keyboard hooks.
- **Mixed-DPI multi-monitor setups are untested.** The overlay is per-monitor and DPI-aware, but it has only been tested on one 1920×1080 display at 125%.
- **Some combinations are still unverified.** The current .NET 10 work was smoke-tested on that single display with a controlled WinForms window and UWP Settings/Calculator on Debug/JIT builds and measured on a Release JIT build; the .NET 10 NativeAOT build, a real CJK IME layout, mixed-DPI multi-monitor setups, and real third-party hung accessibility providers still need a Windows CI or real-machine pass.
- **No network, no telemetry.** Debug logging is off by default and does no file I/O on the keyboard hook. Set `KEYPECK_DEBUG=1` for a queued debug log at `%TEMP%\KeyPeck-debug.log` (bounded queue, drops oldest lines under load, flushed on exit; it records overlay key codes, process names, and action traces).

## Development

Requires the .NET 10 SDK (`net10.0-windows`).

```powershell
dotnet test KeyPeck.sln --nologo
dotnet build KeyPeck.sln -c Release --nologo
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist
```

Publishing uses NativeAOT, which needs the Visual Studio C++ build tools with the C++ workload and the Windows SDK on the build machine. The GitHub Actions runner already has them. Running tests and regular builds only needs the .NET 10 SDK, and people using the exe don't need either the build tools or the .NET runtime.

Projects:

- `src/KeyPeck.Core` — label matching, grid layout, badge placement, settings and startup policies, shortcut/overlay/session state machines, typing-guard and target policies, input focus picking, UIA quarantine, process cache policy, and replay/log queues.
- `src/KeyPeck` — Win32 tray app: hooks, typing guard, raw COM UIA scanner, action executor, layered overlay, controller, tray, settings window.
- `tests/KeyPeck.Core.Tests` — xUnit tests for Core.

Design notes live in [docs/design.md](docs/design.md).

## Credits and license

Inspired by [Vimium](https://github.com/philc/vimium), the Chrome extension by Phil Crosby and Ilya Sukhar. KeyPeck is an independent C#/.NET app and isn't affiliated with the Vimium project.

MIT licensed. See [LICENSE](LICENSE).
