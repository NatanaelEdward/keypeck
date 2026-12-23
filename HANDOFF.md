# KeyPeck handoff

Notes for the next agent picking up this repo.

## What it is

KeyPeck is a Windows tray app that puts Vimium-style hint labels on clickable controls across the desktop. `Shift+F` shows hints, typing a label clicks the target, and `;` switches to a grid for apps that expose little to Windows accessibility. New installs start in the **Safe** profile (hints, grid, nudge, pause; global Vim keys pass through); existing settings files without `Profile` keep **Full**.

- Repo: https://github.com/NatanaelEdward/keypeck (release branch `main`; Phase 0 commits on local `main` at `fda8350`, local ahead of `origin/main`, not pushed; Phase 1A work on `keypeck-phase1a`, base `470ea7c`, code tip `7940601`, Task 7 docs pass on top — run `git log -1` for the latest hash)
- Latest release: https://github.com/NatanaelEdward/keypeck/releases/tag/v0.5.3 (commit `5b543b2`)
- Local exe: `dist\KeyPeck.exe` is the v0.5.3 artifact (pre-Phase 0, .NET 8 NativeAOT): 3,553,792 bytes, SHA256 `62B78D017E167D0FB2BE863608DC3152CC05AF21C5E0719D1E287E7B58EAF3AC`. It has not been rebuilt for .NET 10 locally because this machine lacks MSVC C++ build tools and the Windows SDK. Do not treat it as the current .NET 10 build.
- A pre-existing running user `dist\KeyPeck.exe` (PID 13888 during Phase 1A checks) was left untouched; do not kill it without user approval. It holds a global hook, so run live harnesses by driving the real internal classes in-process instead of installing a second OS hook.
- Working tree is clean at handoff (after the Phase 1A docs commit).

## Working agreements

- Tell the user what changed first. Local commits were approved for Phase 0 and Phase 1A ("do local git"); pushing or releasing still needs explicit user approval.
- Keep everything local in the repo. The repo is public.
- Release notes, README edits, and replies should read plainly. Avoid stock AI phrasing.
- Screenshots must contain no personal or sensitive data. Use fake demo windows.
- Preserve existing behaviour: `Shift+F`, `Alt+;`, hint labels, `;` grid, nudge, pause `Ctrl+Alt+F12`, skip list and default browser skips, desktop icons, native tray and settings, `j`/`k` scroll, `gi` focus input, `H`/`L` back/forward, right-click (`Shift`+label or `R`/`Shift+Enter`/`Shift+Space`), `Alt`+label single-click, `Alt+J`/`Alt+K` centered scroll while typing, Escape focus release, and Explorer double-click. Phase 1A keeps these for existing `Full` users, adds `Safe` defaults for new installs, layout-aware keys, context auto-pass/auto-pause, per-app modes, and tray Skip this app.
- New shortcuts must respect the typing guard, skip/list and per-app modes, pause state, layout resolution, context policy, and overlay modes.
- When a bug report is app-specific, ask which app and view before guessing.

## Architecture

- .NET 10 WinExe targeting `net10.0-windows`, published with NativeAOT for `win-x64`. No WPF, WinForms, or WindowsDesktop reference. Users need no .NET runtime.
- Only NuGet package: `System.Drawing.Common` 10.0.0 (GDI+ overlay drawing).
- UI Automation uses hand-written COM vtable calls in `src/KeyPeck/Native/Uia.cs`; `Interop.UIAutomationClient` is intentionally absent because NativeAOT has no built-in COM support. `IUIAutomation2` sets a 1000 ms connection timeout and 2000 ms transaction timeout, with fallback to `CUIAutomation`.
- Settings JSON uses a source-generated `JsonSerializerContext`. Enums serialize as strings (`Safe`/`Full`/`HintsOnly`/`Skip`). Computed `HasEnabledTrigger` is `[JsonIgnore]`. Published `AppSettings` is treated as immutable: tray Skip, Skip browsers, and Settings save clone the current snapshot, save it, then replace the reference, rebuild the fallback keymap, and refresh the typing guard.
- One STA UI thread owns the hidden message window, `UiDispatcher`, tray icon, overlay windows, and settings window.
- Separate threads: keyboard hook, mouse hook (own message loop), scroll, key replay worker (fixed 256-entry ring), UIA scans, UI action workers, typing-guard worker (plus a 1500 ms fallback timer thread only when WinEvent hook installation fails), and the async debug log writer. Screen-reader process checks and Sticky/Filter queries run only on the typing-guard worker.
- The keyboard hook callback classifies through `KeyPeck.Core.ShortcutStateMachine` using a layout-resolved `Keymap` and the cached `ContextDecision`; it only reads cached snapshots/keymap/settings toggles and never does file I/O, `SendInput`, UIA, process lookup, or unbounded locking. Pending-`g` timing runs on the hook thread's message loop; replay is queued off-hook.
- Typing guard publishes an immutable snapshot including `ContextInput` and a worker-built `Keymap` for the foreground/hosted layout; WinEvents wake the worker. Context policy (`ContextPolicy.Evaluate`) is pure and evaluated from that snapshot on the hook path without logging.
- `WindowsKeyboardLayout` caches per-HKL `IKeyboardLayout` adapters (max 64, cleared on overflow) using `VkKeyScanExW` and a per-HKL `MapVirtualKeyExW` character table; failures fall back to Core `UsKeyboardLayout.Instance`. Character match is first; non-Latin layouts fall back to US physical positions for triggers/grid/labels/label modifiers. `AltGr` is distinct from `Alt`.

