# KeyPeck Phase 0 Correctness & Foundations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix confirmed KeyPeck correctness bugs and establish testable Core state/policies on .NET 10, without changing new-install shortcut defaults or adding Phase 1 features.

**Architecture:** Keep `KeyPeck` as Win32 adapters and move pure key/session decisions into `KeyPeck.Core` (`ModifierTracker`, `OverlayCapturePolicy`, `ShortcutStateMachine`, `HintSessionState`, `InputFocusPicker`, `WindowQuarantine`, `StartupPolicy`). `KeyboardHook` becomes a thin classifier/replayer; `HintController` checks every overlay show result; `TypingGuard` fixes UWP/IME/worker/staleness edges; UIA gets timeouts and HWND quarantine; settings/startup stop silently losing data.

**Tech Stack:** C# 12, .NET 10 LTS (`net10.0-windows`), NativeAOT `win-x64`, xUnit, GDI+ (`System.Drawing.Common 10.0.0`), hand-written COM UIA vtables, Win32 hooks/messages.

**Spec:** `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md`

## Global Constraints

- Target `net10.0-windows`; NativeAOT `win-x64`; one NuGet package `System.Drawing.Common 10.0.0`; no network, telemetry, WPF, WinForms, or new runtime dependency.
- The keyboard hook callback must never do file I/O, `SendInput`, UIA, process lookup, locking on an unbounded lock, or collection growth. Only classify and post/return.
- Typing behavior outside fixed bugs must not change: `Shift+F` remains typing-guarded; `j/k/H/L/gi/Alt+J/K/pause` remain enabled by default until Phase 1; no new settings schema/defaults in Phase 0.
- Existing tests must stay green; add Core tests for every new pure rule. Live behavior changes must be checked on the NativeAOT `dist\KeyPeck.exe` on a real foreground window.
- Commit/push only after explicit user approval; never push without explicit approval. Do not run commit steps in this plan until the user approves local commits.
- Update `README.md`, `docs/design.md`, and `HANDOFF.md` only where Phase 0 makes existing claims false or introduces new behavior; plain language, no stock AI phrasing.
- Exact constants used in Phase 0: UIA `ConnectionTimeout = 1000 ms`, `TransactionTimeout = 2000 ms`, HWND quarantine `120000 ms`; fallback typing-guard refresh `1500 ms`; scan timeout stays `2500 ms`; action delay stays `40 ms`; modifier-release wait stays `800 ms`.

## Review Focus

- Foreground UWP frame app (`ApplicationFrameWindow`): `Shift+F` works and typing in its edit field still passes through (Task 7).
- `Ctrl+C` / `Ctrl+W` / `Alt+Tab` while hints are open: cancel hints and reach the app without clicking a label or blocking the app switch (Tasks 2, 4).
- A key held before hints open keeps repeating/releases correctly instead of leaving the app thinking it is still down (Tasks 3, 4).
- A hung UIA provider/window during hint scan: scan switches to grid within 2.5 s, other windows still scan later, no thread pile-up (Task 9).
- A transiently unreadable `settings.json`: KeyPeck does not silently reset and overwrite the valid file on next save (Task 10).

---

### Task 1: Upgrade build toolchain to .NET 10 LTS

**Files:**
- Modify: `src/KeyPeck/KeyPeck.csproj`, `src/KeyPeck.Core/KeyPeck.Core.csproj`, `tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj`, `.github/workflows/build.yml`

**Interfaces:**
- Consumes: existing solution project references.
- Produces: all projects target `net10.0-windows` / `net10.0`; `System.Drawing.Common` version `10.0.0`; CI uses .NET SDK `10.0.x`.

- [ ] **Step 1: Update project TFMs and packages**

In `src/KeyPeck/KeyPeck.csproj` set `<TargetFramework>net10.0-windows</TargetFramework>` and `System.Drawing.Common` `Version="10.0.0"`. In `src/KeyPeck.Core/KeyPeck.Core.csproj` set `<TargetFramework>net10.0</TargetFramework>`. In `tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj` set `<TargetFramework>net10.0</TargetFramework>` and update test packages to `Microsoft.NET.Test.Sdk 17.12.0`, `xunit 2.9.3`, `xunit.runner.visualstudio 2.8.2`. In `.github/workflows/build.yml` set `dotnet-version: 10.0.x`.

- [ ] **Step 2: Verify build and tests**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: all 175 existing tests pass on .NET 10 (install the .NET 10 SDK first if `dotnet --list-sdks` has no 10.x).

- [ ] **Step 3: Verify NativeAOT publish still works (if NativeAOT toolchain is installed)**

Run: `dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist`
Expected: `dist\KeyPeck.exe` produced; record new size/hash for Task 12. If MSVC/Windows SDK is missing locally, note it and rely on CI; do not skip the CI config change.

- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/KeyPeck.csproj src/KeyPeck.Core/KeyPeck.Core.csproj tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj .github/workflows/build.yml
git commit -m "target .NET 10 LTS"
```
(Only after user approval of local commits.)

---

### Task 2: Core modifier tracker and overlay capture policy

**Files:**
- Create: `src/KeyPeck.Core/ModifierTracker.cs`
- Create: `src/KeyPeck.Core/OverlayCapturePolicy.cs`
- Create: `tests/KeyPeck.Core.Tests/ModifierTrackerTests.cs`
- Create: `tests/KeyPeck.Core.Tests/OverlayCapturePolicyTests.cs`

**Interfaces:**
- Consumes: virtual-key constants only (define `KeyPeck.Core.VirtualKeys` public const ints for `LShift=0xA0, RShift=0xA1, Shift=0x10, LCtrl=0xA2, RCtrl=0xA3, Ctrl=0x11, LAlt=0xA4, RAlt=0xA5, Alt=0x12, LWin=0x5B, RWin=0x5C, Escape=0x1B, Tab=0x09, Back=0x08, F12=0x7B, SemicolonUs=0xBA, F=0x46, G=0x47, H=0x48, I=0x49, J=0x4A, K=0x4B, L=0x4C, R=0x52, Left=0x25, Up=0x26, Right=0x27, Down=0x28, Return=0x0D, Space=0x20`).
- Produces:
  ```csharp
  [Flags] public enum ModifierKeys { None = 0, Shift = 1, Ctrl = 2, Alt = 4, Win = 8, AltGr = 16 }
  public enum OverlayMode { None, Scanning, Hints, Grid, Nudge }
  public enum OverlayKeyRoute { PassThrough, SuppressAndRoute, PassThroughAndCancel }

  public sealed class ModifierTracker
  {
      public ModifierKeys Current { get; }
      public void OnKey(int virtualKey, bool isDown);
      public void Reset();
  }

  public static class OverlayCapturePolicy
  {
      public static OverlayKeyRoute Route(int virtualKey, ModifierKeys modifiers, bool isRepeat, bool isPauseHotkey, OverlayMode mode);
  }
  ```

- [ ] **Step 1: Write failing tests**

`ModifierTrackerTests.cs` cases: left shift down → `Shift`, up → `None`; LCtrl + RAlt down → `AltGr` set and `Alt`/`Ctrl` not reported as plain modifiers; releasing RAlt clears AltGr; `Reset()` clears all; LWin/RWin map to `Win`; generic `VK_SHIFT` maps Shift without leaking after L/R release.

`OverlayCapturePolicyTests.cs` cases:
- `Ctrl+C` in Hints → `PassThroughAndCancel`
- `Win+Tab` in Hints → `PassThroughAndCancel`
- `Alt+Tab` in Hints → `PassThroughAndCancel`
- `AltGr+E` in Hints → `PassThroughAndCancel`
- `Shift+J` and `Alt+J` in Hints → `SuppressAndRoute`
- plain `J`, `Backspace`, `Escape`, `;` in Hints → `SuppressAndRoute`
- plain `Tab`/`Enter`/`Space` in Hints → `PassThroughAndCancel`
- modifier keys alone in Hints → `PassThrough`
- pause hotkey always → `SuppressAndRoute`
- Scanning: `Escape` and `;` → `SuppressAndRoute`; any other non-modifier key → `PassThroughAndCancel`; modifier → `PassThrough`
- Grid: `A-Z`, `Backspace`, `Escape` → `SuppressAndRoute`; Ctrl+letter → `PassThroughAndCancel`; `Tab` → `PassThroughAndCancel`
- Nudge: arrows, `H/J/K/L`, `R`, `Enter`, `Space`, `Backspace`, `Escape` with optional Shift/Alt → `SuppressAndRoute`; Ctrl/Win/AltGr + key → `PassThroughAndCancel`; plain letters not in hjkl → `PassThroughAndCancel`.

- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~ModifierTrackerTests|FullyQualifiedName~OverlayCapturePolicyTests"`
Expected: FAIL (types/methods missing).

- [ ] **Step 3: Implement `VirtualKeys`, `ModifierTracker`, `OverlayCapturePolicy`**

`ModifierTracker` tracks L/R modifier booleans independently; `Current` reports Shift when either shift down, Ctrl when either ctrl down, Alt when either alt down, Win when either win down, and `AltGr` when right Alt plus either Ctrl is down (in that case omit Ctrl and Alt bits). `OverlayCapturePolicy.Route` implements the rules in the tests, using `VirtualKeys` and the mode.

- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~ModifierTrackerTests|FullyQualifiedName~OverlayCapturePolicyTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/ModifierTracker.cs src/KeyPeck.Core/OverlayCapturePolicy.cs tests/KeyPeck.Core.Tests/ModifierTrackerTests.cs tests/KeyPeck.Core.Tests/OverlayCapturePolicyTests.cs
git commit -m "add modifier tracker and overlay capture policy"
```

---

### Task 3: Core shortcut state machine (overlay capture, held-key up, pending g)

**Files:**
- Create: `src/KeyPeck.Core/ShortcutStateMachine.cs`
- Create: `tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs`

**Interfaces:**
- Consumes: `ModifierTracker`, `OverlayCapturePolicy`, `OverlayMode`, `ModifierKeys`, `TriggerPolicy`, `AppSettings` (`TypingGuardPolicy` stays app-side via delegates).
- Produces:
  ```csharp
  public enum ShortcutAction { None, ShowHints, PauseToggle, ScrollDown, ScrollUp, ScrollCenteredDown, ScrollCenteredUp, FocusInput, GoBack, GoForward, OverlayKey }
  public enum HookDisposition { PassThrough, Suppress }
  public sealed record ShortcutDecision(
      HookDisposition Disposition,
      ShortcutAction Action = ShortcutAction.None,
      int OverlayVirtualKey = 0,
      ModifierKeys OverlayModifiers = ModifierKeys.None,
      IReadOnlyList<int>? ReplayKeys = null,
      bool CancelOverlay = false);
  public sealed class ShortcutContext
  {
      public bool Paused { get; init; }
      public OverlayMode OverlayMode { get; init; }
      public long ForegroundId { get; init; }
      public bool HintsEnabled { get; init; } = true;
      public bool AltTriggerEnabled { get; init; } = true;
      public Func<bool> TypingGuardPass { get; init; } = static () => true;
      public Func<bool> UnconditionalPass { get; init; } = static () => true;
  }
  public sealed class ShortcutStateMachine
  {
      public ShortcutStateMachine();
      public ModifierKeys Modifiers { get; }
      public bool HasPendingG { get; }
      public ShortcutDecision ProcessKey(int virtualKey, bool isDown, bool isRepeat, bool ownInjected, ShortcutContext context);
      public ShortcutDecision ProcessPendingGTimeout(ShortcutContext context, long nowMs);
      public bool IsSuppressedKeyUp(int virtualKey);
      public void Reset();
  }
  ```
  `ProcessPendingGTimeout` uses a deadline field set when `g` is pressed: `nowMs` comes from caller; deadline is `start + 600 ms`; returns no replay until `nowMs >= deadline`.

- [ ] **Step 1: Write failing tests**

`ShortcutStateMachineTests.cs` covers:
- Own injected key always `PassThrough`.
- Modifier tracking feeds `Modifiers` and honors `Reset()`.
- While `OverlayMode.Hints`: `Ctrl+C` asks cancel+pass; `Shift+J` yields `Suppress`, `Action=OverlayKey`, `OverlayVirtualKey=J`, `OverlayModifiers=Shift`; `Alt+J` yields `OverlayVirtualKey=J`, `OverlayModifiers=Alt`; repeats of a routed key suppress without second `OverlayKey` action; keyup of suppressed key suppresses once then clears.
- Held key: `a` down before overlay with `OverlayMode.None` passes; repeat/keydown while `OverlayMode.Hints` is suppressed; keyup after cancels passes through (no stuck key).
- Scanning: plain `a` cancels and passes; `Escape` routes; `;` routes.
- Pending `g`: `g` down with unlock context starts pending (suppressed); `x` down returns `Disposition=Suppress`, `ReplayKeys=[0x47, 0x58]`; `x` keyup suppressed; `g` then `i` with `TypingGuardPass=false` returns `FocusInput` suppressed; `g` then `i` with `TypingGuardPass=true` returns replay `[0x47, 0x49]`; timeout before 600 ms returns empty; at/after 600 ms same foreground/not paused/typing not pass returns replay `[0x47]`; paused/foreground changed/typing pass at timeout returns empty; `Reset()` clears pending.
- Trigger classification: `Shift+F` returns `ShowHints` when enabled and guard passes, `PassThrough` when guard passes; `Alt+;` returns `ShowHints`; pause F12 returns `PauseToggle` even when paused/overlay; paused drops other shortcuts; `j/k/H/L/Alt+J/K/gi` respect guards/delegates and repeats.
- `TypingGuardPass` is never invoked for unguarded keys/pause/overlay; `UnconditionalPass` is never invoked for typing-guarded keys when paused.

- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~ShortcutStateMachineTests`
Expected: FAIL (type missing).

