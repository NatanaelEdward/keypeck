# KeyPeck design notes

KeyPeck is a Windows tray app that puts Vimium-style hint labels on clickable things across the desktop. `Shift+F` shows hints, typing a label clicks the target, and `;` switches to a grid for anything Windows accessibility misses.

These notes cover how the current build is put together and why.

## Shape of the app

- .NET 8 WinExe targeting `net8.0-windows`, published with NativeAOT for `win-x64`. No WPF, no WinForms, no WindowsDesktop framework reference, and no .NET runtime on the user's machine.
- One NuGet package: `System.Drawing.Common` for GDI+ drawing. UI Automation goes through hand-written vtable calls in `Native/Uia.cs`, because NativeAOT has no built-in COM support. Settings use source-generated JSON.
- One STA UI thread owns a hidden message window, a `UiDispatcher` queue, the tray icon, overlay windows, and the settings window.
- A dedicated keyboard hook thread watches for triggers, global shortcuts, and `Ctrl+Alt+F12`, and captures keys while hints are active.
- UIA scans and click actions run on their own threads. A slow provider can't block the keyboard hook or the UI thread.

## Files

| File | Job |
|---|---|
| `Program.cs` | Single-instance mutex and startup. |
| `App.cs` | Hidden window, message loop, tray events, settings, help, shutdown. |
| `KeyboardHook.cs` | Low-level keyboard hook, trigger classification, key capture during sessions. |
| `MouseHook.cs` | Cancels hints when the mouse is clicked. |
| `TypingGuard.cs` | Event-driven foreground/focus snapshot updated off-thread; decides pass-through and handles Escape focus release. |
| `UiaScanner.cs` | Raw COM UIA scan of visible windows with cached properties. |
| `Native/Uia.cs` | Hand-written UI Automation COM vtable calls for NativeAOT. |
| `DesktopIconScanner.cs` | Reads desktop icons from the Explorer list view and returns click targets. |
| `ActionExecutor.cs` | Left-click, right-click, double-click, or UIA pattern action. |
| `HintController.cs` | State machine for scanning, hints, grid, and nudge. |
| `LayeredOverlay.cs` | Win32 layered popup drawn with GDI+ and `UpdateLayeredWindow`. |
| `OverlayManager.cs` | Places badges, sizes hint overlays to their union, and owns overlay lifetimes. |
| `TrayIcon.cs` | Native tray icon and popup menu. |
| `SettingsWindow.cs` | Native Win32 settings window. |
| `StartupRegistration.cs` | Reads and writes the current user's Run key for Start with Windows. |
| `KeyPeck.Core` | Label matching, grid layout, badge placement, settings storage, typing and trigger rules. |

## Behaviour

- **Labels:** fixed-length base-14 labels from `sadfjklewcmpgh`. One character covers up to 14 targets, two cover up to 196, three cover more. Labels are prefix-free, so a match is unambiguous.
- **Order:** targets in the foreground window come first, then other visible windows in z-order, then desktop icons, then the taskbar. Desktop icons move to the front when the desktop itself is focused.
- **Occlusion:** a target is kept only if `WindowFromPoint` at its center or a quarter point resolves to the same top-level window.
- **Hints:** the overlay window covers only the bounding box of the badges, not the whole monitor. Each overlay keeps a persistent DIB surface plus cached fonts, pen, and format, so typing a hint prefix reuses the surface and only redraws visible badges instead of allocating a new bitmap per key.
- **Grid:** covers the active monitor because it draws a dim layer and grid lines. Up to 196 cells, two-character labels. Grid redraws reuse the same persistent surface.
- **Global shortcuts:** `j`/`k` send a mouse-wheel notch to the foreground window, `Alt+J`/`Alt+K` do the same at the window center even while typing, `H`/`L` send `Alt+Left`/`Alt+Right`, and `gi` scans the foreground window for the first visible enabled edit/combo control or editable document and clicks it. `j`/`k`/`gi`/`H`/`L` pass through when typing, paused, or in a skipped process. A lone `g` is replayed after 600 ms if `i` doesn't follow; if the foreground changed in the meantime, or the pause hotkey is pressed, the replay is dropped. `gi` also requires the same foreground and a non-typing focus. Swallowed keydowns also swallow their matching keyup.
- **Scrolling:** wheel notches are queued to a dedicated scroll thread so cursor parking and its 20 ms settle delay never block the UI or hook thread. When the cursor must be moved (Alt+J/K or a cursor outside the window), it parks at the window center once, stays there while the key repeats, and returns 250 ms after the last notch. That avoids a sleep and cursor snap-back on every key repeat.
- **Right-click and single-click:** hold `Shift` while typing a hint label to right-click, or hold `Alt` to single-click. In File Explorer, `Alt` selects the file or folder instead of opening it. Every click action waits for Shift/Ctrl/Alt/Win to be released (up to 800 ms) and aborts rather than clicking with a modifier still down. In nudge mode, press `R` (or `Shift+Enter`/`Shift+Space`) to right-click, or `Enter`/`Space` to click; nudge clicks run off the UI thread with the same modifier wait.
- **File Explorer:** hinting a `ListItem` or `DataItem` in a `CabinetWClass` or `ExploreWClass` window double-clicks it, so files and folders open instead of only getting selected. Explorer's per-column property cells (`Edit` with class `UIProperty`, children of a row item) are skipped during scanning, so each file row gets one badge and hinting the name/date/type area can't fall through to the single-click edit path.
- **Typing guard:** `Shift+F` and global shortcuts pass through when the foreground process is skipped, the focused element is an edit/combo/data item control, an editable document (ValuePattern reports not read-only), or the legacy focus class is an edit control (including `RichEditD2DPT`, `RichEdit60W`, `_WwG`, `TEdit`, and `TMemo`). A worker thread keeps a UI Automation client warm and publishes an immutable snapshot of the foreground window, focused HWND, process skip decision, and pass-through decision. `EVENT_OBJECT_FOCUS` and `EVENT_SYSTEM_FOREGROUND` WinEvent hooks wake the worker to refresh; the worker also probes once at startup, and the keyboard hook only reads the snapshot and never waits on UIA, process lookup, or file I/O. There is no periodic UIA probe during steady typing while the WinEvent hooks are active; if hook installation fails, a 1500 ms fallback refresh runs. If the snapshot is stale, dirty, or for another foreground/focus HWND, the key passes through and a refresh is requested off-thread. Skipped-process snapshots return immediately without a focus check. Saving settings or toggling Skip browsers refreshes the snapshot. A worker stuck for 2 seconds is abandoned and replaced. `j`/`k`/`g`/`H`/`L` decisions read physical modifier state so a missed key-up can't leave Shift, Ctrl, or Alt stuck.
- **Escape leaves a text field:** plain `Esc` still reaches the app first (so cancel/close behaviour is preserved). After a 20 ms grace period, if the same editable control keeps focus and the foreground window did not change, the worker moves focus with UIA `SetFocus` to a neutral focusable control in that window. Targets are searched in order with bounded `FindFirst` calls: group/pane/tab/list/tree items first, then non-text controls, skipping offscreen elements and edit/combo/data/document controls. If the app already moved focus elsewhere, nothing else happens. Skipped processes and list/data items are never blurred.
- **Settings:** the settings window handles `Tab`/`Shift+Tab`, `Enter` (save), and `Esc` (cancel) through the dialog manager. Running `KeyPeck.exe --settings` while KeyPeck is already running posts a message to the hidden window and opens Settings there. The **Start KeyPeck with Windows** checkbox writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Settings save atomically through a temp file, keep a `.corrupt` copy of unreadable JSON, and normalize a file with both triggers disabled.
- **Scanning:** the UIA scan includes actionable control types plus controls exposing Invoke, Toggle, SelectionItem, or ExpandCollapse patterns, skips windows fully covered by a higher window, and caps concurrent scans so a hung provider can't lock out hint mode. Badge layout is computed once per session and filtered badges shrink the overlay. Explorer windows use an extra cache request with class names so per-column property cells can be skipped. A failed target-condition build aborts the scan instead of enumerating every descendant.
- **Skips:** browsers are skipped by default. Any skipped process is excluded from scanning for every trigger, including `Alt+;`.
- **Cancel:** `Esc`, a mouse button press, or a foreground window change ends the session. The mouse click still reaches the app. The low-level mouse hook lives on its own message-loop thread so mouse input never waits on overlay rendering or other UI-thread work.