### Key files

| Path | Job |
|---|---|
| `src/KeyPeck/Program.cs` | Single-instance mutex and startup. |
| `src/KeyPeck/App.cs` | Hidden window, message loop, tray, settings snapshots, tray `Skip this app` handler, `ContextBlocked` notice mapping and consecutive-repeat suppression, help, lifecycle hook recovery, shutdown. |
| `src/KeyPeck/KeyboardHook.cs` | Low-level keyboard hook thread: `ShortcutStateMachine` adapter with keymap/context/toggle callbacks, pending `g` timer, suppressed keyups, replay enqueue, `ContextBlocked` event, lifecycle reinstall. |
| `src/KeyPeck/KeyReplayWorker.cs` | Off-hook synthetic key replay worker using `KeyReplayQueue`. |
| `src/KeyPeck/MouseHook.cs` | Dedicated message-loop thread; cancels on mouse buttons and vertical/horizontal wheel; dispose race fixed. |
| `src/KeyPeck/DebugLog.cs` | Queued debug log: bounded 4096-line queue, background writer, timed shutdown flush (`KEYPECK_DEBUG=1`; `DebugLog` JSON setting not wired yet). |
| `src/KeyPeck/TypingGuard.cs` | WinEvent-driven foreground/focus snapshot worker, UWP hosted PID, context detection (terminal, remote/VM, IME, Sticky/Filter, fullscreen cover, screen reader, per-app mode), `ContextInput` + `Keymap` snapshot, `GetContextDecision`/fresh `Keymap`, Escape focus release, fallback timer. |
| `src/KeyPeck/WindowsKeyboardLayout.cs` | Cached per-HKL `IKeyboardLayout` adapter (`VkKeyScanExW`/`MapVirtualKeyExW`); lowercase letters, rejects AltGr/Ctrl/Alt shift states, fail-open US fallback. |
| `src/KeyPeck/ScreenReaderDetector.cs` | Worker-only screen-reader process check, 5 s cache, disposes handles. |
| `src/KeyPeck/ProcessResolver.cs` | Resolves UWP `ApplicationFrameWindow` hosted PID/CoreWindow and compares token integrity levels. |
| `src/KeyPeck/ProcessNames.cs` | PID cache keyed with process start time and 30 s fallback TTL. |
| `src/KeyPeck/UiaScanner.cs` | Raw COM UIA scan, timeouts/quarantine, own-window occlusion, Explorer `UIProperty` cell filtering, secondary taskbar bucketing, Chromium empty-tree retry. |
| `src/KeyPeck/Native/Uia.cs` | UIA COM vtable calls, `FindFirst`, `SetFocus`, pattern calls, `IUIAutomation2` timeouts. |
| `src/KeyPeck/UiaEditor.cs` | Shared editable-document check. |
| `src/KeyPeck/DesktopIconScanner.cs` | Desktop icon targets from the Explorer list view. |
| `src/KeyPeck/ActionExecutor.cs` | Clicks, Explorer double-click, modifier wait/abort, scroll thread, `gi`, pattern validation. |
| `src/KeyPeck/HintController.cs` | Generation-gated scan/hints/grid/nudge session, overlay failure cancel, foreground/wheel cancel; per-session keymap for grid key, labels, and nudge keys. |
| `src/KeyPeck/LayeredOverlay.cs` | Layered popup with persistent DIB surface, cached GDI+ objects, checked render/upload. |
| `src/KeyPeck/OverlayManager.cs` | Badge placement, visible-only bounds, overlay lifetimes, failure propagation. |
| `src/KeyPeck/TrayIcon.cs` | Native tray icon, popup menu (Pause, Skip browsers, Skip this app, Settings, Help, Quit), info/warning balloons with failure logging. |
| `src/KeyPeck/SettingsWindow.cs` | Native settings window, save-before-registry, validation; snapshots/clones settings and preserves fields it doesn't edit (Profile, PerAppModes, CustomTriggers, toggles, Phase 1B fields). |
| `src/KeyPeck/StartupRegistration.cs` | Run key read/write, current-exe check, surfaced errors. |
| `src/KeyPeck/Native/NativeMethods.cs`, `NativeUi.cs` | Win32 imports, WinEvent hooks, `PeekMessageW`, `VkKeyScanExW`/`MapVirtualKeyExW`, padded `STICKYKEYS`/`FILTERKEYS`. |
| `src/KeyPeck.Core/AppSettings.cs` | Profiles (`Safe`/`Full`), `PerAppModes` (`Full`/`HintsOnly`/`Skip`), `CustomTriggers` (`Chord`/`Guarded`), action toggles, browser list/forks, normalization; `Profile` defaults `Full`. |
| `src/KeyPeck.Core/SettingsStore.cs` | Missing-file `Safe` defaults (no file created), corrupt JSON backup + `Full` defaults, normalization, flushed temp-file save/replace, source-generated JSON. |
| `src/KeyPeck.Core/KeyChord.cs` | Chord parser/formatter and named-key table. |
| `src/KeyPeck.Core/KeyResolver.cs` | Layout-aware character/label resolution, US fallback, `UsKeyboardLayout`. |
| `src/KeyPeck.Core/Keymap.cs` | Precomputed triggers, global actions, focus start/end, grid key, labels, nudge keys. |
| `src/KeyPeck.Core/ContextPolicy.cs` | Pure precedence: pause > per-app Skip > hard auto-pause > per-app mode > soft pass-through > profile. |
| `src/KeyPeck.Core/ContextDetectors.cs` | Fixed terminal/remote-VM/screen-reader process and window-class lists. |
| `src/KeyPeck.Core/ShortcutStateMachine.cs` | Keymap/context/toggle-aware shortcut, modifier, pending-`g`, overlay routing decisions. |
| `src/KeyPeck.Core/OverlayCapturePolicy.cs` | Overlay key capture/cancel rules; keymap-aware labels, exact grid key, nudge keys. |
| `src/KeyPeck.Core/HintSessionState.cs` | Scan/hints/grid/nudge generation state. |
| `src/KeyPeck.Core/TypingGuardPolicy.cs` | Pass-through policy, legacy edit classes, snapshot freshness. |
| `src/KeyPeck.Core/FocusBlurPolicy.cs` | Target type order for Escape blur. |
| `src/KeyPeck.Core/TargetPolicy.cs` | Explorer property-cell predicate and taskbar/window ordering. |
| `src/KeyPeck.Core/StartupPolicy.cs` | Startup command matching and update decision. |
| `src/KeyPeck.Core/ModifierTracker.cs`, `InputFocusPicker.cs`, `WindowQuarantine.cs`, `ProcessNameCachePolicy.cs`, `KeyReplayQueue.cs`, `BoundedLogQueue.cs`, `LifecyclePolicy.cs` | Pure helpers extracted for tests. |
| `src/KeyPeck.Core/` (rest) | Labels, grid layout, badge placement, `PixelRect`. |
| `tests/KeyPeck.Core.Tests/` | xUnit tests for Core (721 total). |