- [ ] **Step 3: Implement `ShortcutStateMachine`**

Internal state: `ModifierTracker`, sets for pressed/suppressed/passed-down keys, scroll repeat map, latched VK, pending-g fields (`bool`, foreground id, deadline). Overlay routing delegates to `OverlayCapturePolicy.Route`. Plain shortcut matching uses `VirtualKeys` and `TriggerPolicy.Classify` semantics (physical VK codes only in Phase 0). Key-up returns `Suppress` only when that key's initial down was suppressed; a key whose initial down passed stays passed on up. Pending `g` is flushed before any non-`g`/non-modifier key down: if same foreground and not paused, replay `[G, currentVk]` and suppress current key; else drop `g` and handle current key normally. `i` triggers `FocusInput` only when same foreground, not paused, not typing-guard pass, and `UnconditionalPass` not true.

- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~ShortcutStateMachineTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/ShortcutStateMachine.cs tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs
git commit -m "add shortcut state machine"
```

---

### Task 4: Wire state machine into KeyboardHook with off-hook replay and modifier resync

**Files:**
- Modify: `src/KeyPeck/KeyboardHook.cs`, `src/KeyPeck/App.cs`
- Create: `src/KeyPeck/KeyReplayWorker.cs` (if separate thread keeps hook clean)
- Create: `tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs` (extend only for edge cases found)

**Interfaces:**
- Consumes: `ShortcutStateMachine`, `ShortcutContext`, `ShortcutDecision`, `OverlayCapturePolicy`, `ModifierKeys`, `OverlayMode`.
- Produces: `KeyboardHook` raises same events plus `CancelRequested` (or `OverlayKey` carries cancel behavior); `KeyboardHook.ClearPendingG()`; `KeyboardHook.ResetInputState()`; `KeyboardHook.HookInstalled`/status; `KeyReplayWorker.Enqueue(IReadOnlyList<int> keys)`.

- [ ] **Step 1: Replace hook state with `ShortcutStateMachine`**

`KeyboardHook.Handle` converts `KBDLLHOOKSTRUCT` to `ProcessKey(vk, isDown, isRepeat, ownInjected, context)`; own injected (`dwExtraInfo == SyntheticExtraInfo`) short-circuits. Remove `GetAsyncKeyState` usage for modifiers/repeat. `OverlayMode` comes from `IsOverlayMode` callback from `App`/`HintController` instead of bool `IsOverlayActive`; keep `IsOverlayActive` as fallback for any caller or replace all callers. `ForegroundId` is `GetForegroundWindow().ToInt64()`.

- [ ] **Step 2: Execute decisions**

- `PassThrough` → `CallNextHookEx`; `Suppress` → `new IntPtr(1)`.
- `ReplayKeys` → enqueue to `KeyReplayWorker` (background thread, sends each VK down/up with `SyntheticExtraInfo` via `SendInput`), never call `SendInput` in hook callback.
- `ShowHints` → raise existing trigger event; `PauseToggle`/scrolls/navigation/focus events map to existing events; `OverlayKey` → invoke `OverlayKeyDown` only non-repeat with vk/shift/alt derived from `OverlayModifiers`; `CancelOverlay` → call new event that posts `HintController.RequestCancel`.
- `HandlePendingGTimeout` runs on the hook thread timer and calls `ShortcutStateMachine.ProcessPendingGTimeout` with a fresh context; enqueue replay if returned.

- [ ] **Step 3: Wire `App`/`HintController`**

`App` provides `IsOverlayMode` from `HintController.Mode` (add `OverlayMode Mode` property). Pause toggle calls `_hook.ClearPendingG()` (tray and hotkey). Foreground/session/power/display changes call `_hook.ResetInputState()`. `HintController.HandleHookKey` receives only routed keys; `ProcessKey` no longer receives modifier-governed random keys.

- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: all tests pass (including Task 2/3 additions).

- [ ] **Step 5: Live check**

Publish or build the exe, run it, open Notepad/Edge with hints, verify: `Ctrl+C` cancels hints and copies without clicking; `Alt+Tab` cancels hints and switches apps; `Shift+J` still right-clicks; `Alt+J` single-clicks; held `a` before `Alt+;` releases normally; `g` then `x` produces `gx` in order in Notepad (not `xg`); `gi` focuses field; tray pause drops pending `g`. Leave no test instance running.

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck/KeyboardHook.cs src/KeyPeck/App.cs src/KeyPeck/HintController.cs src/KeyPeck/KeyReplayWorker.cs tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs
git commit -m "route hook input through state machine"
```

---

### Task 5: Session state, overlay failure detection, wheel/foreground cancel

**Files:**
- Create: `src/KeyPeck.Core/HintSessionState.cs`, `tests/KeyPeck.Core.Tests/HintSessionStateTests.cs`
- Modify: `src/KeyPeck/LayeredOverlay.cs`, `src/KeyPeck/OverlayManager.cs`, `src/KeyPeck/HintController.cs`, `src/KeyPeck/MouseHook.cs`

**Interfaces:**
- Consumes: `OverlayMode`, `HintSessionState`.
- Produces:
  ```csharp
  public enum HintPhase { Idle, Scanning, Hints, Grid, Nudge }
  public sealed class HintSessionState
  {
      public HintPhase Phase { get; }
      public int Generation { get; }
      public bool IsActive { get; }
      public int TryStart();              // 0 if already active, else new generation
      public void SetPhase(int generation, HintPhase phase); // ignored if generation stale
      public bool IsCurrent(int generation, HintPhase phase);
      public bool CanShowScanResult(int generation, long foregroundId, long expectedForegroundId);
      public int Cancel();                // increments generation, sets Idle
  }
  ```
  `LayeredOverlay.IsValid`, `bool TryRender(...)`; `OverlayManager.ShowHints(...)`/`ShowGrid(...)` return `bool` (`false` if any required overlay invalid/failed/hidden); `MouseHook.CancelRequested` fires on `WM_MOUSEWHEEL`/`WM_MOUSEHWHEEL` as well as button down.

