# KeyPeck reliability and release implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans or superpowers:subagent-driven-development if available. Work task by task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let users leave KeyPeck running all day without losing typed characters, sending unintended shortcuts, or clicking a different window. Verify the resulting Windows executable before release.

**Architecture:** Keep deterministic decisions in `src/KeyPeck.Core` and Win32, UI Automation (UIA), rendering and input injection in `src/KeyPeck`. Keep the hook fast. Recheck time-sensitive conditions where an action actually runs.

**Tech stack:** C#, .NET 10, Win32, COM UIA, GDI+, xUnit, Windows x64 NativeAOT, GitHub Actions.

**Spec:** This document defines the proposed behavior changes. Read `README.md`, `HANDOFF.md`, `docs/design.md` and `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` for existing behavior. Earlier plans are historical context. The changes to Skip, modified `g` sequences and corrupt-file recovery below are intentional changes to existing behavior.

## Instructions for the next agent

Start at Task 0. Implement Tasks 1–9 in order, then validate the release candidate in Task 10. Stop before publishing or starting the optional backlog. If the checkout has moved on, verify each case against current code and keep fixes already present. Mark a task complete only with evidence. If hardware or permissions block a check, record it and continue independent work.

**Review baseline:** `f4b18f9`. Release build: 0 errors, 0 warnings. Core: 917 passed, 0 failed, 0 skipped. Temporary Core probes confirmed suppression of Shift+F in Skip, a scroll repeat after fullscreen auto-pause, and replay `[71, 67]` with Ctrl held after `g`, Ctrl+C. Those probes exercised decisions only. The click and refresh races were identified in source; reproduce them in controlled tests. No current NativeAOT runtime result was established by the review.

## Global constraints

- Keep Safe as the fresh-install default, preserve valid legacy settings, and keep `Ctrl+Alt+F12` available across contexts. Preserve explicit per-app overrides and the distinction between Alt and AltGr.
- No blocking waits, disk access, UIA queries, synchronous input injection or new polling loops in the low-level keyboard callback. Keep existing worker limits, scan cancellation, 2.5 s grid fallback and 600 ms `gi` timeout.
- Keep the native UI and existing libraries. Avoid a broad refactor, new production dependencies, telemetry, elevation or new background services.
- Use a disposable Windows session or VM for real input. Never inject into an uncontrolled desktop, stop the user's running instance, edit their real settings/startup entry, or replace `dist/KeyPeck.exe`. The handoff identifies that file as an older build. Do not assume a second launch starts a second instance: `Program.cs` uses a session mutex.
- Keep changes reviewable. For each task: add a failing test or reproducible check, capture the failure, implement the smallest fix, rerun the check and full suite, then inspect the diff. Update changed user-facing behavior in the same task. If commits are authorized, make one focused commit per green task, staging only its files.

## Review focus

1. A skipped browser receives capital F and a matching key-up even if editable focus is unknown (Task 1).
2. Holding a scroll key across fullscreen, focus or profile changes cannot keep scrolling or leak a stray key-up (Task 2).
3. A modifier pressed while `g` waits, including just before timeout, cannot turn a replay into a command (Task 3).
4. A foreground switch, overlaying dialog or pause during a delayed action cancels stale input (Tasks 4–5).
5. A malformed file cannot silently opt someone into global shortcuts or destroy their recoverable settings (Task 6).

## Task 0 — Establish a reproducible baseline

- [x] Inspect `git status --short`, `git rev-parse --short HEAD`, `KeyPeck.sln`, the three `.csproj` files and `.github/workflows/build.yml`. Preserve unrelated edits. Read the existing tests named below before changing behavior.
- [x] In PowerShell at the repo root, select a .NET 10 SDK. On the reviewed machine the system `dotnet` selected 8; the user-local installation contained 10. Use the following setup in a fresh shell when needed:

```powershell
$local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
if (Test-Path "$local\sdk\10.*") {
    $env:DOTNET_ROOT = $local
    $env:PATH = "$local;$env:PATH"
}
dotnet --version
dotnet restore KeyPeck.sln
dotnet build KeyPeck.sln -c Release --no-restore --nologo
dotnet test KeyPeck.sln -c Release --no-build --nologo
```