## Behaviour that is easy to break

- **Settings migration/defaults:** missing `settings.json` (or directory) loads `Safe` and does not create a file; existing JSON without `Profile` loads `Full` (property default); corrupt JSON backs up `.corrupt` and loads default `Full`; App catches I/O/access/lock load errors and runs read-only with `Safe` defaults, refusing saves. `HasEnabledTrigger` is not serialized. A valid custom trigger satisfies `HasEnabledTrigger`, so both built-ins can be off; if no trigger (built-in or custom) is enabled on load/save, `UseShiftF` is forced true. Settings window saves clone the snapshot and preserve `Profile`, `PerAppModes`, `CustomTriggers` (order + guarded), all four action toggles, `SubgridInNudge`, `BadgeScale`, `AutoPauseForScreenReader`, `OnlyForeground`, and `DebugLog`. `SubgridInNudge`, `BadgeScale`, `OnlyForeground`, and `DebugLog` are parsed/normalized/preserved but not wired to behavior yet (Phase 1B); `AutoPauseForScreenReader` is wired. Settings UI still exposes only the old fields.
- **Profiles and toggles:** `Safe` = `PassPlainKeys` (triggers, hints/grid/nudge, pause; global Vim keys pass through). `Full` = `AllowAll` (global actions enabled subject to `EnableScrollKeys`, `EnableCenterScrollKeys`, `EnableNavigationKeys`, `EnableFocusInput`, all default true; `Pause` always on). Per-app `Full` overrides `Safe`/soft pass-through, but raw action toggles still apply. Built-in triggers: `Shift+F` (`Guarded=true`), `Alt+;` (`Guarded=false`); custom triggers default unguarded unless JSON sets `Guarded: true`. Built-ins checked before custom; first matching custom wins; malformed chords are ignored when building the keymap (but still count as non-empty in `HasEnabledTrigger`), and duplicate custom chords are normalized case-insensitively.
- **Layout resolution:** `KeyResolver` matches characters under the active layout first and adds required Shift to the chord (German `;` needs Shift; AZERTY swaps letters). If the active layout produces no Latin letters, single-character chords including punctuation prefer the US fallback layout then active; labels fall back to US physical `A`–`Z` positions. Latin layouts try active then fallback. `AltGr` never matches a chord. `Keymap` precomputes triggers/actions/focus/grid/labels/nudge; `HintController` builds a session keymap from the foreground window layout; `KeyboardHook` uses the typed-guard snapshot keymap when fresh, else a settings/US fallback. Overlay grid/labels/nudge use the keymap; extra modifiers on a grid key don't match and pass through while cancelling. No hardcoded `VK_OEM_1` in policy/session path.
- **Context precedence:** highest first:
  1. Global pause: all keys pass; pause hotkey works.
  2. Per-app `Skip`: suppresses every trigger including explicit/custom with `ContextBlocked(PerAppSkip)` and excludes window scans. Explicit `PerAppModes` wins over `ExtraSkippedProcesses` and `SkipBrowsers`.
  3. Hard auto-pause: Elevated above KeyPeck's IL, then Fullscreen cover, then ScreenReader if `AutoPauseForScreenReader` is on. `AutoPaused` passes keys through with `ContextBlocked` and triggers do not fire; pause hotkey still suppresses/fires. Beats per-app `Full`.
  4. Per-app mode: `HintsOnly` then `Full`; `Full` overrides soft pass-through and `Safe`.
  5. Soft pass-through: terminal, remote/VM, IME active, Sticky/Filter Keys. Passes global keys and lets explicit triggers work (guarded triggers still consult the guard).
  6. Profile: `Safe` then `Full` default.
  - **Detection and fallback:** Stale/mismatched `GetContextDecision` requests refresh and falls back `PassPlainKeys/None` with `AllowExplicitTrigger=true`. Fullscreen cover = window rect contains monitor bounds, excluding minimized/zero and shell classes (`Progman`, `WorkerW`, `Shell_TrayWnd`, `Shell_SecondaryTrayWnd`); maximized windows on taskbar-less/auto-hide monitors can misclassify. `ContextDetectors` lists are fixed (terminal processes/classes, remote/VM processes, screen readers); `ScreenReaderDetector` caches 5 s on the worker; `STICKYKEYS` probe adapts cbSize 8→28 with 64-byte padding, `FILTERKEYS` cbSize 24. `KeyboardHook.ContextBlocked` posts to App, which maps PerAppSkip/Elevated/Fullscreen/ScreenReader to tray warnings and suppresses only consecutive repeats of the same reason within 2000 ms; a different reason notifies immediately and resets the timer.
