# KeyPeck handoff

Notes for the next agent picking up this repo.

## What it is

KeyPeck is a Windows tray app that puts Vimium-style hint labels on clickable controls across the desktop. `Shift+F` shows hints, typing a label clicks the target, and `;` switches to a grid for apps that expose little to Windows accessibility.

- Repo: https://github.com/NatanaelEdward/keypeck (branch `main`)
- Latest commit: `5b543b2` (v0.5.3)
- Latest release: https://github.com/NatanaelEdward/keypeck/releases/tag/v0.5.3
- Local exe: `dist\KeyPeck.exe` (3,553,792 bytes, SHA256 `62B78D017E167D0FB2BE863608DC3152CC05AF21C5E0719D1E287E7B58EAF3AC`)
- Working tree is clean at handoff.

## Working agreements

- Tell the user what changed first. Commit and push only after explicit approval.
- Keep everything local in the repo. The repo is public.
- Release notes, README edits, and replies should read plainly. Avoid stock AI phrasing.
- Screenshots must contain no personal or sensitive data. Use fake demo windows.
- Preserve existing behaviour: `Shift+F`, `Alt+;`, hint labels, `;` grid, nudge, pause `Ctrl+Alt+F12`, skip list and default browser skips, desktop icons, native tray and settings, `j`/`k` scroll, `gi` focus input, `H`/`L` back/forward, right-click (`Shift`+label or `R`/`Shift+Enter`/`Shift+Space`), `Alt`+label single-click, `Alt+J`/`Alt+K` centered scroll while typing, Escape focus release, and Explorer double-click.
- New shortcuts must respect the typing guard, skip list, pause state, and avoid conflicting with overlay modes.
- When a bug report is app-specific, ask which app and view before guessing.

## Architecture

- .NET 8 WinExe targeting `net8.0-windows`, published with NativeAOT for `win-x64`. No WPF, WinForms, or WindowsDesktop reference. Users need no .NET runtime.
- Only NuGet package: `System.Drawing.Common` (GDI+ overlay drawing).
- UI Automation uses hand-written COM vtable calls in `src/KeyPeck/Native/Uia.cs`; `Interop.UIAutomationClient` is intentionally absent because NativeAOT has no built-in COM support.
- Settings JSON uses a source-generated `JsonSerializerContext`.
- One STA UI thread owns the hidden message window, `UiDispatcher`, tray icon, overlay windows, and settings window.
- Separate threads: keyboard hook, mouse hook (own message loop), scroll notches, UIA scans, click actions, typing-guard worker.
- Typing guard keeps a warm background worker and publishes an immutable snapshot. The keyboard hook only reads the snapshot and never waits on UIA, process lookup, or file I/O.

### Key files

| Path | Job |
|---|---|
| `src/KeyPeck/Program.cs` | Single-instance mutex and startup. |
| `src/KeyPeck/App.cs` | Hidden window, message loop, tray, settings, help, shutdown. |
| `src/KeyPeck/KeyboardHook.cs` | Low-level keyboard hook, triggers, key capture, pending `g`, suppressed keyups. |
| `src/KeyPeck/MouseHook.cs` | Mouse-click cancel on its own message-loop thread. |
| `src/KeyPeck/TypingGuard.cs` | WinEvent-driven foreground/focus snapshot worker, pass-through policy, Escape focus release. |
| `src/KeyPeck/UiaScanner.cs` | Raw COM UIA scan, occlusion checks, Explorer `UIProperty` cell filtering. |
| `src/KeyPeck/Native/Uia.cs` | UIA COM vtable calls, `FindFirst`, `SetFocus`. |
| `src/KeyPeck/DesktopIconScanner.cs` | Desktop icon targets from the Explorer list view. |
| `src/KeyPeck/ActionExecutor.cs` | Clicks, Explorer double-click, modifier wait/abort, scroll thread, `gi`. |
| `src/KeyPeck/HintController.cs` | State machine for scan, hints, grid, nudge, overlay error recovery. |
| `src/KeyPeck/LayeredOverlay.cs` | Layered popup with persistent DIB surface, cached GDI+ objects, `UpdateLayeredWindow`. |
| `src/KeyPeck/OverlayManager.cs` | Badge placement, visible-only bounds, overlay lifetimes. |
| `src/KeyPeck/Native/NativeMethods.cs`, `NativeUi.cs` | Win32 imports, WinEvent hooks, `PeekMessageW`. |
| `src/KeyPeck.Core/TypingGuardPolicy.cs` | Pass-through policy and legacy edit classes. |
| `src/KeyPeck.Core/FocusBlurPolicy.cs` | Target type order for Escape blur. |
| `src/KeyPeck.Core/TargetPolicy.cs` | Explorer property-cell predicate. |
| `src/KeyPeck.Core/` (rest) | Labels, grid layout, badge placement, settings, `PixelRect`. |
| `tests/KeyPeck.Core.Tests/` | xUnit tests for Core (175 total). |