- [x] Expect SDK `10.x`, successful build, and all baseline tests green. Record any existing failures separately. After edits run the build again before `--no-build`. For fast red/green checks use `dotnet test tests/KeyPeck.Core.Tests -c Release --filter 'FullyQualifiedName~ShortcutStateMachineTests'` and substitute the relevant class name. Finish each task with the full build/test pair above and `git diff --check`.

**Path shorthand below:** `Core/` = `src/KeyPeck.Core/`, `App/` = `src/KeyPeck/`, `Tests/` = `tests/KeyPeck.Core.Tests/`. These are documentation abbreviations only.

## Phase A — Keyboard and pointer safety

### Task 1 — Preserve ordinary typing in skipped apps

**Files:** `Core/ShortcutStateMachine.cs`, `Tests/ShortcutStateMachineTests.cs`, `App/App.cs` (Help), `README.md`. Inspect `App/TypingGuard.cs`, `Core/ContextPolicy.cs` and `Core/Keymap.cs`.

- [x] Add `Skip_GuardedTrigger_PassesBothEdges` using the existing helpers. Run it against the baseline. The first assertion should currently fail with `Suppress`.

```csharp
var machine = new ShortcutStateMachine();
var ctx = Ctx(decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false),
              typingGuard: ThrowBool);
KeyDown(machine, VirtualKeys.LShift, ctx);
var down = KeyDown(machine, 0x46, ctx);
Assert.Equal(HookDisposition.PassThrough, down.Disposition);
Assert.Equal(ShortcutAction.None, down.Action);
Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, 0x46, ctx).Disposition);
```

- [x] Cover repeats, guarded custom chords, unguarded `Alt+;`, unguarded custom triggers, and manual pause. Review `Trigger_PerAppSkip_SuppressesWithBlockedReason` and parameterized cases. Split assertions by guarded status; keep coverage of explicit blocks.
- [x] In `ProcessKey`, when a matched trigger is guarded and reason is `PerAppSkip`, mark the key passed and return pass-through without a notice or focus query. Skip snapshots do not determine editability. Keep unguarded triggers suppressed with the existing rate-limited notice. Continue excluding skipped windows from scans. Preserve normal guard behavior elsewhere.
- [ ] Verify `Foo F` types exactly in a skipped browser and a skipped editor; no hint session opens. Resume, pause and explicit block notices still work. Align the shortcut table, context precedence, Help and any conflicting Settings text.

### Task 2 — Stop held scrolling when permission changes

**Files:** `Core/ShortcutStateMachine.cs`, `Tests/ShortcutStateMachineTests.cs`, `App/KeyboardHook.cs`, `App/App.cs`, `App/HintController.cs`, `App/ActionExecutor.cs`.

- [x] Add `HeldScroll_ContextChanged_StopsUntilKeyUp` for `j`, `k`, `Alt+J`, `Alt+K`. First down must scroll. Change the same context to fullscreen; repeat must yield `Action == None`, `Disposition == Suppress`. Restore the context while held: still no action. Key-up is suppressed; a fresh eligible press scrolls.
- [x] Repeat for manual pause, Skip, Safe/HintsOnly, changed foreground, disabled action, changed modifiers, typing guard and loss of layout match. Plain scrolling stops in a field; centered scrolling remains allowed there when `UnconditionalPass()` is false. Keep positive repeat tests.
- [ ] In the repeat branch of `ProcessKey`, use the current `ContextDecision`, action toggle, keymap chord and applicable guard. Remember the originating foreground for the held action. On invalidation clear its repeat permission while retaining suppression through release. Check how `ResetInputState` handles a still-held physical key; cover this in the Windows harness.
- [x] Carry the originating window through the scroll event, `RequestScroll`, and `Scroll` queue. Discard stale work before cursor parking and again after the 20 ms settle delay before the wheel event. Invalidate queued work on pause/context loss. Preserve the rule that a user-moved cursor is never restored over their movement.
- [ ] Verify the repeat tests pass and a held key cannot scroll a second controlled window. Check rapid alternation between `j` and `k` for lost or reversed wheel events.

### Task 3 — Make pending `g` safe around shortcuts and replay

**Files:** `Core/ShortcutStateMachine.cs`, `Core/KeyReplayQueue.cs`, `App/KeyboardHook.cs`, `App/KeyReplayWorker.cs`, `App/Native/NativeMethods.cs`, `Tests/ShortcutStateMachineTests.cs`, `Tests/KeyReplayQueueTests.cs`, `README.md`.