- [ ] **Step 1: Write failing `HintSessionStateTests`**

Tests: `TryStart` returns non-zero then 0 while active; `Cancel` makes active false and ignores stale `SetPhase`/`IsCurrent`; `CanShowScanResult` false when foreground changed; phase transitions only advance with matching generation.

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~HintSessionStateTests`
Expected: FAIL.

- [ ] **Step 3: Implement Core state and overlay/session wiring**

`HintSessionState` as specified. In `HintController`, replace manual `_state/_generation/_activeFlag` transitions with `HintSessionState` (keep existing private fields only if still needed for scan CTS/cancel). `RequestHintMode` only posts `StartHintMode`; `TryStart()` runs on the UI thread inside `StartHintMode` (with an `Interlocked` pending gate if needed) so `IsActive` becomes true only when the session actually starts, not before. In `LayeredOverlay`: constructor sets `IsValid = _hwnd != IntPtr.Zero`; `Render` becomes `bool TryRender(...)` returning false when invalid HWND, surface failure, or `UpdateLayeredWindow` failure (make `Upload` return bool and check its result); `Dispose` safe when invalid. (`WM_MOUSEACTIVATE` already returns `MA_NOACTIVATE`; keep it.) `OverlayManager.ShowHints/ShowGrid` return false when `TryRender` returns false for a shown overlay and still remove stale overlays; `HintController.OnScanCompleted` checks `CanShowScanResult` (foreground still current), checks return of `ShowHints`/`ShowGrid` and calls `Cancel()` on false; no `State.Scanning` invisible swallow because Task 2/4 cancels scan on plain key; add `DebugLog`/status hook for fallback (Phase 1 full toast). `MouseHook.HookProc` treats `WM_MOUSEWHEEL` (`0x020A`) and `WM_MOUSEHWHEEL` (`0x020E`) as cancel requests but does not suppress them. `StartHintMode` re-checks foreground typing/skip via an injected guard callback or at least foreground non-zero; no new Phase 1 policy.

- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 5: Live check**

With a foreground Notepad: open hints, scroll mouse wheel → hints cancel and scroll reaches Notepad. Trigger `Alt+;` while another app is switching → no lingering hints. Move window after scan (if feasible) → clicking old badge aborts or hits validated point only.

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck.Core/HintSessionState.cs tests/KeyPeck.Core.Tests/HintSessionStateTests.cs src/KeyPeck/LayeredOverlay.cs src/KeyPeck/OverlayManager.cs src/KeyPeck/HintController.cs src/KeyPeck/MouseHook.cs
git commit -m "gate hint sessions on visible overlays and cancel on wheel"
```

---

### Task 6: Click safety and `gi` focus-input hardening

**Files:**
- Create: `src/KeyPeck.Core/InputFocusPicker.cs`, `tests/KeyPeck.Core.Tests/InputFocusPickerTests.cs`
- Modify: `src/KeyPeck/ActionExecutor.cs`, `src/KeyPeck/UiaScanner.cs` (share visible click point helper if needed), `src/KeyPeck/HintTarget.cs`

**Interfaces:**
- Consumes: `PixelRect`, `UiaScanner.FindVisibleClickPoint` semantics.
- Produces:
  ```csharp
  public readonly record struct InputFocusCandidate(int ControlTypeOrder, int Y, int X, int Width, int Height);
  public static class InputFocusPicker
  {
      public static int Choose(IReadOnlyList<InputFocusCandidate> candidates); // -1 if none; lower ControlTypeOrder, then Y, then X
  }
  ```
  `ActionExecutor.FocusFirstInput` waits for modifiers (`WaitForModifiersReleased()`), rechecks foreground HWND equals captured foreground, checks `WindowFromPoint` top-level root equals foreground, uses long/tuple ordering (no `Y*10000`), and times out/caps the UIA scan thread (max 2500 ms UI-side, max 3 active focus tasks). `Execute` revalidates point still inside cached target bounds plus top-level window; `HintTarget` already has `Bounds`, so add `string? Name` to `HintTarget` (scanner caches `UIA_NamePropertyId = 30005` and populates it); `TryPatternAction` resolves a fresh element at the point and compares control type + cached/current name + bounds with the target before invoking/toggling; abort on mismatch.

- [ ] **Step 1: Write failing picker tests**

Tests: picks lowest control-type order before position; within same type picks top row then left column; handles negative coordinates; handles 20,000 px wide screen without overflow reorder; returns -1 on empty.

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~InputFocusPickerTests`
Expected: FAIL.

- [ ] **Step 3: Implement picker and ActionExecutor fixes**

Add `InputFocusPicker` to Core and tests pass. Update `ActionExecutor.FocusFirstInput` to collect candidates per control type order (Edit=0, ComboBox=1, Document=2) and use `InputFocusPicker.Choose`; add modifier wait, foreground/point revalidation, and bounded task wrapper (`Task.WhenAny` with 2500 ms) for `FocusFirstInputAsync` and pattern action threads (use a `SemaphoreSlim(3)`/counter so hung calls don't accumulate unbounded threads). In `HintTarget` add `PixelRect Bounds` (or `ClickX/Y` bounds rect) and `string? Name`/`int[]? RuntimeId` only if needed for pattern validation; scanner fills them from cached properties (add `UiaClient.GetCachedName`/`GetCachedRuntimeId` using cached vtable slots or cache request property ids — verify against `UIAutomationClient.h`; if runtime id is not cached-safe, compare name+control type+bounds). Update `Execute` to revalidate bounds contain point; `TryPatternAction` accepts expected target metadata and aborts on mismatch.

- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 5: Live check**

In Notepad/Explorer: hold Shift while invoking `gi` (via another app? use script) → no click occurs until modifier released; move/switch window during slow scan → `gi` aborts instead of clicking other app; hints click still works normally.

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck.Core/InputFocusPicker.cs tests/KeyPeck.Core.Tests/InputFocusPickerTests.cs src/KeyPeck/ActionExecutor.cs src/KeyPeck/UiaScanner.cs src/KeyPeck/HintTarget.cs src/KeyPeck/Native/Uia.cs
git commit -m "revalidate clicks and harden focus input"
```

---

### Task 7: Typing guard fixes (UWP PID, IME pass-through, worker/blur/fallback/dead code)

