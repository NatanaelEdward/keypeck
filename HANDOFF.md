# KeyPeck handoff

Notes for the next agent picking up this repo.

## What it is

KeyPeck is a Windows tray app that puts Vimium-style hint labels on clickable controls across the desktop. `Shift+F` shows hints, typing a label clicks the target, and `;` switches to a grid for apps that expose little to Windows accessibility.

- Repo: https://github.com/NatanaelEdward/keypeck (release branch `main`; Phase 0 work on `keypeck-phase0`, base `ab50f96`, code tip `631ea8d`)
- Latest commit on `keypeck-phase0`: final Phase 0 fix wave (run `git log -1` for the hash; Task 12 docs pass was `1634899`)
- Latest release: https://github.com/NatanaelEdward/keypeck/releases/tag/v0.5.3 (commit `5b543b2`)
- Local exe: `dist\KeyPeck.exe` is the v0.5.3 artifact (pre-Phase 0, .NET 8 NativeAOT): 3,553,792 bytes, SHA256 `62B78D017E167D0FB2BE863608DC3152CC05AF21C5E0719D1E287E7B58EAF3AC`. It has not been rebuilt for .NET 10 locally because this machine lacks MSVC C++ build tools and the Windows SDK. Do not treat it as the current .NET 10 build.
- Working tree is clean at handoff.

## Working agreements

- Tell the user what changed first. Local commits were approved for Phase 0 ("do local git"); pushing or releasing still needs explicit user approval.
- Keep everything local in the repo. The repo is public.
- Release notes, README edits, and replies should read plainly. Avoid stock AI phrasing.
- Screenshots must contain no personal or sensitive data. Use fake demo windows.
- Preserve existing behaviour: `Shift+F`, `Alt+;`, hint labels, `;` grid, nudge, pause `Ctrl+Alt+F12`, skip list and default browser skips, desktop icons, native tray and settings, `j`/`k` scroll, `gi` focus input, `H`/`L` back/forward, right-click (`Shift`+label or `R`/`Shift+Enter`/`Shift+Space`), `Alt`+label single-click, `Alt+J`/`Alt+K` centered scroll while typing, Escape focus release, and Explorer double-click.
- New shortcuts must respect the typing guard, skip list, pause state, and avoid conflicting with overlay modes.
- When a bug report is app-specific, ask which app and view before guessing.

## Architecture

- .NET 10 WinExe targeting `net10.0-windows`, published with NativeAOT for `win-x64`. No WPF, WinForms, or WindowsDesktop reference. Users need no .NET runtime.
- Only NuGet package: `System.Drawing.Common` 10.0.0 (GDI+ overlay drawing).
- UI Automation uses hand-written COM vtable calls in `src/KeyPeck/Native/Uia.cs`; `Interop.UIAutomationClient` is intentionally absent because NativeAOT has no built-in COM support. `IUIAutomation2` sets a 1000 ms connection timeout and 2000 ms transaction timeout, with fallback to `CUIAutomation`.
- Settings JSON uses a source-generated `JsonSerializerContext`. Computed `HasEnabledTrigger` is `[JsonIgnore]`.
- One STA UI thread owns the hidden message window, `UiDispatcher`, tray icon, overlay windows, and settings window.
- Separate threads: keyboard hook, mouse hook (own message loop), scroll, key replay worker (fixed 256-entry ring), UIA scans, UI action workers, typing-guard worker (plus a 1500 ms fallback timer thread only when WinEvent hook installation fails), and the async debug log writer.
- The keyboard hook callback only classifies/post-dispatches through `KeyPeck.Core.ShortcutStateMachine`; it never does file I/O, `SendInput`, UIA, process lookup, or unbounded locking. Pending-`g` timing runs on the hook thread's message loop; replay is queued off-hook.
- Typing guard keeps a warm background worker and publishes an immutable snapshot. The keyboard hook only reads the snapshot; WinEvents wake the worker.

### Key files