## Why it's built this way

The first version used WPF for the overlay and WinForms for the tray. It idled around 59 MB and jumped to about 155 MB with hints visible, mostly from WPF's transparent window, the WPF/WinForms assemblies, and GPU driver DLLs.

The current build uses native Win32 surfaces:

- Tray and menus go through `Shell_NotifyIconW` and `TrackPopupMenuEx`.
- Hints use a layered popup (`UpdateLayeredWindow` with a 32bpp bitmap) and GDI+ drawing.
- Accessibility uses raw COM `IUIAutomation` with a cache request in `AutomationElementMode_None`, so no live element references are kept.
- Overlay windows and bitmaps are destroyed when a session ends.
- The tray icon comes from the exe's icon resource, so `System.Drawing.Common` doesn't load until the first hint.

NativeAOT is enabled in the project file. Building the native exe needs MSVC Build Tools with the C++ workload and the Windows SDK; users need neither those nor the .NET runtime. The GitHub Actions runner has the toolchain, so releases are built there. `Interop.UIAutomationClient` was replaced with hand-written vtable calls because NativeAOT has no built-in COM support, and settings use source-generated JSON.

## Measurements

Taken on Windows 11, 1920×1080 at 125% scaling:

| State | WPF build | Framework-dependent .NET build | NativeAOT build |
|---|---:|---:|---:|
| Idle working set / private | 59 MB / 14 MB | 27 MB / 7 MB | 14 MB / 4.2 MB |
| Hints visible | 155 MB / 111 MB | 52 MB / 10.5 MB | 34.5 MB / 6.6 MB |
| Grid visible | — | 55 MB / 11 MB | 34.7 MB / 6.7 MB |
| After closing hints | 155–170 MB / 111–131 MB | 44 MB / 10.5 MB | 26.8 MB / 6.6 MB |
| Published size | 295 KB plus PDBs | 1.04 MiB single exe | 3.37 MiB native exe |

A plain .NET 8 WinExe with no UI measured 21 MB working set and 5.7 MB private on the same machine. The NativeAOT build starts at 14 MB / 4.2 MB before UI Automation or GDI+ loads. Launch to keyboard hook installed averaged about 15 ms over 5 runs, against 87 ms for the framework-dependent build (process start to the first debug log line).

## Known limits

- UIA coverage depends on the app. Custom-drawn apps and games may expose nothing; grid mode still works.
- Elevated windows, UAC prompts, the lock screen, and the secure desktop are unreachable from a normal-integrity process.
- Exclusive fullscreen games block the overlay.
- The typing guard is a heuristic. Custom editors, spreadsheet cells, and terminals can still misfire; skip list, `Alt+;`, and pause are the escape hatches. Escape focus release only works when the app exposes another focusable control and keeps Win32 focus in the same edit; apps that refocus the field immediately (or expose no neutral focusable control) stay in typing mode.
- Mixed-DPI multi-monitor setups are implemented per monitor but only tested on one display.
- The binary is unsigned. Public downloads may trigger SmartScreen.