**Files:**
- Modify: `src/KeyPeck/TypingGuard.cs`, `src/KeyPeck/ActionExecutor.cs`, `src/KeyPeck/Native/NativeMethods.cs`, `src/KeyPeck/Native/Uia.cs` (if process id helper needed)
- Modify: `src/KeyPeck.Core/TypingGuardPolicy.cs`, `src/KeyPeck.Core/FocusBlurPolicy.cs`
- Create/modify tests: `tests/KeyPeck.Core.Tests/TypingGuardPolicyTests.cs`, `tests/KeyPeck.Core.Tests/FocusBlurPolicyTests.cs`

**Interfaces:**
- Consumes: `FocusSnapshot`, `TypingGuardPolicy`, `FocusBlurPolicy.TargetTypeOrder`.
- Produces: `FocusSnapshot` gains `bool ImeActive = false` (at end with default) and `bool ElevatedAboveSelf = false` (default false; used in Phase 1); `TypingGuardPolicy.ShouldPassThrough/IsEditableText` return true (pass) when `ImeActive`; `TypingGuard` adds `ResolveAppProcessId(IntPtr foreground, int framePid)` via `EnumChildWindows` finding the hosted `Windows.UI.Core.CoreWindow`/child PID differing from `ApplicationFrameHost` frame pid; `FocusMonitor` implements a real 1500 ms fallback timer only when WinEvent hooks failed; `ShouldSkipShortcut` accepts foreground match + snapshot age <= 1500 ms without exact version equality; worker hang measurement excludes retry sleep; `BlurFocusedEdit` checks `_abandoned` before/after the 20 ms delay and before `SetFocus`; remove `FocusBlurPolicy.PreferredTypes`/`ChooseTarget` (dead) and update tests to cover only `TargetTypeOrder`; remove duplicate editable-document helper in `ActionExecutor` or have it call shared helper.

- [ ] **Step 1: Write failing Core policy tests**

`TypingGuardPolicyTests`: `ImeActive=true` → `ShouldPassThrough` true and `IsEditableText` false/true? Specify `ShouldPassThrough=true`; `ImeActive=true` does not blur; `ElevatedAboveSelf=true` → `ShouldPassThrough=true`; existing cases stay. Update `FocusBlurPolicyTests` to assert `TargetTypeOrder` contents/order only (remove `ChooseTarget` tests).

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~TypingGuardPolicyTests|FullyQualifiedName~FocusBlurPolicyTests"`
Expected: FAIL for new IME/elevation tests and removal of dead tests after implementation.

- [ ] **Step 3: Implement typing guard fixes**

In `TypingGuard.Probe`: detect IME active for foreground window/thread using `ImmIsIME(GetKeyboardLayout(threadId))` or `ImmGetOpenStatus(ImmGetContext(foreground))` (add P/Invokes to `NativeMethods`; release HIMC after `ImmGetOpenStatus`); detect elevated-above-self by comparing `GetTokenInformation(TokenIntegrityLevel)` of foreground process vs current process (add `OpenProcessToken`/`GetTokenInformation`/`CloseHandle` P/Invokes; use `PROCESS_QUERY_LIMITED_INFORMATION`; treat protected/unopenable process as elevated). For UWP: if foreground class is `ApplicationFrameWindow`, resolve hosted child process id and use that pid for process-name skip/process decisions and accept focus element pid matching the hosted pid or frame pid. In `OnWinEvent` no change except fallback timer when hooks failed (`FocusMonitor` creates a background timer thread firing every 1500 ms calling `RequestRefresh` only if hooks not installed). `ShouldPassShortcut` when stale due to age still returns snapshot.PassThrough? Keep existing pass-through on mismatch/version; fix fallback claim only. Add `ImeActive` and `ElevatedAboveSelf` to `FocusState`/`FocusSnapshot`. In `RequestBlur`/`BlurFocusedEdit`: store abandoned flag accessible; abort before `SetFocus` if abandoned/disposed/foreground changed/focus changed. In `ShouldSkipShortcut`: return `snapshot.SkipProcess` if `snapshot.Foreground == foreground && now - snapshot.Ticks <= 1500` (no Version check); if stale/missing return true and refresh. In `Worker` hang: mark busy only around `Probe` call, clear before sleep/retry; `EnsureWorker` shouldn't permanently refuse after 2 abandonments? Cap abandoned but allow replacement when old worker thread actually exits; track. In `HandleEscape`: return early if `ImeActive`; in `ShouldPassShortcut` return true if `ImeActive`/`ElevatedAboveSelf`. `ActionExecutor` remove duplicate `IsEditableDocument` by sharing `UiaEditor.IsEditableDocument` helper (new internal static helper in `src/KeyPeck/UiaEditor.cs` or make `UiaClient` helper); `TypingGuard` uses same.

- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 5: Live check**