| Path | Job |
|---|---|
| `src/KeyPeck/Program.cs` | Single-instance mutex and startup. |
| `src/KeyPeck/App.cs` | Hidden window, message loop, tray, settings, help, lifecycle hook recovery, shutdown. |
| `src/KeyPeck/KeyboardHook.cs` | Low-level keyboard hook thread: `ShortcutStateMachine` adapter, pending `g` timer, suppressed keyups, replay enqueue, lifecycle reinstall. |
| `src/KeyPeck/KeyReplayWorker.cs` | Off-hook synthetic key replay worker using `KeyReplayQueue`. |
| `src/KeyPeck/MouseHook.cs` | Dedicated message-loop thread; cancels on mouse buttons and vertical/horizontal wheel; dispose race fixed. |
| `src/KeyPeck/DebugLog.cs` | Queued debug log: bounded 4096-line queue, background writer, timed shutdown flush. |
| `src/KeyPeck/TypingGuard.cs` | WinEvent-driven foreground/focus snapshot worker, UWP hosted PID, IME/elevation checks, Escape focus release, fallback timer. |
| `src/KeyPeck/ProcessResolver.cs` | Resolves UWP `ApplicationFrameWindow` hosted PID/CoreWindow and compares token integrity. |
| `src/KeyPeck/ProcessNames.cs` | PID cache keyed with process start time and 30 s fallback TTL. |
| `src/KeyPeck/UiaScanner.cs` | Raw COM UIA scan, timeouts/quarantine, own-window occlusion, Explorer `UIProperty` cell filtering, secondary taskbar bucketing, Chromium empty-tree retry. |
| `src/KeyPeck/Native/Uia.cs` | UIA COM vtable calls, `FindFirst`, `SetFocus`, pattern calls, `IUIAutomation2` timeouts. |
| `src/KeyPeck/UiaEditor.cs` | Shared editable-document check. |
| `src/KeyPeck/DesktopIconScanner.cs` | Desktop icon targets from the Explorer list view. |
| `src/KeyPeck/ActionExecutor.cs` | Clicks, Explorer double-click, modifier wait/abort, scroll thread, `gi`, pattern validation. |
| `src/KeyPeck/HintController.cs` | Generation-gated scan/hints/grid/nudge session, overlay failure cancel, foreground/wheel cancel. |
| `src/KeyPeck/LayeredOverlay.cs` | Layered popup with persistent DIB surface, cached GDI+ objects, checked render/upload. |
| `src/KeyPeck/OverlayManager.cs` | Badge placement, visible-only bounds, overlay lifetimes, failure propagation. |
| `src/KeyPeck/SettingsWindow.cs` | Native settings window, save-before-registry, validation errors. |
| `src/KeyPeck/StartupRegistration.cs` | Run key read/write, current-exe check, surfaced errors. |
| `src/KeyPeck/Native/NativeMethods.cs`, `NativeUi.cs` | Win32 imports, WinEvent hooks, `PeekMessageW`. |
| `src/KeyPeck.Core/ShortcutStateMachine.cs` | Shortcut/modifier/pending-`g`/overlay routing decisions. |
| `src/KeyPeck.Core/OverlayCapturePolicy.cs` | Overlay key capture/cancel rules. |
| `src/KeyPeck.Core/HintSessionState.cs` | Scan/hints/grid/nudge generation state. |
| `src/KeyPeck.Core/TypingGuardPolicy.cs` | Pass-through policy and legacy edit classes. |
| `src/KeyPeck.Core/FocusBlurPolicy.cs` | Target type order for Escape blur. |
| `src/KeyPeck.Core/TargetPolicy.cs` | Explorer property-cell predicate and taskbar/window ordering. |
| `src/KeyPeck.Core/SettingsStore.cs`, `StartupPolicy.cs`, `AppSettings.cs` | Settings IO/corruption/read-only rules, startup command matching. |
| `src/KeyPeck.Core/ModifierTracker.cs`, `InputFocusPicker.cs`, `WindowQuarantine.cs`, `ProcessNameCachePolicy.cs`, `KeyReplayQueue.cs`, `BoundedLogQueue.cs`, `LifecyclePolicy.cs` | Pure helpers extracted for tests. |
| `src/KeyPeck.Core/` (rest) | Labels, grid layout, badge placement, `PixelRect`. |
| `tests/KeyPeck.Core.Tests/` | xUnit tests for Core (427 total). |

## Behaviour that is easy to break