- **Tray Skip this app:** `TrayIcon` captures foreground HWND before `SetForegroundWindow(_owner)`/`TrackPopupMenuEx`; `App.OnSkipCurrentApp` ignores zero/own frame/own resolved app/unknown names, resolves UWP hosted PID, writes `PerAppModes[process]=Skip` via cloned snapshot, refreshes guard, shows info balloon; pause is untouched. Tray menu item order/callback values preserved for existing items. Real popup click was live-verified in Task 6.
- **Typing guard:** passes through in skipped processes, on edit/combo/data-item focus, on editable UIA `Document` (ValuePattern not read-only), on legacy edit classes (`Edit`, `RichEdit*`, `RichEditD2DPT`, `_WwG`, `Scintilla`, `TEdit`, `TMemo`, `TRichEdit`), when an IME layout is active on the foreground or hosted UWP thread, and when the foreground process is elevated above KeyPeck. UWP `ApplicationFrameWindow` maps to the hosted app PID via its `Windows.UI.Core.CoreWindow` child for skip/process/focus/blur checks.
  - **Worker:** `EVENT_OBJECT_FOCUS` and `EVENT_SYSTEM_FOREGROUND` WinEvents wake the worker. One startup probe runs; no periodic UIA probe while both hooks work. A real 1500 ms fallback timer thread runs only if either WinEvent hook fails to install, and raises the foreground-change reset when the foreground changes.
  - **Freshness:** Stale, dirty, or mismatched snapshots pass through and request an off-thread refresh. Skipped-process snapshots return immediately but carry context/keymap. The hook path rechecks both foreground and hosted-thread HKLs.
  - **Bounds and limits:** A worker busy for 2 s is abandoned; at most two live abandoned workers are kept, and a replacement is created when one exits. Process name cache matches process start time when both sides have it, otherwise falls back to 30 s TTL. `Alt+J`/`Alt+K` use a matching-foreground snapshot that is version-current or up to 1500 ms old. IME detection uses `ImmGetIMEFileNameW` per layout (conservative; CJK layouts not live-tested). `GetContextDecision` and `Keymap` getters read cached snapshot; no debug logging or I/O on hook path.