- [x] Add `PendingG_CtrlC_PassesWithoutReplay`: in Full, press/release `g`, press Ctrl, then C. Assert `ReplayKeys == null`, `Action == None`, C down/up pass, `HasPendingG == false`, and timeout sends nothing. Baseline queues G and C. Add Ctrl+G, Ctrl+V, Win, Alt, AltGr, Shift+letter, bare modifier held past timeout, and modifier release before timeout.
- [x] Adopt this rule: a physical modifier down while `g` waits cancels the pending prefix immediately. Pass the modifier through and route the subsequent chord normally. This deliberately drops that pending `g`; never synthesize modifier releases. Enabled triggers, navigation, centered scroll and pause retain precedence. Update tests that explicitly expect modified-G replay and explain the change in Help/README.
- [x] Preserve unmodified `gi`, `gg`, `gx`, timeout and remapped layouts. If foreground, typing eligibility or focus-input permission is lost, drop the prefix and route the next physical key normally. Update contradictory guard-change tests. Ensure timer creation failure cannot inject hard-coded US `G` for a remapped layout.
- [ ] Check the second race: an approved replay may wait in the worker while modifiers, foreground or pause change. Carry the original foreground and cancellation generation with the queued batch; reject stale batches and unsafe live modifier state immediately before `SendInput`. Keep the bounded, allocation-free producer path. Submit an ordered pair in one `SendInput` call; never retry a partially delivered batch. Keep the existing synthetic input marker.
- [ ] Add deterministic queue tests for ordering, wraparound, overflow without partial batches and stale-batch discard. In the Windows harness assert `gx` arrives once in order and Ctrl+C after `g` delivers exactly one Ctrl+C, with no Ctrl+G or stuck keys.

### Task 4 — Respect context during refresh and dispatch

**Files:** `App/TypingGuard.cs`, `App/KeyboardHook.cs`, `App/App.cs`, `App/HintController.cs`, `Core/TypingGuardPolicy.cs`, `Core/ContextPolicy.cs`, `Tests/TypingGuardPolicyTests.cs`, `Tests/ShortcutStateMachineTests.cs`.

- [x] Reproduce `UnknownContext_ExplicitTrigger_PassesWithoutOpening`: the current fallback is `ContextDecision(ContextAction.PassPlainKeys, ContextReason.None, true)`. Test missing snapshot, wrong foreground, changed layout, and invalidated version even when age is under 1,500 ms. Test a version-current event-driven snapshot older than 1,500 ms remains usable.
- [x] When the context is unknown, request asynchronous refresh and return `new ContextDecision(ContextAction.PassPlainKeys, ContextReason.None, false)`. Pass ordinary and trigger keys through without a false notice. Do not replay a trigger later. Keep pause available. A fresh subsequent press must use the resolved policy. Use a strict validity check for authorizing actions; check other callers before changing the shared age rule.
- [x] Carry the originating HWND and context version through the posted hint request. Before `StartHintMode` begins scanning, reject a changed foreground, invalid context, pause, or prohibited trigger. Release `_startPending` on every exit. Apply the same origin check to posted navigation and `gi` before starting work; preserve intentional background hint selections.
- [ ] Test a delayed refresh followed by Skip, fullscreen, elevation, screen reader, Safe, and allowed explicit triggers in a terminal. Verify no stale session starts, no stuck pending state, and no new synchronous Windows accessibility work on the hook. Document that an early trigger may need to be pressed again.

### Task 5 — Revalidate delayed clicks at execution time

**Files:** `App/HintController.cs`, `App/ActionExecutor.cs`, `App/HintTarget.cs`, `App/Native/NativeMethods.cs`, `Core/TargetPolicy.cs`, `Tests/TargetPolicyTests.cs`.