## Behaviour that is easy to break

- **Typing guard:** passes through in skipped processes, on edit/combo/data-item focus, on editable UIA `Document` (ValuePattern not read-only), and on legacy edit classes (`Edit`, `RichEdit*`, `RichEditD2DPT`, `_WwG`, `Scintilla`, `TEdit`, `TMemo`, `TRichEdit`). `EVENT_OBJECT_FOCUS` and `EVENT_SYSTEM_FOREGROUND` WinEvents wake the worker. One startup probe runs; no periodic UIA probe while hooks work. A 1500 ms fallback runs only if hook installation fails. Stale, dirty, or mismatched snapshots pass through and request an off-thread refresh. Skipped-process snapshots return immediately. A worker hung for 2 s is abandoned (cap 2) and replaced. Process name cache TTL is 30 s.
- **Escape blur:** the app receives `Esc` first. After 20 ms, if the same edit still has focus and foreground did not change, the worker uses bounded `FindFirst` per type in `FocusBlurPolicy.TargetTypeOrder` to focus a neutral control. Skipped processes and list/data items are not blurred.
- **Explorer:** `ListItem`/`DataItem` in `CabinetWClass`/`ExploreWClass` double-click to open. Explorer scans include class names and skip child `Edit` cells with class `UIProperty`, so each row gets one badge. `Alt`+label single-clicks/selects.
- **Clicks:** every click waits for Shift/Ctrl/Alt/Win release (800 ms) and aborts if still held. Nudge clicks run off the UI thread with the same wait.
- **Scroll:** notches run on a dedicated scroll thread. Cursor parks at window center once, stays while keys repeat, and restores 250 ms after the last notch.
- **Overlay:** persistent DIB surface and cached fonts/pen/format; prefix re-renders only redraw visible badges; grid reuses the same surface. Render errors cancel the session instead of leaving it active.
- **Pending `g`:** checks typing guard and foreground before `gi`; drops replay on foreground change or pause. Replays after 600 ms if `i` doesn't follow.
- **Mouse hook:** dedicated thread so mouse input never waits on UI-thread work. A mouse click cancels hints and still reaches the app underneath.
- **Settings:** saved atomically via temp file; unreadable JSON gets a `.corrupt` copy; a file with both triggers disabled is normalized. Settings and Skip browsers toggles refresh the typing snapshot.

## Build, test, release

```powershell
dotnet test KeyPeck.sln
dotnet build KeyPeck.sln -c Release
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist
```

- NativeAOT publish needs MSVC Build Tools (C++ workload) and the Windows SDK. CI (`windows-latest`) runs tests, publishes, and uploads the `keypeck-win-x64` artifact.
- Normal builds and tests don't need the native toolchain. Users need neither it nor the .NET runtime.
- Release flow used for v0.5.3: push to `main`, wait for CI, download the artifact, verify it with live tests, copy to `dist\KeyPeck.exe`, then `gh release create vX.Y.Z 'dist\KeyPeck.exe' --title ... --notes-file ...`.
- The exe is unsigned, so SmartScreen may warn on first run.