- **Global shortcuts:** pause (`Ctrl+Alt+F12`, keymap-matched) works in every state/profile/context and clears pending `g`. Global actions require keymap match, raw toggle, `AllowAll`; otherwise pass through without guard callbacks. `j`/`k`, `Shift+H/L`, `gi` use guard callbacks; `Alt+J/K` use unconditional/should-skip callback.
- **Pending `g`:** `g` suppresses pending only when focus input is enabled and `AllowAll`; `i`/ordinary-key/timeout/modified-`g`/pause/foreground rules and latch behavior preserved (see Core tests). Remapped focus-start keys use keymap start/end matching; custom triggers on the focus-start key with modifiers fire before replay. Repeated suppressed key doesn't flush. Keyups matching swallowed keydowns swallow once.
- **Escape blur:** the app receives `Esc` first. After 20 ms, if the same edit still has focus and foreground did not change, the worker uses bounded `FindFirst` per type in `FocusBlurPolicy.TargetTypeOrder` to focus a neutral control. Skipped processes, list/data items, IME-active/elevated foregrounds, and abandoned workers are not blurred.
- **Explorer and taskbar:** `ListItem`/`DataItem` in `CabinetWClass`/`ExploreWClass` double-click to open. Explorer scans include class names and skip child `Edit` cells with class `UIProperty`, so each row gets one badge. `Alt`+label single-clicks/selects. Taskbar targets (`Shell_TrayWnd` and `Shell_SecondaryTrayWnd`) are grouped after regular targets and desktop icons; own-process windows occlude but never become targets.
- **Clicks:** every click waits for Shift/Ctrl/Alt/Win release (800 ms) and aborts if still held; `gi` and nudge clicks share the same wait. Hint clicks recheck point-in-bounds and `WindowFromPoint` root; pattern actions revalidate live type/name/bounds via `ElementFromPoint` and abort on mismatch. `gi` rechecks foreground before and after its 2500 ms bounded scan (cap 3 UI-action workers) and hit-tests the chosen point before clicking.
- **Scroll:** notches run on a dedicated scroll thread. Cursor parks at window center once, stays while keys repeat, and restores 250 ms after the last notch.
- **Overlay:** persistent DIB surface and cached fonts/pen/format; prefix re-renders only redraw visible badges; grid reuses the same surface. Any `ShowHints`/`ShowGrid` false result or exception cancels the session. Scan results are generation-gated and foreground-checked before showing. Render/upload checks `UpdateLayeredWindow` and `SetWindowPos`. `OverlayCapturePolicy` routes with keymap when provided; legacy fallback remains for null keymap.
- **Mouse hook:** dedicated thread so mouse input never waits on UI-thread work. Mouse buttons and vertical/horizontal wheel cancel hints and still reach the app. Dispose waits for the hook thread and avoids disposing events while it may still signal.
- **Skips:** default browser list is `chrome`, `msedge`, `firefox`, `brave`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `floorp`, `librewolf`, `waterfox`, `thorium` (toggle `SkipBrowsers` covers all). Skipped process windows are excluded from scanning for every trigger. Phase 1A changes Phase 0 semantics: every trigger, including explicit `Alt+;` and custom triggers, is blocked in a skipped app with a brief notice; `Alt+;` no longer opens hints from a skipped app. `PerAppModes` explicit entry overrides skip lists.
- **Settings:** save writes a temp file, flushes it to disk, then replaces; `HasEnabledTrigger` is not serialized. Only corrupt JSON creates a `.corrupt` copy and defaults (`Full`); missing file/directory returns `Safe`; I/O/lock/access errors surface as a startup warning and keep the session read-only with `Safe` defaults; Saves are refused so the valid file is not overwritten. Saves happen before registry update, unchecking Save deletes any KeyPeck Run value including a stale path, and registry failures leave Settings open with an error. Settings Window validation uses `HasEnabledTrigger`. `ApplySettings` replaces snapshot, rebuilds fallback keymap, refreshes guard.
- **Hooks and lifecycle:** unlock, automatic resume, and display change reinstall the hook, reset input state, and refresh the typing snapshot. Failed install raises one tray warning per failure state. Modifier state comes from hook events; off-callback `GetAsyncKeyState` resync runs only on the hook thread message loop after resets.
- **Scanning:** UIA setup failures abort to grid; the foreground window and the window whose provider call was in flight when a scan times out are quarantined 120000 ms; at most 3 concurrent scans; Chromium/Electron/WebView2 empty-tree retry once after 150 ms; fully covered windows skipped except the foreground window, which is always scanned; own windows occlude only.
- **Debug logging:** `KEYPECK_DEBUG=1` uses a bounded 4096-line drop-oldest queue and background writer in batches up to 64 lines; callers do no file I/O; shutdown flushes up to 2 s. The writer keeps the file open with `FileShare.ReadWrite | FileShare.Delete`. The `DebugLog` settings field is stored but not wired yet.

## Build, test, release

```powershell
dotnet test KeyPeck.sln --nologo
dotnet build KeyPeck.sln -c Release --nologo
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist
```

- Requires the .NET 10 SDK (`net10.0-windows`). On this machine the SDK is user-local at `%LOCALAPPDATA%\Microsoft\dotnet`; set `DOTNET_ROOT` and prepend it to `PATH` (or call that `dotnet.exe` directly).
- NativeAOT publish needs MSVC Build Tools with the C++ workload and the Windows SDK. CI (`windows-latest`) runs tests, publishes, and uploads the `keypeck-win-x64` artifact.
- This machine lacks the native toolchain; `dotnet publish` fails with `Platform linker not found` (recorded in Phase 0; not re-attempted in Phase 1A). Do not overwrite `dist\KeyPeck.exe` or ship a local build for Phase 1A without building on CI/with the toolchain and running the NativeAOT live check.
- Normal builds and tests don't need the native toolchain. Users need neither it nor the .NET runtime.
- Release flow used for v0.5.3: push to `main`, wait for CI, download the artifact, verify it with live tests, copy to `dist\KeyPeck.exe`, then `gh release create vX.Y.Z 'dist\KeyPeck.exe' --title ... --notes-file ...`.
- The exe is unsigned, so SmartScreen may warn on first run.

## Live testing notes

- A running tray instance of KeyPeck must be stopped before starting a new one; don't kill a user's pre-existing instance without approval. Don't leave a test instance running.
- Settings live at `%LOCALAPPDATA%\KeyPeck\settings.json`. Snapshot whether the file/directory existed before tests, remove test files afterward, and restore a pre-existing file if one was present. `SettingsStore.Load` on a missing temp path does not create a directory/file; prefer temp settings paths for harnesses so the user's file is untouched.
- Set `KEYPECK_DEBUG=1` for `%TEMP%\KeyPeck-debug.log` (target lists, overlay render timings, Execute paths, typing guard context, click aborts). Debug logging is queued to a background writer; read with `FileShare.ReadWrite` (a FileStream) while KeyPeck runs because `File.ReadAllLines` can see an empty/failed read. Measure memory/latency without it. `DebugLog` JSON setting is not wired.
- Live tests need a real foreground window. Verify `GetForegroundWindow()` matches the controlled window before sending keys, and use `AttachThreadInput` + `SetForegroundWindow` to focus it. Do not drive an existing user Notepad window with an unsaved document; harnesses used a controlled raw Win32 child-process window (normal or `CASCADIA_HOSTING_WINDOW_CLASS`) and earlier real UWP Settings/Calculator.
- Because the user's `dist\KeyPeck.exe` may be running with its global hook, load Debug/JIT `KeyPeck.dll` into a temporary console harness via reflection and call the real internal classes (`KeyboardHook.Handle` with synthetic `KBDLLHOOKSTRUCT`, real `TypingGuard`, `App.OnSkipCurrentApp`, `SettingsWindow`), rather than installing a second OS hook or using `SendInput`. Key output must go through a separate child process window so the typing guard/process resolver see another app.
- Temporary harness files live outside the repo under `%TEMP%`; remove them after. Older Phase 0 scripts (`keypeck-task*.ps1`, `keypeck-live-*.txt`, etc.) are outside the repo and may be cleaned up.
- After tests, kill child test processes, remove temp settings/logs, restore the user's foreground window and cursor, and verify the pre-existing KeyPeck process and `dist\KeyPeck.exe` are untouched.
- Use fake data only in screenshots.

