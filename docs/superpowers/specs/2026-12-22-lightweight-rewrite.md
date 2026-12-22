# Vimium Desktop — Lightweight Rewrite

Date: 2026-12-22
Status: Approved by direct request ("make it more lightweight as possible")

## Baseline (measured on this machine)

| State | Working set | Private | Notes |
|---|---:|---:|---|
| Current app idle | 59–60 MB | 14 MB | WPF + WinForms loaded; 83 modules; 0 GPU DLLs |
| Current app, hints visible | 155 MB | 111 MB | WPF transparent window loads GPU driver DLLs, PresentationFramework/Core, WinForms |
| After 2–3 hint sessions | 164–170 MB | 127–131 MB | Private memory grows per session |
| Plain .NET 8 WinExe | 21.2 MB | 5.7 MB | 30 modules, 7 threads, 157 KB single-file apphost |
| Raw COM UIA only | 33.8 MB | 7.9 MB | No PresentationCore/WindowsBase; UIAutomationCore only |
| Raw COM UIA + 1080p GDI+ bitmap | ~45 MB | ~17.5 MB | No GPU DLLs |

`dist` was ~295 KB framework-dependent plus PDBs.

## Research findings

- WPF `AllowsTransparency` is the main spike: it allocates a full-window layered buffer, loads PresentationFramework/Core, a render thread, and hardware GPU driver DLLs. WPF is unsupported by NativeAOT.
- Win32 layered windows with `UpdateLayeredWindow(ULW_ALPHA)` + one 32bpp DIB per monitor and GDI+ drawing are the lightest correct option: per-pixel alpha for rounded badges, dim, grid lines, antialiased text. Full 1080p DIB is 8.3 MB; 4K is 33 MB.
- Sizing hint overlays to the union of badge rectangles (full monitor only for grid dim/lines) reduces active DIB size further; destroying overlay windows and bitmaps on hide returns memory to idle.
- `System.Windows.Automation` is slow and retains COM provider references. `Interop.UIAutomationClient` (raw `IUIAutomation`) with a cache request (`AutomationElementMode_None`, cached properties only) scans without live element references, does not load WPF assemblies, and lets actions re-resolve the element at click time.
- NativeAOT cannot build on this machine: no MSVC linker/Windows SDK C++ tools. Framework-dependent .NET 8 WinExe is the primary target (runtime already installed); trimmed self-contained is the fallback for machines without .NET 8.
- Native Win32 tray (`Shell_NotifyIconW` + `TrackPopupMenuEx`), native Win32 settings window, native `MessageBoxW`, and a hidden message window replace WPF/WinForms entirely. Tray icon comes from the exe icon via `ExtractIconExW`, so `System.Drawing.Common` loads only when the overlay is first shown.

## Target architecture

- `net8.0-windows`, `WinExe`, no `UseWPF`/`UseWindowsForms`, no WindowsDesktop framework reference.
- Packages: `System.Drawing.Common` 8.0.0 (GDI+ overlay), `Interop.UIAutomationClient` 10.19041.0 (raw UIA).
- Main STA thread: hidden Win32 window + message loop + `UiDispatcher` queue (replaces WPF Dispatcher); Win32 timer for foreground polling.
- Keyboard hook thread unchanged; mouse hook on UI thread; typing guard uses raw UIA `GetFocusedElement` on a background task with 80 ms bound.
- `UiaScanner`: raw `CUIAutomation`; top-level windows via EnumWindows; per window `ElementFromHandle` + `FindAllBuildCache` with cached ControlType/BoundingRectangle/IsEnabled/IsOffscreen; no cached elements retained; single-flight + LongRunning scan. Desktop icons via `DesktopIconScanner` (no unused text read). Occlusion hit-test unchanged.
- `ActionExecutor`: stale-window guard via `WindowFromPoint`; foreground patterns via fresh `ElementFromPoint` + raw invoke/toggle/select/expand; fallback click; desktop icons double-click.
- `LayeredOverlay`: one `WS_POPUP` window (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`) per monitor; GDI+ render into `Format32bppPArgb`; `UpdateLayeredWindow(ULW_ALPHA)`; full monitor only for grid, union of badges for hints; destroyed on `HideAll`.
- Native tray/settings/help; same user-facing behavior (Shift+F, Alt+;, `;` grid, nudge, pause, skip browsers/apps, settings JSON).

## Expected results

- Idle before first hint: near plain .NET WinExe (~21–26 MB WS, ~6–8 MB private).
- After first hint (UIA + GDI+ loaded): ~32–38 MB WS idle.
- Hints visible: ~38–50 MB WS (union DIB, often smaller than full screen).
- Grid visible: ~42–55 MB WS at 1080p (full-screen DIB).
- No GPU driver DLLs, no WPF/WinForms assemblies, no per-session private-memory growth from retained UIA elements.

## Risks

- Native Win32 UI rewrite touches tray/menu/settings/overlay/DPI; smoke-test every flow.
- GDI+ text prefix coloring and centering need visual verification at 125% scaling.
- Raw COM UIA cache requests and pattern invocation need smoke verification (Chrome/Notepad/Electron/WinForms/desktop icons).
- NativeAOT still unavailable locally; if MSVC Build Tools are installed later, a raw-COM + no-WPF app is AOT-friendly (source-generated JSON needed).

## Verification

- 111 Core tests still pass.
- Smoke: idle/active memory, hint labels, typing guard, Alt+;, grid/nudge, mouse/foreground cancel, background/occluded targets, desktop icons (open This PC), skip list, pause, tray/menu if reachable, settings window, published single-file exe.