- **Typing guard:** passes through in skipped processes, on edit/combo/data-item focus, on editable UIA `Document` (ValuePattern not read-only), on legacy edit classes (`Edit`, `RichEdit*`, `RichEditD2DPT`, `_WwG`, `Scintilla`, `TEdit`, `TMemo`, `TRichEdit`), when an IME layout is active on the foreground or hosted UWP thread, and when the foreground process is elevated above KeyPeck. UWP `ApplicationFrameWindow` maps to the hosted app PID via its `Windows.UI.Core.CoreWindow` child for skip/process/focus/blur checks. `EVENT_OBJECT_FOCUS` and `EVENT_SYSTEM_FOREGROUND` WinEvents wake the worker. One startup probe runs; no periodic UIA probe while both hooks work. A real 1500 ms fallback timer thread runs only if either WinEvent hook fails to install, and raises the foreground-change reset when the foreground changes. Stale, dirty, or mismatched snapshots pass through and request an off-thread refresh. Skipped-process snapshots return immediately. The hook path rechecks both foreground and hosted-thread HKLs. A worker busy for 2 s is abandoned; at most two live abandoned workers are kept, and a replacement is created when one exits. Process name cache matches process start time when both sides have it, otherwise falls back to 30 s TTL. `Alt+J`/`Alt+K` use a matching-foreground snapshot that is version-current or up to 1500 ms old. IME detection uses `ImmGetIMEFileNameW` per layout (conservative; CJK layouts not live-tested).
- **Escape blur:** the app receives `Esc` first. After 20 ms, if the same edit still has focus and foreground did not change, the worker uses bounded `FindFirst` per type in `FocusBlurPolicy.TargetTypeOrder` to focus a neutral control. Skipped processes, list/data items, IME-active/elevated foregrounds, and abandoned workers are not blurred.
- **Explorer and taskbar:** `ListItem`/`DataItem` in `CabinetWClass`/`ExploreWClass` double-click to open. Explorer scans include class names and skip child `Edit` cells with class `UIProperty`, so each row gets one badge. `Alt`+label single-clicks/selects. Taskbar targets (`Shell_TrayWnd` and `Shell_SecondaryTrayWnd`) are grouped after regular targets and desktop icons; own-process windows occlude but never become targets.
- **Clicks:** every click waits for Shift/Ctrl/Alt/Win release (800 ms) and aborts if still held; `gi` and nudge clicks share the same wait. Hint clicks recheck point-in-bounds and `WindowFromPoint` root; pattern actions revalidate live type/name/bounds via `ElementFromPoint` and abort on mismatch. `gi` rechecks foreground before and after its 2500 ms bounded scan (cap 3 UI-action workers) and hit-tests the chosen point before clicking.
- **Scroll:** notches run on a dedicated scroll thread. Cursor parks at window center once, stays while keys repeat, and restores 250 ms after the last notch.
- **Overlay:** persistent DIB surface and cached fonts/pen/format; prefix re-renders only redraw visible badges; grid reuses the same surface. Any `ShowHints`/`ShowGrid` false result or exception cancels the session. Scan results are generation-gated and foreground-checked before showing. Render/upload checks `UpdateLayeredWindow` and `SetWindowPos`.
- **Pending `g`:** a bare `g` is suppressed up to 600 ms if the typing guard blocks. Same-foreground, unpaused `i` runs `gi` when the guard blocks and not skipped/stale; otherwise `g` then `i` replay in order. Another ordinary key flushes by replaying `g` then that key in order; the pause hotkey, an enabled explicit trigger (`Shift+F`, `Alt+;`), or a recognized global shortcut (`j`/`k`, `H`/`L`, `Alt+J`/`Alt+K`) clears pending `g` and runs normally without replaying or re-suppressing the key. Modified `g` drops pending `g`, passes itself, and replays bare `g` only if foreground is unchanged and not paused; otherwise it drops the replay. Timeout replays `g` only if foreground unchanged, not paused, and guard still blocks; otherwise drops. Pause clears pending `g`; foreground change resets input state.
- **Mouse hook:** dedicated thread so mouse input never waits on UI-thread work. Mouse buttons and vertical/horizontal wheel cancel hints and still reach the app. Dispose waits for the hook thread and avoids disposing events while it may still signal.
- **Settings:** save writes a temp file, flushes it to disk, then replaces atomically; `HasEnabledTrigger` is not serialized. Only corrupt JSON creates a `.corrupt` copy and defaults. I/O/lock/access errors surface as a startup warning and keep the session read-only with defaults; Saves are refused so the valid file is not overwritten. A file with both triggers disabled is normalized. Startup checkbox checks the Run value points at the current exe; settings save happens before registry update, unchecking Save deletes any KeyPeck Run value including a stale path, and registry failures leave Settings open with an error.
- **Hooks and lifecycle:** unlock, automatic resume, and display change reinstall the hook, reset input state, and refresh the typing snapshot. Failed install raises one tray warning per failure state. Modifier state comes from hook events; off-callback `GetAsyncKeyState` resync runs only on the hook thread message loop after resets.
- **Scanning:** UIA setup failures abort to grid; the foreground window and the window whose provider call was in flight when a scan times out are quarantined 120000 ms; at most 3 concurrent scans; Chromium/Electron/WebView2 empty-tree retry once after 150 ms; fully covered windows skipped except the foreground window, which is always scanned; own windows occlude only.
- **Skips:** browsers are skipped by default. Skipped process windows are excluded from scanning for every trigger, including `Alt+;`. `Alt+;` ignores the typing guard and still opens hints from a skipped app, but its windows get no labels; other guarded shortcuts pass through there. (Phase 1 spec changes Skip to block explicit triggers too; not implemented in Phase 0.)
- **Debug logging:** `KEYPECK_DEBUG=1` uses a bounded 4096-line drop-oldest queue and background writer in batches up to 64 lines; callers do no file I/O; shutdown flushes up to 2 s. The writer keeps the file open with `FileShare.ReadWrite | FileShare.Delete`.