## Verification — Phase 1A (Debug/JIT; NativeAOT pending)

- `dotnet test KeyPeck.sln --nologo`: `Passed! - Failed: 0, Passed: 721, Skipped: 0, Total: 721` (.NET 10 SDK 10.0.405; duration varies per run).
- `dotnet build KeyPeck.sln --nologo`: `Build succeeded. 0 Warning(s) 0 Error(s)`.
- `git diff --check` clean. NativeAOT publish was not attempted (toolchain limitation above); `dist\KeyPeck.exe` remains the v0.5.3 .NET 8 artifact (SHA256 above), untouched.
- Task 7 live Debug/JIT smoke (temporary harness removed after; `KeyPeck.dll` loaded via reflection; temp settings; controlled child-process windows; existing PID 13888 untouched): **`SUMMARY checks=58 failures=0`**. Covered:
  - Missing settings file loads `Safe` without creating a file; legacy settings JSON without `Profile` loads `Full`.
  - Safe profile live context `PassPlainKeys/SafeProfile`: `j`/`k`/`Shift+H`/`Shift+L`/`Alt+J`/`Alt+K`/`g`/`i` pass through with 0 events; `Shift+F` and `Alt+;` suppress and trigger; bare `;` in Hints routes overlay grid key `0xBA`; US `Shift+;` passes through and cancels; pause hotkey suppresses and fires.
  - Legacy `Full` context `AllowAll/None`: `j`/`k` scroll events, `Shift+H/L` back/forward, `Alt+J/K` centered scroll, triggers, pause all fire while suppressing.
  - Terminal-class child (`CASCADIA_HOSTING_WINDOW_CLASS`): `PassPlainKeys/Terminal`, `j` passes, explicit `Alt+;` fires; per-app `Full` in Safe overrides to `AllowAll` and `j` scrolls.
  - Real `App.OnSkipCurrentApp`: zero target leaves settings bytes unchanged; child target writes `PerAppModes[child]=Skip` preserving `Profile`, guarded custom trigger, other per-app modes, toggles, `SubgridInNudge`, `BadgeScale`, `AutoPauseForScreenReader`, `OnlyForeground`, `DebugLog`, `SkipBrowsers`, `ExtraSkippedProcesses`; context `AutoPaused/PerAppSkip`; `Shift+F`/`Alt+;` blocked with no trigger and two `ContextBlocked(PerAppSkip)` events; pause still works; `App.ShowContextBlocked` records PerAppSkip and suppresses a consecutive duplicate.
  - Real `SettingsWindow` Show + Save with custom-trigger-only validation preserves all new/Phase 1B fields and closes normally; no Run registry change (no KeyPeck value existed); default `%LOCALAPPDATA%\KeyPeck\settings.json` not created.
  - Cleanup: child processes gone, temp settings/debug files gone, foreground/cursor restored, existing KeyPeck PID 13888 still running.
- Task 6 Debug/JIT harness evidence (details in `.superpowers/sdd/2026-12-23-keypeck-phase1a-conflict-proofing/task-6-report.md`): `SUMMARY checks=145 failures=0` plus fix-pass `SUMMARY checks=32 failures=0`, including an actual tray popup click verifying the captured foreground target, UWP hosted PID resolution, real `TrayIcon` info/warning balloon calls (0 `ShowBalloon failed` lines), `SettingsWindow` preservation, US `WindowsKeyboardLayout` adapter checks, and `HintController` fake-layout label/grid/nudge checks. Task 4 report verified terminal class/process, fullscreen cover, per-app modes, fallback context decisions, Sticky/Filter query returning off, screen-reader detector false.
- Live limitations (honest): non-US/CJK layouts are not installed; the native layout adapter was live-tested only on the active US HKL. German/AZERTY/Russian behavior is covered by Core fake-layout tests and Task 6 `HintController` fake-layout seam tests, not real HKLs. Elevated-above-self, active IME, an actual running screen reader, Sticky/Filter Keys enabled, remote/VM process, and real exclusive fullscreen games were not live-triggered; their policy paths are Core-tested. UWP hosted-vs-frame HKL mismatch for the session keymap is a noted risk. Other limits from Phase 0 (below) remain.

## Verification — Phase 0 (historical, 427 tests at the time; Debug/JIT and Release JIT; NativeAOT pending)

