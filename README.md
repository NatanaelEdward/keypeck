# KeyPeck

Press a key, type a short label, and click whatever is on your Windows screen.

KeyPeck puts Vimium-style hints on the whole desktop. Hit `Shift+F`, and labels appear on buttons, links, text fields, tabs, taskbar icons, and desktop shortcuts. Type the label and KeyPeck clicks it. If Windows accessibility can't see something, switch to a grid and click it anyway. New installs start in the **Safe** profile: hints, grid, nudge, and pause work while the global Vim keys pass through until you switch to **Full** in Settings (existing settings files keep Full).

It's a small Win32 tray app. No WPF, no WinForms, no browser extension, and no background polling.

![KeyPeck hint labels over a demo window](docs/screenshots/hints.png)

## Install

Download `KeyPeck.exe` from the [Releases](https://github.com/NatanaelEdward/keypeck/releases) page and run it. It's a native 64-bit Windows exe, so there's no .NET runtime to install.

KeyPeck has no main window. Look for the yellow **f** in the notification area, or under the hidden-icons arrow on the taskbar.

Run `KeyPeck.exe --settings` to open Settings directly. If KeyPeck is already running, this opens its Settings window.

To start it with Windows, tick **Start KeyPeck with Windows** in Settings, or put a shortcut to `KeyPeck.exe` in `shell:startup`.

## How to use

### Profiles and global shortcuts

New installs start in the **Safe** profile. Safe turns on the hint triggers (`Shift+F`, `Alt+;`), hint labels and clicks, grid/nudge (via `;` while hints are open or when a scan falls back), and `Ctrl+Alt+F12` pause. The global Vim keys below (`j`/`k`, `Alt+J`/`Alt+K`, `g` then `i`, `H`/`L`) are off and pass through to the app.

If you already have a `settings.json` from an older build without a `Profile` field, it loads as **Full**, so the old shortcuts keep working. Full (and a per-app `Full` mode) enables the global actions below. You can switch between **Safe** and **Full** and turn each global action on or off in Settings; the same fields remain in `settings.json` for manual edits.

In the **Full** profile, these work when you're not typing in a text field, KeyPeck isn't paused, the app isn't skipped or auto-paused, and the matching action is enabled. Browsers are skipped by default, so Vimium handles these inside Chrome and Edge; skipped apps' windows are also left out of hint scans. If you're in a text field and want to scroll, use `Alt+J` / `Alt+K`, which scrolls at the center of the foreground window. See [Contexts and pass-through](#contexts-and-pass-through) for when keys are passed through instead.

When focus input is enabled (Full or per-app Full, with `EnableFocusInput` on), `g` waits up to 600 ms for `i`. If an ordinary unmodified key follows, KeyPeck replays the `g` and that key in order as one synthetic batch (`gg` replays the first `g` and keeps the second pending; timeout replays `g`; remapped layouts replay their own focus-start key). An enabled trigger (`Shift+F`, `Alt+;`, or a custom trigger), an enabled global shortcut (`j`/`k`, `H`/`L`, `Alt+J`/`Alt+K`), or the pause hotkey runs normally and drops the pending `g` instead of replaying it. Pressing any physical modifier while `g` waits cancels the pending prefix immediately: the modifier passes through, the subsequent chord runs normally, nothing is replayed, and KeyPeck never synthesizes modifier releases. Switching apps, losing typing eligibility or focus-input permission, or the guard changing drops the pending `g` and routes the next physical key normally; pausing clears it immediately. Replay batches carry their originating window and cancellation generation, are discarded if modifiers, foreground or pause state changed before `SendInput`, and are never retried after a partial delivery.

Holding a scroll key (`j`/`k` or `Alt+J`/`Alt+K`) only keeps scrolling while the original window and conditions stay valid. Pausing, skipping, fullscreen/elevation/screen-reader auto-pause, a profile or toggle change, a foreground/layout/typing-guard/modifier change stops repeats and suppresses the key until you release it; a fresh press can scroll again when eligible. Queued wheel events are tied to the originating window and are dropped if the window, pause state or context changes, including after the cursor-parking settle delay. A cursor you move yourself is never restored over your movement.

When a text field has focus, keys type normally (`Shift+F` types `F`). Press `Esc` to leave the field; the app still receives `Esc` first, then KeyPeck moves focus out of the field so shortcuts work again. `gi` focuses the first text input, including modern Notepad's editor. `gi` waits for modifiers to be released like other clicks and rechecks the foreground window before clicking.

| Keys | Action |
|---|---|
| `j` / `k` | **Full** (or per-app Full) and Scroll keys on: scroll down / up in the foreground window. In Safe they pass through. |
| `Alt+J` / `Alt+K` | **Full** (or per-app Full) and Centered scroll on: scroll down / up even while typing in a text field, at the window center. In Safe they pass through. |
| `g` then `i` | **Full** (or per-app Full) and Focus input on: focus the first text input in the foreground window. In Safe it passes through as plain keys. |
| `H` / `L` | **Full** (or per-app Full) and Navigation keys on: go back / forward (`Alt+Left` / `Alt+Right`). In Safe they pass through. |
| `Ctrl+Alt+F12` | Pause or resume hints. Works in every profile and context unless Windows blocks the key. |

### Hints

| Keys | Action |
|---|---|
| `Shift+F` | Show hints when you're not typing in a text field. In a text field it types a capital `F` as usual. Guarded trigger: in a skipped app it types normally; while auto-paused it passes through with a notice. |
| `Alt+;` | Show hints without the typing check. Works unless KeyPeck is paused, a session is already open, the app is skipped (blocked with a notice), or the app is auto-paused (passed through with a notice). |
| Type a label | Click or activate that item. Labels use the Vimium home-row letters `sadfjklewcmpgh`, resolved from the active keyboard layout. |
| Hold `Shift` + type a label | Right-click that item. |
| Hold `Alt` + type a label | Single-click that item. In File Explorer this selects the file or folder instead of opening it. |
| `Backspace` | Delete the last typed character. Cancels if nothing is typed. |
| `Esc` | Cancel hints. When no hints are open and a text field has focus, leave the text field. |
| `;` | Switch to grid mode using the active layout's semicolon key (for example `Shift` plus the semicolon key on German QWERTZ). |
| Mouse click or scroll wheel | Cancels hints. The click or scroll still reaches the app underneath. |
| `Ctrl`/`Win` shortcuts, `Alt+Tab`, or switching to another app | Cancels hints and passes the shortcut to the app (an app switch proceeds). |

Skipped apps are not scanned. Unguarded triggers (`Alt+;` and unguarded custom triggers) are blocked there with a brief notice. Guarded triggers (`Shift+F` and custom triggers with `"Guarded": true`) pass through and type normally in a skipped app because skip snapshots cannot tell whether focus is editable. The built-in `Alt+;` trigger is unguarded, so it still works in terminals, remote desktop/VM windows, IME or Sticky/Filter Keys contexts, and per-app `HintsOnly`; `Shift+F` stays typing-guarded. A custom trigger can set `"Guarded": true` in `settings.json` to use the same typing check.

Hints and grid cells use the same fixed-length labels: 1 character for up to 14 targets or cells, 2 characters for up to 196, and 3 above that. Grid mode has at most 196 cells, so its labels are never longer than two characters. A letter that matches nothing cancels hints or grid.

Labels and trigger keys follow the foreground app's active keyboard layout. Non-Latin layouts (for example Russian) fall back to US physical key positions for triggers, the grid key, labels, and label modifier chords, so hints and grid stay usable. `AltGr` is distinct from `Alt`; a chord needing AltGr is not matched. Non-US layouts are covered by Core tests with fake layouts; real non-US/CJK live checks are still pending.

Desktop shortcuts work too. A normal label opens the shortcut with a double-click. `Shift` + label opens its right-click menu. Files and folders in File Explorer open with a double-click when you type their label, the same way desktop shortcuts do.

### Grid mode

Press the grid key (`;`, using the active layout's semicolon key; on German QWERTZ `Shift` is required) while hints are up, or let KeyPeck open the grid for you when a scan finds nothing, is busy, or takes longer than 2.5 seconds. When KeyPeck opens the grid automatically it shows a brief "No accessible controls — grid mode" notice (the same message is shown at most once every 2 seconds); pressing `;` yourself does not show the notice.

![KeyPeck grid mode](docs/screenshots/grid.png)

| Keys | Action |
|---|---|
| Type a cell label | Move the pointer to that cell and enter nudge mode. Cell labels and label keys follow the active layout (US physical fallback on non-Latin layouts). |
| Type a sub-label | In nudge mode, a 3×3 subgrid appears inside the selected cell with labels `sadfewcpg` (row-major). Typing one snaps the pointer to that sub-cell's center and stays in nudge mode. |
| Arrow keys or `h/j/k/l` | Nudge the pointer 10 px. Hold `Shift` for 50 px, or `Alt` for 1 px. `h/j/k/l` follow the active layout's labels. |
| `n` | Cycle to the next monitor. In grid mode this re-renders the grid on the next monitor; in nudge mode it switches to grid mode on the next monitor. `m` also works as a nudge-mode alias; in grid mode `m` is an ordinary label character. |
| `Enter` or `Space` | Left-click at the pointer. |
| `R` or `Shift+Enter` / `Shift+Space` | Right-click at the pointer. |
| `Backspace` | In nudge mode, go back to the grid (leaving the subgrid). In grid mode, delete a typed character; cancels if empty. |
| `Esc` | Cancel. |

Nudge mode shows a small HUD reading `M{monitor} {cell} {x},{y}` (for example `M1 ss 56,49`) with a crosshair over the selected cell. The subgrid labels `sadfewcpg` avoid the nudge direction letters `h/j/k/l`, right-click `R`, monitor cycle `n`/`m`, and `Backspace`, so typing them never collides with movement or clicks. The keyboard-hook capture policy routes all letter labels in nudge mode through the hook's active keymap (the typing-guard snapshot keymap when fresh, otherwise the settings/US fallback), so subgrid labels and `n`/`m` reach the nudge controller; Ctrl/Win/AltGr combinations pass through and cancel, and unknown non-letter keys cancel. Typing a letter that is not a subgrid label or nudge control key is ignored and leaves nudge mode active. One subgrid level is shown, not recursive levels. With `SubgridInNudge` set to `false`, nudge mode keeps the HUD and crosshair but shows no subgrid.

When Windows high contrast is on, overlays switch from the yellow theme to the system highlight/highlight-text/window-text colors, so badges stay readable. The `BadgeScale` setting (0.8–2.0, default 1.0) scales badge geometry, fonts, borders, grid lines, crosshair, and the HUD together with the monitor's DPI. Badge text shrinks to fit when a scaled badge is clamped to a small cell (for example subgrid badges at high `BadgeScale`), so labels stay readable without clipping; default-scale badges keep their normal font. With `OnlyForeground` set to `true`, hint scans label only the foreground window; the taskbar is scanned only when it is the foreground window, and desktop icons only when the desktop shell is in the foreground.

### Pause, tray, and settings

`Ctrl+Alt+F12` pauses and resumes hints. It works even while hints or the grid are open, and in every profile and context (including skipped or auto-paused apps) unless Windows blocks the key. Pausing cancels an open session and clears a pending `g`. While paused, all other keys pass through. Pressing the hotkey shows a brief `KeyPeck paused` or `KeyPeck resumed` tray notice; the tray menu pauses/resumes without a notice. While paused, the tooltip reads `KeyPeck - paused (Ctrl+Alt+F12)` and the tray icon changes to a dimmed icon with a red slash.

Right-click the tray icon for **Pause/Resume**, **Skip web browsers**, **Skip this app**, **Settings…**, **How to use**, **About KeyPeck…**, and **Quit**. Double-click the tray icon, or click the first-run balloon, to open Settings. Outside a pause the tooltip lists the enabled triggers (for example `KeyPeck - Shift+F, Alt+;`). **About KeyPeck…** shows the version, the releases page link, and that the app uses no network or telemetry.

**Skip this app** marks the app that was in the foreground before the tray menu opened as `Skip` in `PerAppModes` (UWP apps are resolved to their hosted app process) and shows a brief confirmation balloon. In a skipped app unguarded triggers, including `Alt+;`, are blocked with a brief notice, guarded triggers such as `Shift+F` still type normally, and its windows are left out of scans. Pause does not change this. Undo or change it under **Per-app modes** in Settings, or edit `PerAppModes` in `settings.json`.

![KeyPeck Settings with synthetic demo data](docs/screenshots/settings.png)

The screenshot above uses synthetic demo data and shows the current Settings window.

Chrome, Edge, Firefox, Brave, Opera, Vivaldi, Chromium, Arc, Zen, Floorp, LibreWolf, Waterfox, and Thorium are skipped by default, so Vimium can keep handling web pages. Turn off **Skip web browsers** in Settings if you'd rather have KeyPeck label browser controls (the toggle covers all of these). You can also set other apps to **Skip** under **Per-app modes** in Settings.

The Settings window is native Win32 and fits the monitor's work area. It rescales when moved to a display with another DPI and scrolls with its scrollbar, the mouse wheel, or `PageUp`/`PageDown` when the scaled layout is taller than the window. `Tab` / `Shift+Tab` move through the controls, `Enter` saves, and `Esc` cancels. Buttons, checkboxes, radios, edits, combos, and the list have accessible names.

What Settings edits:

- **Profile**: **Safe** or **Full**.
- **Triggers**: enable `Shift+F` and `Alt+;`. Custom triggers from `settings.json` appear in a read-only, scrollable summary; they are still added or changed only in `settings.json` (no recorder yet).
- **Global actions** (need Full): enable `j`/`k` scroll, `Alt+J`/`Alt+K` centered scroll, `H`/`L` back/forward, and `gi` focus input.
- **Options**: **Skip web browsers**, **Auto-pause for screen readers**, **Subgrid in nudge mode**, **Only label the foreground window**, **Enable debug log** (`KEYPECK_DEBUG=1` still forces logging on), **Start KeyPeck with Windows**, and **Badge scale** (0.8 to 2.0, default 1.0).
- **Per-app modes**: pick a running process from the Process list or type a process name (with or without `.exe`), choose **Full**, **HintsOnly**, or **Skip**, and use **Add / Update** or **Remove selected**. The list shows `process — Mode`. Old `ExtraSkippedProcesses` entries appear as **Skip** entries; saving moves them into `PerAppModes` and clears `ExtraSkippedProcesses`.
- **Reset defaults**: after confirming, sets Profile to Safe, re-enables triggers and actions, restores the default options (Skip web browsers, Auto-pause, Subgrid on; Only foreground and Debug log off), sets Badge scale to 1.0, and clears the per-app list. Custom triggers and the **Start KeyPeck with Windows** checkbox stay as they are until you press Save; Cancel leaves everything unsaved.
- **Version and releases**: the window shows the KeyPeck version and a **Releases...** button that opens the releases page in your browser. KeyPeck itself makes no network calls.

**Add / Update** rejects an empty process name, and **Remove selected** asks for a selection if none is selected. Save checks that Badge scale is a number from 0.8 to 2.0 and that at least one valid trigger (built-in or parseable custom) stays enabled, showing the message in the footer while keeping the window open. After settings save, the Start with Windows registry value is updated; a registry failure keeps the window open with the error. If KeyPeck started read-only because `settings.json` could not be read, Save shows an error instead of overwriting the file.

Settings are stored in `%LOCALAPPDATA%\KeyPeck\settings.json`. New installs with no settings file start in **Safe**. An existing valid file without a `Profile` field (including `{}`) loads as **Full**; explicit `Safe` and `Full` values are preserved. If the file is corrupt (truncated JSON or literal `null`), KeyPeck copies its bytes unchanged to `settings.json.corrupt` and starts in **Safe** without overwriting the original file. It warns once at startup, explains the backup location, and will only replace the damaged file after you explicitly save from Settings. If that backup cannot be written, KeyPeck reuses the read-only path: it warns, runs with Safe defaults, refuses saves, and never overwrites the damaged file. If the file can't be read because it is locked or access is denied, KeyPeck likewise warns, runs read-only with Safe defaults, and won't overwrite the file until you fix it and restart. Saving from Settings preserves fields the window doesn't show by merging only its own fields onto the latest settings: scalars come from the window, `CustomTriggers` come from the latest settings, and `PerAppModes` use a three-way merge, so your adds/changes/removals apply, unchanged entries pick up concurrent changes, and an app added concurrently by tray **Skip this app** survives. A tray **Skip this app** change made while Settings is open is not lost, while the window's own checkbox values win on Save, and `ExtraSkippedProcesses` is cleared on a Settings save.

On the first launch with no settings file, KeyPeck shows one info balloon: `KeyPeck is running — Shift+F or Alt+; shows hints. Right-click the tray icon for Settings.` It then best-effort saves the Safe defaults so the balloon only appears once (if that save fails, it can appear again next launch). Clicking the balloon opens Settings. Existing or corrupt settings files and read-only sessions do not show this balloon. If the tray icon isn't ready yet when KeyPeck starts (for example, Explorer is still starting at sign-in), the balloon and defaults save wait until the taskbar icon is added, so the first run isn't marked complete before the balloon appears.

Custom triggers are edited only in `settings.json`. Close KeyPeck before editing the file by hand so a later save from the running app can't overwrite your edit, then start KeyPeck again. Everything else Settings shows is saved through the window.

### Contexts and pass-through

KeyPeck checks the foreground app and input context on its typing-guard worker and applies this order, highest first:

1. **Global pause** (`Ctrl+Alt+F12`): all other keys pass through; pause still works.
2. **Per-app `Skip`**: unguarded triggers, including `Alt+;` and unguarded custom triggers, are blocked with a brief notice; guarded triggers (`Shift+F` and guarded custom triggers) pass through and type normally; the app's windows are left out of scans. This comes from **Skip this app**, a `Skip` entry in `PerAppModes`, `ExtraSkippedProcesses`, or the default browser list (`SkipBrowsers`). An explicit per-app mode overrides the browser and extra skip lists.
3. **Hard auto-pause**: the foreground window is elevated above KeyPeck's integrity level (if KeyPeck itself runs elevated, only higher-integrity windows auto-pause), the window rectangle covers its whole monitor (fullscreen cover), or a detected screen reader is running (`AutoPauseForScreenReader`, on by default). Keys pass through with a brief notice; explicit triggers don't fire; pause still works. Per-app modes do not override this.
4. **Per-app mode**: `PerAppModes` can set a process to `Full` (allow everything, overriding soft pass-through and the Safe profile for that app; per-action toggles still apply), `HintsOnly` (triggers and pause work; global keys pass through), or `Skip`.
5. **Soft pass-through**: terminals and consoles, remote desktop/VM apps, an active IME layout, or Sticky/Filter Keys on. Global Vim keys pass through; explicit triggers (`Alt+;` and unguarded custom triggers) still work; other keys pass through.
6. **Profile**: `Safe` passes the global Vim keys through; `Full` enables them (subject to the per-action toggles).

Notices for skip/auto-pause suppress only consecutive repeats of the same reason within 2 seconds; a different reason notifies immediately and resets the timer. Detected terminal/remote/screen-reader apps come from short fixed process and window-class lists; screen-reader detection rescans running process names at most every 5 seconds, and starting or stopping a screen reader takes effect on the next refresh after that cache (focus/foreground change, window move/size/minimize, a Windows settings change, or a settings save). IME detection is layout-file based and conservative; switching layouts or IMEs inside one app without changing focus is caught by live-HKL checks on the shortcut path. The fullscreen-cover test is a rectangle check, so a maximized normal window on a taskbar-less or auto-hide-taskbar monitor (including some secondary monitors) can be treated as fullscreen and auto-pause. Set `AutoPauseForScreenReader` to `false` in `settings.json` if screen-reader auto-pause is unwanted.

When the context snapshot is missing, for another foreground, has a layout mismatch, or an invalidated version, KeyPeck treats the context as unknown: it requests an asynchronous refresh and passes ordinary and trigger keys through without a false notice or opening hints. Pause still works. A fresh key press after the refresh uses the resolved policy, so an early trigger pressed during the refresh may need to be pressed again. Actions and context/keymap reads require a version-current snapshot; a version-current event-driven snapshot stays usable even if older than 1.5 seconds. Hint requests, navigation (`H`/`L`) and `gi` carry the originating window and context version and are revalidated before scanning or acting; if the foreground, context, pause state or trigger permission changed while the request was queued, the stale request is dropped. Intentional background hint selections still click their chosen target.

### settings.json

`settings.json` is pretty-printed JSON. Enum values are strings (`"Safe"`, `"Full"`, `"HintsOnly"`, `"Skip"`). Unknown or missing fields keep defaults, strings and collections are normalized on load and save, and the computed `HasEnabledTrigger` is never written. The Settings window edits every field below except `CustomTriggers`, which is JSON-only (shown read-only in Settings and preserved on Save/Reset), and migrates `ExtraSkippedProcesses` into `PerAppModes` on save; the table is still the reference for custom triggers and manual edits.

| Field | Meaning |
|---|---|
| `Profile` | `"Safe"` (default for a missing file/new install) or `"Full"` (default for an existing file without the field). |
| `UseShiftF`, `UseAltSemicolon` | Enable the built-in `Shift+F` (guarded) and `Alt+;` (unguarded) triggers. If no valid trigger (built-in or parseable custom) is enabled, `Shift+F` is re-enabled on load/save. |
| `SkipBrowsers` | Skip the default browser list (all names listed above). |
| `ExtraSkippedProcesses` | Old skip list: process names (with or without `.exe`) treated as `Skip` unless an explicit `PerAppModes` entry exists. Settings shows these as Skip entries and clears the list when it saves. |
| `EnableScrollKeys`, `EnableCenterScrollKeys`, `EnableNavigationKeys`, `EnableFocusInput` | Per-action toggles for `j`/`k`, `Alt+J`/`Alt+K`, `H`/`L`, and `g` then `i` (all default `true`). They only matter when Full (or per-app Full) allows the action; pause is always on. |
| `CustomTriggers` | Array of `{ "Chord": "...", "Guarded": false }`. Chords are modifiers `Ctrl`, `Alt`, `Shift`, `Win` plus one character or a named key (`F1`–`F24`, `Space`, `Tab`, `Enter`, `Esc`/`Escape`, `Backspace`, `Left`, `Right`, `Up`, `Down`, `Home`, `End`, `PageUp`, `PageDown`, `Insert`, `Delete`). Duplicate chords are normalized case-insensitively; built-ins win over a duplicate custom chord; the first duplicate custom wins. Custom triggers default to unguarded; `"Guarded": true` applies the typing guard. Malformed chords are ignored when the keymap is built and do not count for trigger validation, so if both built-ins are disabled with only malformed custom chords, `Shift+F` is re-enabled on load/save. |
| `PerAppModes` | Map of process name (case-insensitive, trailing `.exe` ignored) to `"Full"`, `"HintsOnly"`, or `"Skip"`. |
| `AutoPauseForScreenReader` | Default `true`. Set `false` to skip screen-reader auto-pause (other rules still apply). |
| `SubgridInNudge` | Default `true`. Show the 3×3 subgrid (`sadfewcpg`) in nudge mode so typing a sub-label snaps the pointer to that sub-cell's center; `false` keeps flat nudge with the HUD and crosshair but no subgrid. |
| `BadgeScale` | Overlay badge scale, clamped to 0.8–2.0 (default 1.0). Scales badge geometry, fonts, borders, grid lines, crosshair, and HUD with DPI. |
| `OnlyForeground` | Default `false`. When `true`, label only the foreground window (plus desktop icons when the desktop shell is foreground, or the taskbar when the taskbar is foreground). |
| `DebugLog` | Default `false`. Enables the same queued debug log as `KEYPECK_DEBUG=1`; the environment variable still forces logging on. |

```json
{
  "Profile": "Safe",
  "UseShiftF": true,
  "UseAltSemicolon": true,
  "SkipBrowsers": true,
  "ExtraSkippedProcesses": [],
  "EnableScrollKeys": true,
  "EnableCenterScrollKeys": true,
  "EnableNavigationKeys": true,
  "EnableFocusInput": true,
  "CustomTriggers": [
    { "Chord": "Ctrl+Shift+Space", "Guarded": false }
  ],
  "PerAppModes": {
    "windowsterminal": "Full",
    "mspaint": "HintsOnly",
    "somegame": "Skip"
  },
  "SubgridInNudge": true,
  "BadgeScale": 1.0,
  "AutoPauseForScreenReader": true,
  "OnlyForeground": false,
  "DebugLog": false
}
```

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
- **Elevated windows are out of reach.** Apps running as administrator, UAC prompts, the lock screen, and the secure desktop can't be reached from a normal-integrity process. KeyPeck auto-pauses (passing keys through with a notice) when the foreground window is elevated above its own integrity level; if KeyPeck itself is run elevated, only higher-integrity windows auto-pause.
- **Exclusive fullscreen games block the overlay.** Borderless windowed mode works better. KeyPeck also auto-pauses when a window rectangle covers its whole monitor (fullscreen cover) and passes keys through with a notice; a maximized normal window on a taskbar-less or auto-hide monitor, such as some secondary monitors, can be misclassified as fullscreen by that rectangle check.
- **The typing guard and context detection are best guesses.** `Shift+F` and guarded triggers pass through for standard text fields, editable documents such as modern Notepad's editor, legacy edit controls, UWP apps (KeyPeck resolves the hosted app process behind `ApplicationFrameHost`), an active IME layout, or a foreground app elevated above KeyPeck. Spreadsheet cells, terminals, and custom editors can still trip it, and CJK IMEs and non-US layouts have not been live-tested (`Alt+;` is unguarded; terminals, RDP/VM, active IME, and Sticky/Filter Keys contexts pass global keys through automatically and explicit `Alt+;` still works). Context detection uses short fixed process/window-class lists, a layout-file IME check, a 5-second screen-reader process check, and a fullscreen rectangle check; the snapshot refreshes on focus/foreground changes, foreground-window move/size/minimize events, `WM_SETTINGCHANGE`, and settings saves, and the shortcut path rechecks the live foreground/hosted keyboard layouts. Screen-reader start/stop waits for the next refresh after its 5-second cache. See **Contexts and pass-through** for limits and `PerAppModes`/`AutoPauseForScreenReader` escapes.
- **Hidden controls aren't labeled.** KeyPeck skips background windows fully covered by another visible window (KeyPeck's own windows count as occluders but are never labeled) and keeps a target only if its center or a quarter point still resolves to that top-level window. The foreground window is always scanned even if covered. Visible controls in background windows are labeled, and clicking one brings that window forward.
- **Click safety and remaining coordinate limits.** Every click waits up to 800 ms for modifiers to be released, and aborts if you pause, quit, start another session, switch the foreground window, cover the point with another root window, or if the cached point falls outside its bounds. Grid/nudge clicks and hint clicks use the intended target root separately from the original foreground, so a visible background window still works while a foreground switch aborts. UIA actions revalidate the live control's enabled state, type, name, and bounds; a changed, disabled or unverifiable control, timeout, or ambiguous pattern result aborts without a physical retry, and physical fallback is used only for a validated control with no suitable UIA pattern. A root/foreground check cannot detect same-window content changes for coordinate-only clicks.
- **Settings window limits.** The Settings window edits all UI-managed fields; custom triggers are still JSON-only (read-only summary, no key recorder). Local checks used Debug/JIT builds on one 1920×1080 display at 125% with synthetic DPI messages and a 1024×768 constrained window: clipped container, footer hit-tests, scrollbar/wheel/`PageUp`/`PageDown`, accessible names, and `WM_DPICHANGED` draft/selection/focus preservation. Real 200% scaling, moving between mixed-DPI or secondary monitors, physical `Shift+Tab`, clicking **Releases...**, full startup/registry-failure paths, and NativeAOT were not live-tested. `docs/screenshots/settings.png` was refreshed with synthetic demo data. The two-column layout stacks the per-app section below the left column when the usable width after margins/scrollbar cannot fit both columns, and footer controls are right-anchored; deterministic 96/120/144/168/192 DPI threshold tests and a real-window 120→192→120 DPI round-trip test preserve draft/list selection/focus and assert every child control fits the client width. Real 200% mixed-DPI/secondary-monitor moves remain unverified.
- **Tray and onboarding limits.** The paused icon was checked from pixel readbacks at 16×16 and 20×20 (a dimmed normal icon with a red slash, distinct from the normal icon, with no handle leak), not visually on light/dark taskbars or at 200%. Balloons were verified as accepted by the shell (`Shell_NotifyIconW`), not visually displayed; actual balloons depend on Windows notification/Focus Assist settings. First-run onboarding appears only when the settings file is missing and saves defaults best-effort, so it can repeat if that save fails; if the tray icon is not ready at launch, the balloon and defaults save wait for the first taskbar-created notification. Full `App.Run`, the real tray loop, and real balloon display were not launched end-to-end in local Phase 1B-2 checks; component harnesses and source inspection stood in. NativeAOT publish/live checks remain pending.
- **The build is unsigned.** Running it locally is fine. Downloaded copies may trigger SmartScreen, and antivirus tools sometimes flag global keyboard hooks.
- **Multi-monitor is only partly live-tested.** Monitor cycling (`n` in grid/nudge, `m` in nudge) was live-checked on a single display only (same-monitor re-render and switch to grid); cycling order across real monitors and HUD monitor numbers above `M1` still need a multi-monitor pass. Mixed-DPI multi-monitor setups are untested; the overlay is per-monitor and DPI-aware, but it has only been tested on one 1920×1080 display at 125%.
- **Some combinations are still unverified.** Local Phase 1A/1B-1 checks used Debug/JIT builds, controlled child windows, synthetic hook input, and fake layouts in Core tests; real non-US/CJK layouts (German, AZERTY, Russian), real IME/Filter Keys/screen-reader/elevated states, real fullscreen games, and the .NET 10 NativeAOT publish still need a Windows CI or real-machine pass. Sticky Keys detection and a controlled fullscreen-cover window were live-triggered in Phase 1A and restored. In Phase 1B-1, high contrast was validated from probed system colors and direct palette rendering, not an actual Windows high-contrast session; desktop icons under `OnlyForeground` were verified with a synthetic desktop shell because the active window covered the real icons; scan timeout/busy fallback notices were not forced live (they share the helper verified through the zero-target fallback); and the full app was not launched with the tray/hook. In Phase 1B-2, the Settings window/DPI/accessibility and tray state/onboarding/About were verified through Debug/JIT component harnesses without launching full `App.Run` (see the two limits above). The memory table predates the .NET 10 move; .NET 10 NativeAOT measurements are pending.
- **No network, no telemetry.** Debug logging is off by default and does no file I/O on the keyboard hook. Set `KEYPECK_DEBUG=1` or `"DebugLog": true` in `settings.json` for a queued debug log at `%TEMP%\KeyPeck-debug.log`. The writer uses a bounded 4096-line queue that drops the oldest lines under load, flushes on shutdown, and writes batches off the hook/UI threads. Log lines contain operation names, control types, window handles, screen points, boolean flags, overlay key codes/labels, foreground-process and window-class names, Win32/UIA numeric error codes, exception type names, and SendInput expected/actual counts and error codes when a call is short. Control/accessible names (including field contents), window titles, raw typed text, exception messages/stack traces, and raw key traces are not logged. The `KEYPECK_DEBUG=1` environment variable forces logging on even when `DebugLog` is `false`; the startup session-notification line is written after the setting is applied, so setting-only logging includes it. Disabled logging creates no log file and does not write.

## Development

Requires the .NET 10 SDK (`net10.0-windows`). The Core suite has 971 xUnit tests. The Windows suite has 13 tests: 7 deterministic noninteractive tests (hook routing, cancelled/stale-root actions, Settings layout/DPI draft preservation) and 6 real-input tests that are skipped unless you explicitly opt in.

```powershell
dotnet test KeyPeck.sln -c Release --nologo
dotnet build KeyPeck.sln -c Release --nologo
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist
```

Default `dotnet test` never injects input. In an isolated disposable Windows VM only, run the real-input tests with:

```powershell
$env:KEYPECK_INTERACTIVE_TESTS = '1'
try {
    dotnet test tests/KeyPeck.Windows.Tests -c Release --filter 'Category=Interactive'
} finally {
    Remove-Item Env:KEYPECK_INTERACTIVE_TESTS -ErrorAction SilentlyContinue
}
```

Publishing uses NativeAOT, which needs the Visual Studio C++ build tools with the C++ workload and the Windows SDK on the build machine. The GitHub Actions runner already has them; CI runs the Release tests and the noninteractive Windows suite before publishing. Running tests and regular builds only needs the .NET 10 SDK, and people using the exe don't need either the build tools or the .NET runtime.

Projects:

- `src/KeyPeck.Core` — label matching, grid/subgrid layout and nudge HUD layout, overlay theme/metrics, badge placement, profiles/settings migration and storage, key chords/layout resolver/keymap, context policy/detectors, shortcut/overlay/session state machines, typing-guard/focus-blur/target policies, input focus picking, UIA quarantine, process cache policy, settings layout thresholds, and replay/log queues.
- `src/KeyPeck` — Win32 tray app: hooks, typing guard with context detection, Windows keyboard-layout adapter, raw COM UIA scanner, action executor, layered overlay, controller, tray with Skip this app, paused icon and tooltip, settings window with profile/options/per-app picker and responsive stacking, first-run balloon, About/Help.
- `tests/KeyPeck.Core.Tests` - xUnit tests for Core (971 tests).
- `tests/KeyPeck.Windows.Tests` - deterministic Windows tests plus opt-in interactive input tests (7 noninteractive + 6 interactive).

Design notes live in [docs/design.md](docs/design.md).

## Credits and license

Inspired by [Vimium](https://github.com/philc/vimium), the Chrome extension by Phil Crosby and Ilya Sukhar. KeyPeck is an independent C#/.NET app and isn't affiliated with the Vimium project.

MIT licensed. See [LICENSE](LICENSE).