In UWP Calculator/Settings: `Shift+F` shows hints, `Alt+;` works, typing in a text field (Settings search box) passes; `Ctrl+Alt+F12` pause works; in Notepad Esc blur still leaves edit; enable a CJK IME and type in a text field → plain letters/`Shift+F` pass, Esc composition not blurred.

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck/TypingGuard.cs src/KeyPeck/ActionExecutor.cs src/KeyPeck/UiaEditor.cs src/KeyPeck/Native/NativeMethods.cs src/KeyPeck.Core/TypingGuardPolicy.cs src/KeyPeck.Core/FocusBlurPolicy.cs tests/KeyPeck.Core.Tests/TypingGuardPolicyTests.cs tests/KeyPeck.Core.Tests/FocusBlurPolicyTests.cs
git commit -m "fix typing guard for UWP IME and worker edges"
```

---

### Task 8: Hook lifecycle reliability, async debug log, mouse hook race

**Files:**
- Modify: `src/KeyPeck/DebugLog.cs`, `src/KeyPeck/KeyboardHook.cs`, `src/KeyPeck/MouseHook.cs`, `src/KeyPeck/App.cs`, `src/KeyPeck/TrayIcon.cs`, `src/KeyPeck/Native/NativeMethods.cs`

**Interfaces:**
- Consumes: `KeyboardHook`, `MouseHook`, `TrayIcon`.
- Produces: `DebugLog.Write(string)` non-blocking queue (bounded 4096 entries, drop-oldest; background writer thread; `DebugLog.Flush(int timeoutMs)` for shutdown/tests); `KeyboardHook.Reinstall()` reinstalls hook on hook thread; `KeyboardHook.IsInstalled`/`LastInstallFailed` and `HookFailed` event; `App` handles `WM_WTSSESSION_CHANGE` (unlock = `WTS_SESSION_UNLOCK=0x8`), `WM_POWERBROADCAST` (`PBT_APMRESUMEAUTOMATIC=0x12`), `WM_DISPLAYCHANGE` → `KeyboardHook.Reinstall()` + `ResetInputState()`; `MouseHook` uses a safe shutdown flag/CancellationToken and never disposes events before thread exit; `TrayIcon.ShowWarning(string title, string text)` uses `NIM_MODIFY` with `NIF_INFO` balloon (info/warning).

- [ ] **Step 1: Implement async DebugLog**

Replace `File.AppendAllText` with a static queue + background thread (started lazily on first enabled write, or on static init when env var set), bounded capacity 4096, writes line + newline via `FileStream` append; `Flush` drains and waits up to 2 s; `Dispose`/shutdown calls flush. No allocation in hook beyond `Write` enqueue if enabled (work can be simple `ConcurrentQueue<string>` + `AutoResetEvent`; if allocation concern, only when `KEYPECK_DEBUG=1`). Ensure disabled path remains a cheap bool check.

- [ ] **Step 2: Hook reinstall/health and app lifecycle**

Add `KeyboardHook.Reinstall()` that posts a custom thread message (`WM_APP+10`) to the hook thread; handler unhooks old handle, calls `SetWindowsHookExW` again, sets `IsInstalled`, logs, and raises `HookFailed` on failure. On initial install failure set status and raise/record failure for App. App handles `WM_WTSSESSION_CHANGE`/`WM_POWERBROADCAST`/`WM_DISPLAYCHANGE` in `HiddenWndProc` (only when not shutting down): call `_hook?.Reinstall()`, `_hook?.ResetInputState()`, `_typingGuard?.Refresh()`. On hook failure show tray warning balloon once per failure state; update tray tooltip/menu? At minimum `_tray.ShowWarning("KeyPeck", "Keyboard hook could not be installed...")` and debug log. Handle `SetWindowsHookEx` failure at startup same warning (tray created after hook, so invoke after tray creation).

- [ ] **Step 3: Fix MouseHook dispose race**

In `MouseHook.Dispose/Uninstall`: signal the hook thread to quit via posted message + join; do not dispose `_threadReady`/`_opDone` until after the thread has exited; guard `Set()` with try/catch `ObjectDisposedException` or use `ManualResetEventSlim` not disposed until `Dispose` after join; keep `Install`/`Uninstall` timeouts but never throw on background thread. Add wheel handling from Task 5 if not yet done.

- [ ] **Step 4: Build/tests**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 5: Live check**

Set `KEYPECK_DEBUG=1`, hold a key storm while hints active; log file written asynchronously (no hook stall measured by typing benchmark); lock/unlock and sleep/resume session → shortcuts still work (hook reinstalled); verify tray warning if hook blocked (can simulate by pre-hooking? skip if hard, at least verify code path via debug log).

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck/DebugLog.cs src/KeyPeck/KeyboardHook.cs src/KeyPeck/MouseHook.cs src/KeyPeck/App.cs src/KeyPeck/TrayIcon.cs src/KeyPeck/Native/NativeMethods.cs
git commit -m "queue debug logging and recover hooks after lifecycle events"
```

---

### Task 9: UIA timeouts, HWND quarantine, Chromium retry, scan caps

**Files:**
- Create: `src/KeyPeck.Core/WindowQuarantine.cs`, `tests/KeyPeck.Core.Tests/WindowQuarantineTests.cs`
- Modify: `src/KeyPeck/Native/Uia.cs`, `src/KeyPeck/UiaScanner.cs`, `src/KeyPeck/HintController.cs`, `src/KeyPeck/App.cs`, `src/KeyPeck/TypingGuard.cs` (use configured client via `UiaClient.TryCreate` automatically)

**Interfaces:**
- Consumes: `UiaClient`.
- Produces:
  ```csharp
  public sealed class WindowQuarantine
  {
      public WindowQuarantine(long ttlMs = 120000);
      public bool IsQuarantined(long hwnd, long nowMs);
      public void Quarantine(long hwnd, long nowMs);
      public void Prune(long nowMs);
  }
  ```
  `UiaClient.TryCreate()` instantiates `CUIAutomation8` (`e22ad333-b25f-460c-83d0-0581107395c9`), queries `IUIAutomation2` (`34723aff-0c9d-49d0-9896-7ab52df8cd8a`), sets `ConnectionTimeout=1000` and `TransactionTimeout=2000`, falls back to `CUIAutomation` if either fails; `UiaClient` keeps disposing all interfaces. `UiaScanner` takes optional `WindowQuarantine`; skips quarantined windows; when a scan times out/cancels due to timeout, `HintController` quarantines the foreground/scan window via scanner method; empty Chromium/Electron/WebView2 window root retries once after `Thread.Sleep(150)` + `ElementFromHandle` on the worker; `FocusFirstInputAsync`/pattern actions have bounded thread caps (max 3 active) and 2500 ms UI timeout. UWP hosted process resolution reuse from Task 7.

- [ ] **Step 1: Write failing `WindowQuarantineTests`**