- [ ] Write `DelayedClick_ChangedRoot_Aborts` and `DelayedClick_UnchangedBackgroundRoot_Allows`. In a controlled Windows test, hold Shift during grid confirmation, place a second window over the point, then release Shift inside the 800 ms wait. Assert both windows receive zero clicks. Repeat with a forced UIA fallback after a delayed lookup.
- [x] For grid/nudge, capture the root HWND under the confirmed coordinate before dispatch, ignoring KeyPeck overlays. Pass it to `ClickAtAsync(int x, int y, bool rightClick, IntPtr expectedRoot, CancellationToken cancellationToken)`. For hints use `HintTarget.WindowHandle`. Keep the originally active foreground separate from the intended target root: a visible background window is a valid destination.
- [x] Tie pending work to pause, shutdown and subsequent session invalidation. Normal overlay dismissal after selection must not cancel its own action. After waits and immediately before dispatch, abort on cancellation, expiry, changed foreground, held modifiers, zero/mismatched root, or a point outside cached target bounds. Reuse existing `WindowFromPoint` / `GetAncestor(..., GA_ROOT)` logic. Route grid, hint, desktop, Explorer and UIA fallback clicks through the same final validation where applicable.
- [x] Retain UIA name/type/bounds validation. A changed, disabled or unverifiable target, timeout or ambiguous failure after invoking an action must abort. Allow physical fallback only for a validated target with no suitable pattern. Do not retry input that might already have taken effect. A root check alone cannot detect every same-window content change; document the remaining limit for coordinate-only actions.
- [ ] Verify intended left/right/single/double clicks still work, including a visible background target, desktop icon and Explorer item. Test pause during the wait, timeout, covered point and a successfully handled pattern with no second click.

## Phase B — Recovery, diagnostics and usability

### Task 6 — Recover corrupt settings in Safe mode

**Files:** `Core/SettingsStore.cs`, `Core/AppSettings.cs`, `App/App.cs`, `Tests/SettingsTests.cs`, `Tests/AppSettingsPhase1Tests.cs`, `README.md`.

- [x] In a temporary directory test `Load_CorruptJson_UsesSafeAndPreservesBytes` with truncated JSON and literal `null`. Assert Safe, original bytes unchanged, `.corrupt` byte-identical, and no first-run onboarding. Test backup failure, missing file, `{}`, explicit Full/Safe, locked file and failed save separately.
- [x] Preserve `AppSettings.Profile`'s Full initializer for valid legacy objects. Treat a null deserialization result as corrupt. Return Safe for corrupt input and report recovery to `App` through a load result or `Load(out bool recoveredCorruptFile)` while preserving `Load()` callers. Reuse the read-only path if backup fails. Never overwrite an unreadable original. Keep the current temporary-file flush and replace behavior.
- [x] Warn once on recovery, explain the backup location or read-only state, and require explicit save before replacing the damaged file. Confirm settings merge, custom triggers and startup registration behavior remain intact. Update documentation and old expectations.

### Task 7 — Make failures diagnosable without recording user content

**Files:** `App/ActionExecutor.cs`, `App/DebugLog.cs`, `App/Native/NativeMethods.cs`, `Core/BoundedLogQueue.cs`, `Tests/BoundedLogQueueTests.cs`.

- [ ] Force a failed action and a short `SendInput` result in a controlled check. Verify disabled logging creates no log writes. With logging enabled expect one bounded entry with operation, exception type or numeric error, and expected/actual count where applicable.
- [x] Replace silent catches at action boundaries with gated logging. Preserve fail-safe behavior and cleanup. Remove the existing `target.Name` interpolation from pattern mismatch logging. Exclude field contents, window titles, raw typed text, exception messages containing user data and new raw key traces. Do not add synchronous hook I/O.
- [ ] Use a unique sentinel as a test control name and assert it is absent from the resulting log. Check queue overflow, exit flush and `KEYPECK_DEBUG=1` behavior. Describe remaining log contents and location accurately in `README.md`.

### Task 8 — Keep Settings usable on narrow and high-DPI displays

**Files:** `App/SettingsWindow.cs`, `App/AccessibleName.cs`, `README.md`, `docs/screenshots/settings.png`. If extracting pure geometry, create `Core/SettingsLayout.cs` and `Tests/SettingsLayoutTests.cs`.