## Live testing notes

- A running tray instance of KeyPeck must be stopped before starting a new one. Don't leave a test instance running.
- Settings live at `%LOCALAPPDATA%\KeyPeck\settings.json`. Remove the file after tests to return to defaults.
- Set `KEYPECK_DEBUG=1` for `%TEMP%\KeyPeck-debug.log` (target lists, overlay render timings, Execute paths, typing guard, click aborts). Debug logging is synchronous on hook/worker paths, so measure memory and latency without it.
- Live tests need a real foreground window. Test scripts drive windows with `SendInput`, UIA `SetFocus`, and `SetForegroundWindow`/`AttachThreadInput`.
- Temporary smoke scripts from the v0.5.3 work are in `%TEMP%\opencode\smoke2\` (`AotVerify.ps1`, `AotEdgeVerify.ps1`, `EdgeFullTest.ps1`, `ExplorerNotepadTest.ps1`, `PerfBench.ps1`, `GridTest2.ps1`, `SkipTest.ps1`, `edge-test.html`). They are outside the repo and may be cleaned up.
- After tests, kill `KeyPeck`, `msedge`, and `notepad`, remove temp files, and restore the user's foreground window (OpenCode desktop) and cursor.
- Use fake data only in screenshots.

## Verification from v0.5.3

- 175/175 xUnit tests pass. Added coverage for `PixelRect`, `TargetPolicy`, blur target order, 3-char hint matching, negative-origin grid, settings normalization and in-place skip-list mutation, and typing guard edges.
- NativeAOT artifact checks:
  - Notepad: `Shift+F` typed `F`; `Esc` left the editor; `gi` returned focus.
  - Explorer: row targets are `ListItem` only (no `UIProperty` cells); `Alt`+label selected, normal label opened the folder.
  - Edge/Chromium: 0 typing-guard probes during 60 keys; `Esc` moved focus to the neutral area; `Shift+F` opened hints without typing `F`; mouse click cancelled hints; 10 scroll wheel events delivered; cursor restored.
  - Overlay first render 17–25 ms for 70–145 badges at 1080p. JIT measurements: Edge first render 32.6 ms for 57 badges, prefix re-render 3.4 ms for 14 badges; grid first render 17 ms, prefix 7.5 ms.
  - Typing benchmark at 25 ms cadence in Edge: no-KeyPeck baseline p99 25.4 ms / max 25.4 ms; KeyPeck ordinary p99 25.5 ms / max 26.7 ms; KeyPeck `j/k/g` p99 25.4 ms / max 25.4 ms.
  - Idle memory with `KEYPECK_DEBUG=1`: 16.7 MB WS / 5.1 MB private after 5 s. README table still lists 14 MB / 4.2 MB (measured without debug).

## Known limits and open risks

- Mixed-DPI multi-monitor setups are untested (single 1920×1080 at 125% only).
- Word and other Electron apps beyond Edge/Chromium were not tested live.
- Background Explorer was tested in one window layout.
- Click actions abort if a modifier is held longer than 800 ms.
- Typing guard is a heuristic; spreadsheet cells, terminals, and custom editors can still misfire. Escape focus release only works when the app exposes another focusable control and keeps Win32 focus in the same edit.
- `KEYPECK_DEBUG=1` writes synchronously on hook and worker paths.
- Elevated windows, UAC prompts, lock screen, and secure desktop are unreachable. Exclusive fullscreen games block the overlay. UIA coverage varies by app; grid mode is the fallback.
- README memory table numbers predate the v0.5.3 debug-build measurement; update if you re-measure cleanly.

## Next steps

1. Wait for user requests or bug reports.
2. If changing behaviour, update `README.md` and `docs/design.md` alongside code, add Core tests where the logic is pure, and run a live check on the NativeAOT exe.
3. Ask for explicit approval before commit/push/release.