Use injectable clock: quarantine at t=1000 with ttl 120000 → true until 121000 exclusive? Define true for `now - at < ttl`, false at `at+ttl`; prune removes expired; unknown handle false; different handles independent; zero/negative ttl? clamp invalid ttl to 1 or throw `ArgumentOutOfRangeException` (choose throw).

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter FullyQualifiedName~WindowQuarantineTests`
Expected: FAIL.

- [ ] **Step 3: Implement `IUIAutomation2` timeouts**

In `Native/Uia.cs`, add CLSID/IID constants and creation path: `CoCreateInstance(CUIAutomation8, ..., IID_IUIAutomation2, out ptr)`, if success query/keep as IUIAutomation2 pointer (same interface pointer; vtable first `IUIAutomation` methods, then `IUIAutomation2` properties at documented slots — verify slots against `UIAutomationClient.h`; `put_ConnectionTimeout`/`put_TransactionTimeout`). If creation fails, fall back to `CUIAutomation`/`IUIAutomation` as today. Add `UiaClient.ConfigureTimeouts(1000, 2000)` called inside `TryCreate`. Keep vtable disposal clean (single Release on interface pointer; do not double-release).

- [ ] **Step 4: Scanner integration**

Add `WindowQuarantine` field to `UiaScanner` (constructor optional `WindowQuarantine?`, default new); skip windows where `IsQuarantined(hwnd, now)`; add `UiaScanner.Quarantine(IntPtr hwnd)` method; in `HintController.RunScanAsync` timeout branch call `_scanner.Quarantine(foregroundHwnd)` before `EnterGrid()`; ensure hung `scanTask` is observed (already) and scan active counter/decrement happens only when `Scan` actually returns — add a timeout/reservation release in `ScanAsync`? `Scan` finally decrements when provider returns; add a wrapper that after timeout doesn't hold `_activeScans`? The LongRunning thread may stay blocked; cap total threads with active counter still blocks new scans until hung returns; quarantine window avoids re-queuing it, and allow new scans with hung thread count capped at 3 total (do not release reservation until thread exits; after 3 hung threads, grid fallback; acceptable, document). Add retry for empty tree on Chromium/Electron/WebView2: detect process name in `msedge/chrome/electron/webview2` or window class `Chrome_WidgetWin_1`/`Chrome_WidgetWin_0`; if root found and `FindAllBuildCache` returns zero elements, sleep 150 ms on worker, re-get root and retry once before giving up. `ActionExecutor` cap focus/pattern threads with static `SemaphoreSlim(3,3)` acquired before `Task.Factory.StartNew` and released in task finally; `FocusFirstInputAsync` UI timeout wrapper in `HintController.RequestFocusInput` or executor: use `Task.WhenAny(task, Task.Delay(2500))` and log/abort; cannot kill blocked thread but cap prevents accumulation (tasks queued? if semaphore acquired on background thread instead of caller, avoid blocking UI; use `Interlocked` counter and drop if >=3).

- [ ] **Step 5: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 6: Live check**

Simulate hung provider with a small Win32 test window/script or inspect normal apps: Edge first `Alt+;` (with browsers skip off or via Alt+; scanner) labels/retries; Notepad/Explorer scans under 2.5 s; repeated hint open while provider is busy falls back to grid and doesn't pile up threads (observe debug log / task manager).

- [ ] **Step 7: Commit**

```powershell
git add src/KeyPeck.Core/WindowQuarantine.cs tests/KeyPeck.Core.Tests/WindowQuarantineTests.cs src/KeyPeck/Native/Uia.cs src/KeyPeck/UiaScanner.cs src/KeyPeck/HintController.cs src/KeyPeck/App.cs src/KeyPeck/TypingGuard.cs src/KeyPeck/ActionExecutor.cs
git commit -m "add UIA timeouts quarantine and retry"
```

---

### Task 10: Settings and startup correctness

**Files:**
- Modify: `src/KeyPeck.Core/AppSettings.cs`, `src/KeyPeck.Core/SettingsStore.cs`, `src/KeyPeck/StartupRegistration.cs`, `src/KeyPeck/SettingsWindow.cs`, `src/KeyPeck/App.cs`, `src/KeyPeck/Program.cs` (version later; not here)
- Create: `src/KeyPeck.Core/StartupPolicy.cs`, tests in `tests/KeyPeck.Core.Tests/SettingsTests.cs` / `StartupPolicyTests.cs`

**Interfaces:**
- Consumes: `AppSettings`, `SettingsStore`, `StartupRegistration`.
- Produces: `AppSettings.HasEnabledTrigger` gets `[JsonIgnore]`; `SettingsStore.Load()` backs up `.corrupt` only on `JsonException`, rethrows `IOException`/`UnauthorizedAccessException`/`NotSupportedException`; `SettingsStore.Save()` writes temp via `FileStream` with `Flush(true)` then moves; `StartupPolicy.IsCurrentCommand(string? value, string executablePath)` returns true only when value is quoted path matching executable path case-insensitively (trim quotes/whitespace, `Path.GetFullPath` normalize); `StartupRegistration.TrySetEnabled(bool enabled, out string? error)` returns false with message on failure; `StartupRegistration.IsEnabled()` uses `StartupPolicy.IsCurrentCommand(value, Environment.ProcessPath ?? string.Empty)`; `SettingsWindow.Save()` constructs/saves updated settings through `_onSave` FIRST, then calls `StartupRegistration.TrySetEnabled`; on registry failure shows validation text and keeps window open (do not destroy); `App.Run` catches settings load IO/access error: keeps defaults in memory, sets `_settingsReadOnly = true`, shows warning MessageBox once after window creation, and `SaveSettings` returns false with message without writing until restart (valid file preserved).

- [ ] **Step 1: Write failing tests**

`SettingsTests`: `Load` on valid file does not create `.corrupt`; `Load` on corrupt JSON creates backup and defaults; `Load` on a file exclusively locked by another `FileStream` throws `IOException` (open the settings file yourself with `FileShare.None` in the test, then assert `Assert.ThrowsAny<IOException>(() => store.Load())`); JSON output does not contain `"HasEnabledTrigger"`; save flushes/replace and leaves no `.tmp`; corrupt file backup preserved. `StartupPolicyTests`: quoted current path matches; unquoted current path matches; different path false; null/empty false; case-insensitive true; extra arguments after the path false; trailing spaces trimmed.

- [ ] **Step 2: Run and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~SettingsTests|FullyQualifiedName~StartupPolicyTests"`
Expected: FAIL for new assertions/types.

- [ ] **Step 3: Implement Core and app changes**

Add `[JsonIgnore]` to `AppSettings.HasEnabledTrigger` (using `System.Text.Json.Serialization`). Adjust `SettingsStore` as specified; keep normalization rules. Create `StartupPolicy`. Update `StartupRegistration` with `TrySetEnabled`; keep `SetEnabled` only if referenced or remove. Update `SettingsWindow.Save` order and error display; ensure `StartupRegistration.IsEnabled()` checks current exe path so moved exe shows unchecked and Save rewrites. Update `App.Run` load error handling and `SaveSettings` read-only guard. Do not add Phase 1 settings.

- [ ] **Step 4: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 5: Live check**

Run exe with settings dir denied/read-only or simulate transient lock: valid settings not overwritten; corrupt JSON produces `.corrupt`; move exe or manually set Run value to old path → Settings checkbox unchecked, Save updates it; registry Deny write → validation error shown, window stays open.

- [ ] **Step 6: Commit**

```powershell
git add src/KeyPeck.Core/AppSettings.cs src/KeyPeck.Core/SettingsStore.cs src/KeyPeck.Core/StartupPolicy.cs src/KeyPeck/StartupRegistration.cs src/KeyPeck/SettingsWindow.cs src/KeyPeck/App.cs tests/KeyPeck.Core.Tests/SettingsTests.cs tests/KeyPeck.Core.Tests/StartupPolicyTests.cs
git commit -m "fix settings persistence and startup registration"
```

---

### Task 11: Scanner correctness cleanups (own windows, secondary taskbar, abort, process cache)