## Build, test, release

```powershell
dotnet test KeyPeck.sln --nologo
dotnet build KeyPeck.sln -c Release --nologo
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist
```

- Requires the .NET 10 SDK (`net10.0-windows`). On this machine the SDK is user-local at `%LOCALAPPDATA%\Microsoft\dotnet`; set `DOTNET_ROOT` and prepend it to `PATH` (or call that `dotnet.exe` directly).
- NativeAOT publish needs MSVC Build Tools with the C++ workload and the Windows SDK. CI (`windows-latest`) runs tests, publishes, and uploads the `keypeck-win-x64` artifact.
- This machine lacks the native toolchain; `dotnet publish` fails with `Platform linker not found`. Do not ship a local `dist\KeyPeck.exe` for Phase 0 without building on CI/with the toolchain and running the NativeAOT live check.
- Normal builds and tests don't need the native toolchain. Users need neither it nor the .NET runtime.
- Release flow used for v0.5.3: push to `main`, wait for CI, download the artifact, verify it with live tests, copy to `dist\KeyPeck.exe`, then `gh release create vX.Y.Z 'dist\KeyPeck.exe' --title ... --notes-file ...`.
- The exe is unsigned, so SmartScreen may warn on first run.

## Live testing notes

- A running tray instance of KeyPeck must be stopped before starting a new one. Don't leave a test instance running.
- Settings live at `%LOCALAPPDATA%\KeyPeck\settings.json`. Snapshot whether the file/directory existed before tests, remove test files afterward, and restore a pre-existing file if one was present.
- Set `KEYPECK_DEBUG=1` for `%TEMP%\KeyPeck-debug.log` (target lists, overlay render timings, Execute paths, typing guard, click aborts). Debug logging is queued to a background writer; measure memory and latency without it. Because the writer keeps the file open, PowerShell test scripts must read it with `FileShare.ReadWrite` (a FileStream); `File.ReadAllLines` can see an empty/failed read while KeyPeck is running.
- Live tests need a real foreground window. Verify `GetForegroundWindow()` matches the controlled window before sending keys, and use `AttachThreadInput` + `SetForegroundWindow` to focus it. Do not drive an existing user Notepad window with an unsaved document; the Task 12 harness used a standalone compiled WinForms stub (`%TEMP%\keypeck-task12-form.exe`) and real UWP Settings/Calculator.
- Temporary Task 12 harness files live in `%TEMP%`: `keypeck-task12-form.cs`/`.exe`, `keypeck-task12-live.ps1`, `keypeck-task12-mem.ps1`, `keypeck-task12-settings.ps1`, `keypeck-task12-calc.ps1`, plus older `keypeck-task*.ps1` scripts. They are outside the repo and may be cleaned up.
- After tests, kill `KeyPeck`, test forms, Calculator/Settings processes, remove temp files, and restore the user's foreground window and cursor.
- Use fake data only in screenshots.