- [x] Reproduce right-column clipping at a constrained width. Test 96, 120, 144, 168 and 192 DPI with an available work area as small as 1024×768 physical pixels. At the measured two-column width threshold test one pixel below, equal and above. Assert every visible control fits the usable client width after margins and scrollbar.
- [x] Measure scaled column widths. Keep two columns when they fit; stack sections in reading order otherwise. Recalculate scroll range, anchor the footer, keep focused controls visible, and preserve unsaved edits, selection and focus on `WM_DPICHANGED`. Retain Tab/Shift+Tab, PageUp/PageDown, mouse wheel, accessible names, Enter to Save and Escape to Cancel.
- [ ] Exercise long process names, custom-trigger summary, errors, reset, save/cancel and a startup registry failure in isolation. Check 125% to 200% and back. Capture the current Settings screen with synthetic data only; replace the stale screenshot and remove the warning only after checking the actual image.

## Phase C — Prove the Windows build works

### Task 9 — Add repeatable Windows integration checks

**Files:** `KeyPeck.sln`, `.github/workflows/build.yml`, `tests/KeyPeck.Windows.Tests/KeyPeck.Windows.Tests.csproj` (new), `tests/KeyPeck.Windows.Tests/WindowFixture.cs`, `InputRoutingTests.cs`, `ActionExecutionTests.cs`, `SettingsWindowTests.cs` in that directory, `README.md`. Reuse existing xUnit versions and reference `src/KeyPeck/KeyPeck.csproj`. Use a narrow `InternalsVisibleTo` only if needed.

- [ ] During Tasks 1–8 retain controlled repros. Convert them here into repeatable tests using two disposable Win32 windows with known controls and an event counter. Keep deterministic tests runnable without an interactive desktop. Serialize tests sharing the desktop; use bounded waits on observed events and cleanup in `finally`.
- [ ] Cover hook routing, stale foreground dispatch, delayed click cancellation, no double invocation, scan cancellation, grid fallback for empty/busy/timed-out scans, Settings DPI draft preservation and startup/shutdown cleanup. Ensure tests never depend on the real tray instance, settings, shell startup, or live application data.
- [x] Mark real-input tests `[Trait("Category", "Interactive")]` and require a separate explicit environment opt-in at runtime. Default `dotnet test` must never inject input. Abort if a target leaves the fixture. Restore cursor, release test-held keys, dispose hooks/windows and remove temporary data on every exit. Do not require the user to disable security features.
- [x] Run the noninteractive suite in Windows CI in Release, then keep the existing NativeAOT publish and artifact upload. In an isolated interactive VM only, run:

```powershell
$env:KEYPECK_INTERACTIVE_TESTS = '1'
try {
    dotnet test tests/KeyPeck.Windows.Tests -c Release --filter 'Category=Interactive'
} finally {
    Remove-Item Env:KEYPECK_INTERACTIVE_TESTS -ErrorAction SilentlyContinue
}
```

- [ ] Require a nonzero count of executed interactive tests for a live pass. Report skipped/unavailable checks separately. Run the suite twice to detect leftover hooks, windows or mutexes.

### Task 10 — Build and validate a release candidate

**Files:** `src/KeyPeck/KeyPeck.csproj`, `.github/workflows/build.yml`, `README.md`, `HANDOFF.md`. Change build configuration only for a reproduced problem. Record evidence in `HANDOFF.md` with the tested commit and environment.

- [ ] Rerun Task 0's build/test commands with the new tests. Run `git diff --check`. Inspect any new build, trimming or AOT warnings. Publish with the .NET 10 SDK, MSVC C++ tools and Windows SDK, or obtain the CI artifact for the exact commit. Use a fresh output path:

```powershell
$out = Join-Path $env:TEMP ("KeyPeck-review-" + [guid]::NewGuid())
dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o $out --nologo
Get-FileHash (Join-Path $out 'KeyPeck.exe') -Algorithm SHA256
```

- [ ] In a clean Windows VM run the **published executable**. Check each row. Log OS build, monitor configuration, app versions, layout, artifact hash, expected vs actual, and pass/fail/blocked. A JIT run does not establish a NativeAOT result.