**Files:**
- Modify: `src/KeyPeck/UiaScanner.cs`, `src/KeyPeck/ActionExecutor.cs`, `src/KeyPeck/ProcessNames.cs`, `src/KeyPeck/OverlayManager.cs` (only if needed), `tests/KeyPeck.Core.Tests/TargetPolicyTests.cs` (add pure helper tests if extracted)

**Interfaces:**
- Consumes: `UiaScanner`, `ProcessNames`, `TargetPolicy`, `PixelRect`.
- Produces: own-process windows are included in occluder list for background targets (but not scanned as targets); secondary taskbars (`Shell_SecondaryTrayWnd`) sorted after desktop icons like `Shell_TrayWnd`; UIA condition/cache creation failure aborts the UIA scan (throws → controller falls back to grid; desktop icons not shown as a partial scan of a failed UIA scan — decide and document: if UIA setup fails, scan returns empty list so grid fallback; if UiaClient itself null, keep desktop-icon scan? Specify: setup failure throws; caller catches as empty → grid); `ProcessNames.GetName(pid)` cache key includes process start time when obtainable (fallback pid with 30 s TTL if start time unavailable) to avoid PID reuse misclassification; no `Y*10000` left in ActionExecutor (if Task 6 didn't cover).

- [ ] **Step 1: Add pure tests where feasible**

Extract small pure helpers into Core if needed: `TargetOrder`? Existing `TargetPolicy`. Add test in `TargetPolicyTests` that own-window exclusion predicate? Maybe make `UiaScanner.ShouldOcclude(bool isOwn, bool visible, ...)` not necessary. Ensure existing tests still pass.

- [ ] **Step 2: Implement scanner/process cache fixes**

`UiaScanner.EnumerateWindows`: add own-process windows to `occluders` (except when scanning own? own windows aren't targets; own Settings/Help must occlude background windows); keep `isOwn` skip as target; sort secondary taskbar after desktop? Current ordering: regular targets then desktop icons then taskbar (inspect around lines 400-460 and make secondary taskbar follow same bucket as `Shell_TrayWnd`). Condition setup failures: move `targetCondition == IntPtr.Zero`/cache creation to return empty list or throw; choose throw `InvalidOperationException` caught by `RunScanAsync` -> targets empty -> grid fallback; remove outer catch that still scans desktop icons after UIA setup failure (distinguish UiaClient null: proceed with desktop icon scanning only if UIA unavailable is intentional? Spec says failed target-condition build aborts scan instead of enumerating every descendant; keep UiaClient null behavior as today). `ProcessNames.GetName`: cache record `(name, startTicks, cachedAt)`; on lookup get `Process` (dispose) and compare `StartTime.Ticks` if accessible; mismatch refresh; catch exceptions fallback TTL 30s.

- [ ] **Step 3: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: PASS.

- [ ] **Step 4: Live check**

Open Settings/Help over a window, trigger `Alt+;` via background labels: controls behind KeyPeck Settings are not labeled; secondary taskbar (if available) ordering sensible; normal scan still works. If a hung UIA setup is hard to simulate, verify debug log/grid fallback with a mock failing condition not available live — rely on unit/logic.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck/UiaScanner.cs src/KeyPeck/ActionExecutor.cs src/KeyPeck/ProcessNames.cs tests/KeyPeck.Core.Tests/TargetPolicyTests.cs
git commit -m "harden scanner occlusion and process cache"
```

---

### Task 12: Docs truth pass, measurements, full validation

**Files:**
- Modify: `README.md`, `docs/design.md`, `HANDOFF.md`, `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (status only if needed)
- No code behavior changes in this task beyond doc-corrected numbers.

**Interfaces:**
- Consumes: all Phase 0 changes.
- Produces: docs matching actual behavior; updated measurement table for .NET 10 NativeAOT (non-debug build); `HANDOFF.md` notes updated.

- [ ] **Step 1: Fix documented inaccuracies**

Update `README.md`/`docs/design.md`: `.NET 10`, correct claims about 1500 ms fallback (now implemented when hooks fail), pending `g` replay ordering/timeout/drop rules, every click action waits for modifiers (now `gi` too), `.corrupt` only for corrupt JSON and IO errors surface, debug logging async, UWP/ApplicationFrameHost now handled, taskbar order, grid label length wording, `Alt+;` vs skip semantics (still exact behavior: skip list excludes scanning/triggers? verify Phase 0 actual behavior; document it accurately), memory numbers re-measured without debug. Update `HANDOFF.md` architecture/known limits/verification/test count.

- [ ] **Step 2: Run full verification**

Run: `dotnet test KeyPeck.sln --nologo`
Expected: all tests pass; record total.
Run: `dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist`
Expected: publish succeeds (toolchain prerequisite); record size/SHA256.

- [ ] **Step 3: Live smoke on NativeAOT exe**

Run the published exe and verify: Notepad `Shift+F` hints/click, `Esc` blur, `gi`, `j/k`; Explorer row targets and double-click; Edge typing guard (no probes), mouse wheel cancels hints, `Ctrl+C` cancels without click; UWP Settings/Calculator hints and typing guard; `g`+`x` ordering; pause via tray clears pending g. Measure idle/hints/grid/after-close working set/private memory without `KEYPECK_DEBUG=1`; update README/design tables. Kill test instances and restore foreground/cursor; remove `%LOCALAPPDATA%\KeyPeck\settings.json` created for tests if it was absent before.

- [ ] **Step 4: Commit**

```powershell
git add README.md docs/design.md HANDOFF.md docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md
git commit -m "update docs and measurements for phase 0"
```

---

## Phase 0 exit checklist

- [ ] `dotnet test KeyPeck.sln` green on .NET 10 with new Core tests.
- [ ] NativeAOT publish succeeds and live smoke passes on Notepad, Explorer, Edge (or Chrome), UWP Settings/Calculator, with `Ctrl+C`/`Alt+Tab`/wheel/held-key/pending-`g`/`gi` modifier scenarios.
- [ ] No invisible overlay session can capture input; overlay show failures cancel.
- [ ] UIA timeout/quarantine/Chromium retry and typing guard UWP/IME fixes verified by code/tests/live smoke.
- [ ] Settings IO failure does not overwrite valid file; startup path checked and failures surfaced.
- [ ] README/design/HANDOFF accurate; memory numbers re-measured; no test instance left running.
- [ ] Phase 1–3 remain separate plans built on these Core APIs (`ModifierTracker`, `OverlayCapturePolicy`, `ShortcutStateMachine`, `HintSessionState`, `InputFocusPicker`, `WindowQuarantine`, `StartupPolicy`).