## Verification — Phase 0 (Debug/JIT and Release JIT; NativeAOT pending)

- `dotnet test KeyPeck.sln --nologo`: `Passed! - Failed: 0, Passed: 427, Skipped: 0, Total: 427` (Duration ~120 ms).
- `dotnet build KeyPeck.sln --nologo` and `dotnet build KeyPeck.sln -c Release --nologo`: `Build succeeded. 0 Warning(s) 0 Error(s)`.
- NativeAOT publish attempt (output redirected to `%TEMP%\keypeck-task12-publish` so `dist\KeyPeck.exe` was not touched): exit code 1, `error : Platform linker not found. Ensure you have all the required prerequisites ... Desktop Development for C++ workload in Visual Studio.` `dist\KeyPeck.exe` remains the v0.5.3 .NET 8 artifact (hash above). NativeAOT publish, live checks on `dist\KeyPeck.exe`, and .NET 10 NativeAOT measurements are still required on CI or a machine with the C++ toolchain/Windows SDK.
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

- NativeAOT .NET 10 publish/live verification pending; local `dist\KeyPeck.exe` is still v0.5.3/.NET 8.
- Mixed-DPI multi-monitor setups are untested (single 1920×1080 at 125% only). Secondary taskbar ordering is unit-tested only.
- Real CJK IME layouts are untested; IME detection is layout-file based and conservative. Real Notepad/Explorer/Edge and real third-party hung UIA providers were not re-run in Task 12; controlled WinForms and UWP Settings/Calculator were used, and hung providers were simulated with suspended windows.
- Overlay failure and UIA setup-failure paths are verified by code review/unit tests, not live fault injection.
- Word and other Electron apps beyond Edge/Chromium were not tested live. Background Explorer was tested in one window layout.
- Click actions abort if a modifier is held longer than 800 ms.
- Typing guard is a heuristic; spreadsheet cells, terminals, and custom editors can still misfire. UWP Settings/Calculator passed the Task 7/12 live checks, but scripted UWP Calculator focus sometimes took many seconds before the first typing-guard probe; verify manual app switching on NativeAOT. Escape focus release only works when the app exposes another focusable control and keeps Win32 focus in the same edit.
- `KEYPECK_DEBUG=1` is async/queued and drops oldest lines when the 4096-line queue is full; it is not suitable for measuring memory or latency.
- Elevated windows, UAC prompts, lock screen, and secure desktop are unreachable. Exclusive fullscreen games block the overlay. UIA coverage varies by app; grid mode is the fallback.
- `ProcessNames` opens a process handle per lookup to compare start time (`OpenProcess` + `GetProcessTimes` on cache hits); it runs on scan/typing-guard worker paths, not the hook callback. Revisit if profiling shows latency.
- Settings load failures make the session read-only until restart. The validation text is a single-line 20 px static and can clip long registry errors.
- The v0.5.3 measurement table predates .NET 10; .NET 10 NativeAOT re-measurement (size and memory) is pending CI/Windows build tools.

## Next steps

1. Build/publish .NET 10 NativeAOT on CI or a machine with MSVC C++ workload + Windows SDK, run the live matrix on `dist\KeyPeck.exe` (Notepad, Explorer, Edge typing guard/no probes, UWP Settings/Calculator, pending `g`/pause, CJK IME, mixed DPI if available), and re-measure memory/size without `KEYPECK_DEBUG`; replace the historical v0.5.3 tables once measured.
2. Write the Phase 1 plan from `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md`; only Phase 0 is implemented on `keypeck-phase0`.
3. Follow-up live checks: real CJK IME, mixed-DPI multi-monitor, secondary taskbar, real third-party hung provider, overlay failure handling, and WPF/Electron apps.
4. If changing behaviour, update `README.md` and `docs/design.md` alongside code, add Core tests where logic is pure, and run a live check on the NativeAOT exe. Ask for explicit approval before push/release.