- `dotnet test KeyPeck.sln --nologo`: `Passed! - Failed: 0, Passed: 427, Skipped: 0, Total: 427` (Duration ~120 ms).
- `dotnet build KeyPeck.sln --nologo` and `dotnet build KeyPeck.sln -c Release --nologo`: `Build succeeded. 0 Warning(s) 0 Error(s)`.
- NativeAOT publish attempt (output redirected to `%TEMP%\keypeck-task12-publish` so `dist\KeyPeck.exe` was not touched): exit code 1, `error : Platform linker not found. Ensure you have all the required prerequisites ... Desktop Development for C++ workload in Visual Studio.` `dist\KeyPeck.exe` remains the v0.5.3 .NET 8 artifact. NativeAOT publish, live checks on `dist\KeyPeck.exe`, and .NET 10 NativeAOT measurements are still required on CI or a machine with the C++ toolchain/Windows SDK.
- **Controlled WinForms live smoke** (`keypeck-task12-live.ps1`, Debug/JIT `src\KeyPeck\bin\Debug\net10.0-windows\KeyPeck.exe`, real foreground form, `KEYPECK_DEBUG=1`): `ALL FORM LIVE SCENARIOS PASSED`, `cleanup complete`.
  - `Shift+F` hints scan (76 targets) and label click invoked Alpha button only; `Esc` cancel hints.
  - Typing guard in TextBox: `Shift+F` typed `F` with 0 scans; `Esc` reached app (`blur:Input`, focused `Items`) and logged `TypingGuard escape blur moved=True`.
  - `gi` focused the TextBox (`focus:Input`).
  - `j`/`k` delivered wheel `-120`/`120` to the ListBox; `j` was not seen as a key by the app.
  - `g` then `x` replayed in order: `down G, up G, down X, up X` with `replay queued count=2`; bare `g` timeout replayed after 600 ms.
  - Pause hotkey (`Ctrl+Alt+F12`, same `App.TogglePause` path as tray) cleared pending `g` (no replay, no timeout log), blocked `Shift+F` while paused, and resumed scans. The tray menu item itself was not clicked.
  - Vertical wheel cancelled hints and reached the ListBox; `Ctrl+C` cancelled hints without clicking and reached the app; `Alt+Tab` cancelled hints and changed foreground.
- **UWP Settings live smoke** (`keypeck-task12-settings.ps1`, Debug/JIT): frame pid 3508 resolved to hosted `systemsettings` appPid 8708; probe recorded `kind=Edit ... pass=True editable=True`. Search box typing `j` produced value `j` with 0 scans; `Shift+F` produced `jF` with 0 scans/hints; `Alt+;` opened hints (`Scan complete targets=44`); Escape was handled by Settings (it collapsed search; no KeyPeck blur log).
- **UWP Calculator live smoke** (`keypeck-task12-calc.ps1`, Debug/JIT): frame pid 12492 resolved to hosted `calculatorapp` appPid 15000; `Alt+;` scanned 90 targets and rendered overlay; pause hotkey blocked scans and resume restored them. The first typing-guard probe after scripted frame focus was slow on this machine (appeared only after a key requested a refresh; more than 10 s after focus in the Task 12 runs), so the immediate `Shift+F` in that script passed through once; Task 7 previously verified Calculator `Shift+F`/`Alt+;`/pause on the Task 7 build. Worth rechecking on NativeAOT/manual app switch.
- **Memory without `KEYPECK_DEBUG`** (framework-dependent .NET 10 Release JIT, 1920×1080 at 125%, same machine): idle 27.3 MB WS / 6.9 MB private; hints visible 62.5 / 19.8; grid 63.1 / 20.0; after closing hints 47.9 / 12.3. This is JIT, not NativeAOT, and is recorded as a labeled baseline in `docs/design.md` and README; it does not replace the v0.5.3 NativeAOT table.
- **Earlier Phase 0 task checks** (all Debug/JIT unless noted, reports under `.superpowers/sdd/2026-12-23-keypeck-phase0-correctness/`): Task 4 pending `g`/Alt+Tab/Ctrl+C/held key/pause checks; Task 5 wheel/Alt+Tab/foreground cancel; Task 6 `gi` modifier wait/foreground switch/stale pattern abort; Task 7 UWP Calculator/Settings and fallback-timer/token reflection harness; Task 8 key storm, lifecycle message reinstall, mouse-hook dispose race; Task 9 `IUIAutomation2` timeout probe, hung-window quarantine simulation, Chromium-class retry, Edge foreground scan; Task 10 corrupt JSON, locked read-only settings, moved exe and registry-denial checks; Task 11 own-Settings occlusion and normal scan. None of these were run on NativeAOT.

## Historical verification from v0.5.3 (.NET 8 NativeAOT artifact; not the current .NET 10 build)

- 175/175 xUnit tests passed at v0.5.3. Added coverage for `PixelRect`, `TargetPolicy`, blur target order, 3-char hint matching, negative-origin grid, settings normalization and in-place skip-list mutation, and typing guard edges.
- NativeAOT artifact checks:
  - Notepad: `Shift+F` typed `F`; `Esc` left the editor; `gi` returned focus.
  - Explorer: row targets are `ListItem` only (no `UIProperty` cells); `Alt`+label selected, normal label opened the folder.
  - Edge/Chromium: 0 typing-guard probes during 60 keys; `Esc` moved focus to the neutral area; `Shift+F` opened hints without typing `F`; mouse click cancelled hints; 10 scroll wheel events delivered; cursor restored.
  - Overlay first render 17–25 ms for 70–145 badges at 1080p. JIT measurements: Edge first render 32.6 ms for 57 badges, prefix re-render 3.4 ms for 14 badges; grid first render 17 ms, prefix 7.5 ms.
  - Typing benchmark at 25 ms cadence in Edge: no-KeyPeck baseline p99 25.4 ms / max 25.4 ms; KeyPeck ordinary p99 25.5 ms / max 26.7 ms; KeyPeck `j/k/g` p99 25.4 ms / max 25.4 ms.
  - Idle memory with `KEYPECK_DEBUG=1`: 16.7 MB WS / 5.1 MB private after 5 s. README/design tables list the clean v0.5.3 measurements separately.