| Scenario | Acceptance criteria |
|---|---|
| First launch, second launch, `--settings`, tray restart, quit and relaunch | Safe defaults, onboarding once, one process, working Settings, hooks removed on quit |
| Notepad, Explorer, browser, terminal, remote/VM app | Ordinary typing intact; guarded and explicit triggers follow policy; Full actions work only when allowed |
| Focus changes, pause, fullscreen, elevated foreground, screen reader | No unauthorized actions, stuck modifiers, leaked replay, stale clicks or lingering overlays; pause always recoverable |
| US, German QWERTZ, French AZERTY, Russian, CJK IME, AltGr | Layout-correct triggers, labels, grid key and fallback; composition and ordinary shortcuts survive |
| 100%, 125%, 150%, 175%, 200%, mixed DPI, negative monitor origin | Correct target coordinates, monitor cycling, usable Settings and readable HUD after display changes |
| High contrast, light/dark taskbars, Sticky/Filter Keys | Readable labels and paused icon, predictable pass-through; restore any changed VM settings |
| Slow/unavailable UIA and repeated sessions | Grid fallback near 2.5 s on timeout, no late results after cancel; mouse and Esc cancel cleanly |
| Settings migration, recovery, tray changes while Settings is open | Backup and read-only protections, draft merge and startup failure feedback match documentation |

- [ ] Measure startup to hook-ready over 10 launches, idle after 60 seconds, hints, full grid and post-close working set/private bytes. Repeat 50 open/close cycles and record handle, thread and memory trends after warm-up. Record executable size and hint latency. Compare equivalent build types on the same machine. Investigate sustained growth, stalls, or lost input before optimizing. Keep the historical .NET 8 measurements labeled separately.
- [x] Update README, in-app Help, Settings screenshot status, test counts and handoff limitations using measured results only. Keep unsigned status visible. Signing requires an owner-provided certificate and authorized release process; never place signing secrets in the repository. Do not tag, publish, distribute or replace the installed executable as part of this plan.

## Release decision and handoff

**Block release** for lost typing, wrong-window actions, stuck keys/hooks, settings loss, a failed build/test, or an untested NativeAOT candidate. Report unavailable configurations explicitly; narrow compatibility claims until verified. If a regression appears, isolate the responsible task and revert only that change in the review branch with authorization. Preserve user settings, backups and the prior known-good binary.

Return a short report another agent can resume from:

```text
Base / tested revision and working-tree changes:
Tasks completed, outstanding and blocked (reason):
Behavior changes and compatibility notes:
Red/green evidence for each regression:
Release build and Core / Windows / interactive passed, failed, skipped:
NativeAOT artifact source, hash and live check results:
Performance observations and unresolved risks:
Release recommendation and next action:
```

## Optional follow-up backlog — separate decisions after reliability work

Keep these out of the release candidate above. Pick one independently testable improvement at a time. Preserve existing defaults and settings compatibility.

| Order | Improvement | Starting points and acceptance test |
|---|---|---|
| 1 | Shortcut conflict warnings | `Core/KeyChord.cs`, `Core/Keymap.cs`, `App/SettingsWindow.cs`: detect collisions after layout resolution, explain built-in precedence and reserve pause. Test duplicates, AltGr and layout switches. Avoid claiming detection of other apps' private shortcuts. |
| 2 | Shortcut recorder | Reuse the parser and `CustomTriggers`; capture only while the recorder has focus. Escape cancels, Save persists, malformed or conflicting chords get feedback. Update `Core/SettingsMerge.cs` so editing custom triggers no longer discards edits or concurrent changes. |
| 3 | Custom hint alphabet | `Core/HintLabels.cs`, `Core/Keymap.cs`, `Core/GridLayout.cs`: retain `sadfjklewcmpgh` by default. Validate unique reachable letters, control collisions and capacity at label-length boundaries. Keep nudge controls usable. |
| 4 | Appearance options | Extend `Core/OverlayTheme.cs` and existing badge settings. Preview scale and contrast; Windows high contrast wins. Verify no clipping at minimum and maximum scale. |
| 5 | Interactive onboarding | Add an optional local practice window with harmless targets for hints, grid, Escape and pause. Skipping it must leave existing settings and first-run behavior intact. |
| 6 | Settings export/import | Reuse `Core/SettingsStore.cs` validation. Preview changes, back up before replacement, preserve the prior file on invalid import, and exclude logs and startup registry state. |
| 7 | Portable configuration | Only if requested: opt in explicitly, leave `%LOCALAPPDATA%` as default, report unwritable directories without overwriting another profile. Test single-instance routing and paths with spaces. |

Defer macros, scripting, plugins and framework migration. Revisit them only with a concrete use case and separate safety review.