## Known limits and open risks

- NativeAOT .NET 10 publish/live verification and measurements pending; local `dist\KeyPeck.exe` is still v0.5.3/.NET 8. No MSVC/Windows SDK locally.
- Real non-US/CJK layouts (German, AZERTY, Russian) and real CJK IME are untested live; `WindowsKeyboardLayout` was exercised only on the active US HKL, while Core fake layouts cover German/AZERTY/Russian; Task 6 exercised `HintController` through fake keymap/layout seams. UWP hosted-vs-frame HKL mismatch for session keymaps is possible.
- Context detection is heuristic: short fixed terminal/remote/screen-reader lists; screen-reader process scan cached 5 s; IME detection layout-file based; Sticky/Filter query uses padded adaptive struct sizes (`STICKYKEYS` 64-byte padding, probes cbSize 8 then 28; `FILTERKEYS` cbSize 24); fullscreen cover rectangle can misclassify maximized windows on taskbar-less/auto-hide monitors. Real elevated/IME/screen-reader/Sticky-Filter/remote-VM states and fullscreen games were not live-triggered.
- Phase 1B UI is not implemented: Settings window still exposes only triggers, Skip browsers, extra skipped apps, Start with Windows. Profile, per-action toggles, custom triggers, per-app modes, `AutoPauseForScreenReader`, and Phase 1B fields are JSON-only; tray Skip this app has no undo. `SubgridInNudge`, `BadgeScale`, `OnlyForeground`, and the `DebugLog` setting are parsed/normalized/preserved but not wired to behavior until Phase 1B.
- Mixed-DPI multi-monitor setups are untested (single 1920×1080 at 125% only). Secondary taskbar ordering is unit-tested only.
- Real Notepad/Explorer/Edge and real third-party hung UIA providers were not re-run in Phase 1A; controlled child windows, UWP Settings/Calculator (Phase 0), and suspended-window simulations were used. Overlay failure and UIA setup-failure paths are verified by code review/unit tests, not live fault injection.
- Word and other Electron apps beyond Edge/Chromium were not tested live. Background Explorer was tested in one window layout.
- Click actions abort if a modifier is held longer than 800 ms.
- Typing guard is a heuristic; spreadsheet cells, terminals, and custom editors can still misfire. UWP Settings/Calculator passed live checks, but scripted UWP Calculator focus sometimes took many seconds before the first typing-guard probe; verify manual app switching on NativeAOT. Escape focus release only works when the app exposes another focusable control and keeps Win32 focus in the same edit.
- `KEYPECK_DEBUG=1` is async/queued and drops oldest lines when the 4096-line queue is full; not suitable for measuring memory or latency.
- Elevated windows, UAC prompts, lock screen, and secure desktop are unreachable. Exclusive fullscreen games block the overlay. UIA coverage varies by app; grid mode is the fallback.
- `ProcessNames` opens a process handle per lookup to compare start time (`OpenProcess` + `GetProcessTimes` on cache hits); it runs on scan/typing-guard worker paths, not the hook callback. Revisit if profiling shows latency.
- Settings load failures make the session read-only until restart. The validation text is a single-line 20 px static and can clip long registry errors. Malformed custom trigger chords are ignored when the keymap is built, yet any non-empty chord still satisfies `HasEnabledTrigger`; disabling both built-ins with only a malformed custom chord leaves no working trigger, so keep a built-in enabled while testing a custom chord (tighten validation in Phase 1B/2 if needed).
- The v0.5.3 measurement table predates .NET 10; .NET 10 NativeAOT re-measurement (size and memory) is pending CI/Windows build tools.

## Next steps

1. Build/publish .NET 10 NativeAOT on CI or a machine with MSVC C++ workload + Windows SDK; run the live matrix on `dist\KeyPeck.exe` (Notepad, Explorer, Edge typing guard/no probes, UWP Settings/Calculator, pending `g`/pause, real German/AZERTY/Russian layouts, CJK IME, elevated/IME/Sticky-Filter/screen-reader/remote-VM states, fullscreen games, mixed DPI if available) and re-measure memory/size without `KEYPECK_DEBUG`; replace the historical v0.5.3 tables once measured.
2. Phase 1B: Settings UI (profile selector, per-action toggles, custom trigger display/editing, per-app mode picker with running-process list and manual entry, undo skip, reset/About), grid 3×3 `SubgridInNudge` overlay + HUD + monitor cycling, high-contrast colors + `BadgeScale`, `OnlyForeground` scanner, `DebugLog` setting wiring, onboarding/feedback polish (first-run balloon, paused icon/tooltip, scan status), remaining settings-window DPI/accessibility work.
3. Phase 2: versioning/`--version`, CI release workflow + checksums/attestation/signing wiring, WinGet/Scoop manifests, `SECURITY.md`/privacy/CONTRIBUTING/CHANGELOG/issue template, README refresh/demo GIF; review `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md`.
4. Phase 3: repo-hosted live script suite, performance/memory baseline/budgets, soak/matrix pass, final docs/release-candidate checks.
5. If changing behaviour, update `README.md` and `docs/design.md` alongside code, add Core tests where logic is pure, and run a live check on the NativeAOT exe. Ask for explicit approval before push/release.
