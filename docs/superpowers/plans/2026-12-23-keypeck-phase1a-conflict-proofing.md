# KeyPeck Phase 1A Conflict-Proofing Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make KeyPeck conflict-safe and layout/context-aware: profiles with Safe default for new installs, per-action toggles, custom trigger chords, layout-aware triggers/grid/labels, context-aware auto-pass/auto-pause, per-app modes, and quick tray skip.

**Architecture:** Keep `KeyPeck` as Win32 adapters and pure decisions in `KeyPeck.Core`. Extend settings with profiles/per-app modes/custom triggers; add `KeyChord`, `KeyChordParser`, `KeyResolver`, `Keymap`, `ContextPolicy`, `ContextDetectors`; extend `TypingGuard` snapshot/worker to detect context; route `ShortcutStateMachine` through `Keymap`/`ContextDecision`; add a Windows keyboard-layout adapter and `Skip this app` tray action. Settings UI redesign, grid subgrid/HUD, high contrast, onboarding, and docs/demo polish are Phase 1B.

**Tech Stack:** C# 12, .NET 10 LTS (`net10.0-windows`), NativeAOT `win-x64`, xUnit, GDI+, hand-written COM UIA vtables, Win32 hooks/messages.

**Spec:** `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (Phase 1 sections 1, 2, 4, 5; sections 3/5/6 UI parts in Phase 1B)

## Global Constraints

- Target `net10.0-windows`; NativeAOT `win-x64`; one NuGet package `System.Drawing.Common 10.0.0`; no network, telemetry, WPF, WinForms, or new runtime dependency.
- Keyboard hook callback never does file I/O, `SendInput`, UIA, process lookup, unbounded locking, or collection growth. Only read cached snapshots/keymaps, classify and post/return.
- Preserve Phase 0 behavior/fixes and existing tests. Settings files must keep working: existing settings migrate to `Full`; new installs default to `Safe`.
- Context precedence (binding): global pause > per-app `Skip` > hard auto-pause (elevated above KeyPeck's IL, exclusive fullscreen cover, screen reader when `AutoPauseForScreenReader` on) > per-app mode (`Full` overrides soft pass-through) > soft pass-through (terminal/RDP/VM/IME/Sticky/Filter) > profile.
- `Skip` blocks every trigger including explicit triggers and shows a brief notice; explicit triggers work in terminal/RDP/VM/IME/Sticky/Filter and per-app `HintsOnly`; elevated/fullscreen/screen-reader pass keys through with feedback; global pause passes keys through.
- Layout: character match first under active HKL; when active layout produces no Latin letters, fall back to US physical positions for triggers, grid key, labels, and label modifier chords; AltGr is distinct from Alt; no hardcoded `VK_OEM_1` in policy.
- Existing per-action defaults in `Full` stay enabled; `Safe` has only triggers/grid/nudge/pause (all global `j/k/H/L/gi/Alt+J/K` pass through). Pause `Ctrl+Alt+F12` works in every state unless the OS blocks input.
- Keep live checks honest: local machine lacks MSVC/Windows SDK, so NativeAOT publish/live checks are deferred to CI/manual release verification; use Debug/JIT live checks with controlled foreground windows.
- Local git commits are approved for this run; never push without explicit approval. Update README/design/HANDOFF where Phase 1A changes behavior; plain language.

## Review Focus

- German QWERTZ layout: `Alt+;` triggers hints and `;` switches to grid (Shift required for `;`), labels match keys that type the shown label (Tasks 2, 5, 6).
- Russian/non-Latin layout: triggers/grid/labels fall back to US physical key positions and remain usable (Tasks 2, 5, 6).
- New install starts in Safe profile (global `j/k/H/L/gi/Alt+J/K` pass through); existing `settings.json` without Profile migrates to Full (Tasks 1, 6).
- Trigger pressed in per-app Skip/elevated/fullscreen: blocked or passed per policy with a notice; explicit trigger works in terminal/RDP/IME; per-app Full overrides soft pass-through (Tasks 3, 5, 6).
- Tray "Skip this app" saves per-app Skip and Settings save does not wipe new fields (Tasks 1, 6).

---

### Task 1: Core settings model, migration, and normalization

**Files:**
- Modify: `src/KeyPeck.Core/AppSettings.cs`, `src/KeyPeck.Core/SettingsStore.cs`
- Create: `tests/KeyPeck.Core.Tests/AppSettingsPhase1Tests.cs`
- Modify: `tests/KeyPeck.Core.Tests/SettingsTests.cs`, `tests/KeyPeck.Core.Tests/StartupPolicyTests.cs` (only if existing expectations need new defaults)

**Interfaces:**
- Consumes: existing `AppSettings`, `SettingsStore`, source-generated `SettingsJsonContext`.
- Produces:
  ```csharp
  public enum UserProfile { Safe, Full }
  public enum AppMode { Full, HintsOnly, Skip }
  public enum GlobalAction { ScrollDown, ScrollUp, ScrollCenteredDown, ScrollCenteredUp, FocusInput, GoBack, GoForward, Pause }
  public sealed class TriggerBinding
  {
      public string Chord { get; set; } = string.Empty;
      public bool Guarded { get; set; }
  }
  // AppSettings additions:
  [JsonConverter(typeof(JsonStringEnumConverter<UserProfile>))] // on enum type
  public UserProfile Profile { get; set; } = UserProfile.Full;
  public bool EnableScrollKeys { get; set; } = true;
  public bool EnableCenterScrollKeys { get; set; } = true;
  public bool EnableNavigationKeys { get; set; } = true;
  public bool EnableFocusInput { get; set; } = true;
  public List<TriggerBinding> CustomTriggers { get; set; } // normalized copy
  public Dictionary<string, AppMode> PerAppModes { get; set; } // normalized keys
  public bool SubgridInNudge { get; set; } = true;
  public double BadgeScale { get; set; } = 1.0; // clamp 0.8..2.0 on normalize
  public bool AutoPauseForScreenReader { get; set; } = true;
  public bool OnlyForeground { get; set; } = false;
  public bool DebugLog { get; set; } = false;
  public bool IsGlobalActionEnabled(GlobalAction action); // Pause always true; others Profile==Full && flag
  public AppMode? GetExplicitAppMode(string? processName); // explicit PerAppModes > ExtraSkippedProcesses Skip > SkipBrowsers Skip > null (no explicit mode; profile governs)
  public bool ShouldSkipProcess(string? processName); // GetExplicitAppMode == Skip
  public void SetAppMode(string? processName, AppMode mode); // normalizes key; ignores empty
  public List<TriggerBinding> GetTriggerBindings(); // enabled built-ins (Shift+F guarded, Alt+; unguarded) + CustomTriggers
  public AppSettings Clone(); // deep copy of lists/dictionary
  public bool HasEnabledTrigger { get; } // includes valid CustomTriggers
  // SettingsStore.Load(): missing file returns new AppSettings { Profile = UserProfile.Safe };
  // existing JSON without Profile deserializes Profile=Full; normalize all fields in Load/Save.
  ```
- Browser list adds: `chromium`, `arc`, `zen`, `floorp`, `librewolf`, `waterfox`, `thorium`.
- JSON enum strings: `Profile` and `AppMode` serialize as `"Safe"`/`"Full"` and `"Full"`/`"HintsOnly"`/`"Skip"`; no numeric enums.

- [ ] **Step 1: Write failing tests**

`AppSettingsPhase1Tests.cs`:
- `NewSettings_DefaultProfileIsFull_ButLoadMissingFileReturnsSafe` (`new AppSettings().Profile == Full`; `new SettingsStore(path).Load().Profile == Safe`).
- `ExistingJsonWithoutProfile_MigratesToFull` (write `{"UseShiftF":true,"UseAltSemicolon":true}`, Load → `Profile == Full`).
- `ExistingJsonWithSafeProfile_StaysSafe` round-trip JSON contains `"Profile": "Safe"`.
- `AppMode_Resolution_Precedence` for explicit map, ExtraSkippedProcesses, SkipBrowsers forks, default null (no explicit mode); normalize process names (`Chrome.EXE`, spaces) and null/empty.
- `PerAppModes_SetAndNormalize` (entries lowercased/stripped .exe; duplicates overwritten; empty ignored).
- `BrowserForks_AreSkippedWhenToggleOn` (all new names; false when SkipBrowsers=false unless explicit mode).
- `GlobalAction_Flags_ProfileAndToggles` (`Safe` disables scroll/nav/focus/center; `Full` honors individual flags; Pause always true).
- `CustomTriggers_NormalizeAndCountAsEnabledTrigger` (trim/dedupe case-insensitively, drop empty; both built-ins disabled + valid custom trigger keeps `HasEnabledTrigger` true and `Load` does not force ShiftF; both built-ins disabled + no valid custom forces `UseShiftF=true`).
- `BadgeScale_ClampsToRange` (0.5→0.8, 3→2.0, 1.25 stays; NaN/infinity→1.0).
- `Subgrid_AutoPauseScreenReader_OnlyForeground_DebugLog_Defaults` (true, true, false, false).
- `Clone_IsDeepCopy` (mutating clone lists/dictionary does not affect original).
- `Json_OmitsComputedProperties` (no `HasEnabledTrigger`; enum strings present).

Update existing `SettingsTests` expectations only where behavior intentionally changes (missing file Safe, trigger normalization with custom triggers).

- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~AppSettingsPhase1Tests|FullyQualifiedName~SettingsTests"`
Expected: FAIL (missing types/members/behavior).

- [ ] **Step 3: Implement model/normalization/migration**

Add enums/classes/fields/methods to `AppSettings`; implement `Normalize()` (or normalization inside getters/SettingsStore) for `ExtraSkippedProcesses`, `CustomTriggers` (trim, drop empty Chord, dedupe ignore-case, copy list), `PerAppModes` (normalize keys, skip empty, new case-insensitive dictionary), `BadgeScale` clamp/finite; expand browser set; keep ExtraSkippedProcesses behavior and `HasEnabledTrigger` including custom triggers. Make `SettingsStore.Load` return Safe profile only when file is missing; existing file deserialization relies on `Profile` property initializer `Full`; normalize after load/save; trigger fallback only when `!HasEnabledTrigger`. Add `Clone()` manually. Use JSON string enum converter attributes; verify source-generated serialization works in tests (add `using System.Text.Json.Serialization`).

- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo`
Expected: all Core tests pass.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/AppSettings.cs src/KeyPeck.Core/SettingsStore.cs tests/KeyPeck.Core.Tests/AppSettingsPhase1Tests.cs tests/KeyPeck.Core.Tests/SettingsTests.cs
git commit -m "add phase 1 settings model and migration"
```

---

### Task 2: Core key chords, layout resolver, and keymap

**Files:**
- Create: `src/KeyPeck.Core/KeyChord.cs`, `src/KeyPeck.Core/KeyResolver.cs`, `src/KeyPeck.Core/Keymap.cs`
- Create: `tests/KeyPeck.Core.Tests/KeyChordTests.cs`, `tests/KeyPeck.Core.Tests/KeyResolverTests.cs`, `tests/KeyPeck.Core.Tests/KeymapTests.cs`

**Interfaces:**
- Consumes: `ModifierKeys`, `VirtualKeys`, `AppSettings`, `GlobalAction`, `TriggerBinding`.
- Produces:
  ```csharp
  public readonly record struct KeyChord(ModifierKeys Modifiers, string Key);
  public static class KeyChordParser
  {
      public static bool TryParse(string? text, out KeyChord chord);
      public static string Format(KeyChord chord);
  }
  public interface IKeyboardLayout
  {
      bool ProducesLatinLetters { get; }
      bool TryResolveCharacter(char character, out int virtualKey, out bool requiresShift);
      bool TryResolveNamedKey(string name, out int virtualKey);
      bool TryCharacterFromVirtualKey(int virtualKey, out char character); // lowercase for letters; no modifiers
  }
  public readonly record struct ResolvedBinding(int VirtualKey, ModifierKeys RequiredModifiers);
  public static class KeyResolver
  {
      public static ResolvedBinding? Resolve(KeyChord chord, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null);
      public static bool Matches(KeyChord chord, int virtualKey, ModifierKeys modifiers, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null);
      public static bool TryMatchLabel(char labelCharacter, int virtualKey, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null);
      public static bool TryGetLabelCharacter(int virtualKey, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout, out char labelCharacter);
  }
  public enum TriggerKind { None, ShiftF, AltSemicolon, Custom }
  public sealed class Keymap
  {
      public static Keymap UsDefault { get; } // default AppSettings + US layout
      public Keymap(AppSettings settings, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null);
      public bool ProducesLatinLetters { get; }
      public IKeyboardLayout Layout { get; }
      public bool TryMatchTrigger(int virtualKey, ModifierKeys modifiers, out TriggerKind kind, out bool guarded);
      public bool MatchesGridKey(int virtualKey, ModifierKeys modifiers);
      public bool MatchesGlobalAction(GlobalAction action, int virtualKey, ModifierKeys modifiers);
      public bool MatchesFocusStart(int virtualKey, ModifierKeys modifiers); // "g"
      public bool MatchesFocusEnd(int virtualKey, ModifierKeys modifiers);   // "i"
      public bool TryGetLabelCharacter(int virtualKey, out char labelCharacter);
      public bool MatchesNudgeKey(int virtualKey, ModifierKeys modifiers, out NudgeDirection direction);
  }
  ```
- Chord syntax: modifiers `Ctrl`, `Alt`, `Shift`, `Win` separated by `+` (case-insensitive, canonical order `Ctrl+Alt+Shift+Win`), final token is one character or named key (`F1`..`F24`, `Space`, `Tab`, `Enter`, `Esc`/`Escape`, `Backspace`, `Left`, `Right`, `Up`, `Down`, `Home`, `End`, `PageUp`, `PageDown`, `Insert`, `Delete`). Unknown tokens/duplicate `+`/empty rejected. Key letters preserve entered case in `Key`; matching lowercases letters and uses explicit Shift modifier only (so `Alt+J` means Alt + letter j, no Shift; `Shift+F` means Shift + letter f, no uppercase implication).
- Resolve single-char: lowercase letter target; if active layout `!ProducesLatinLetters` and fallback provided use fallback for letters; resolve via `TryResolveCharacter`; if active fails also try fallback for punctuation; `RequiredModifiers = chord.Modifiers | (requiresShift ? Shift : None)`. Named keys resolve via layout; modifiers exact. `Matches` compares VK and `modifiers == RequiredModifiers` (AltGr never matches Alt/Ctrl). Labels ignore modifiers and map via active layout if Latin else US fallback; `TryGetLabelCharacter` maps VK via active layout to a-z, else fallback US VK A-Z → a-z.
- `Keymap` fixed action chords: j/k scroll, Alt+j/Alt+k centered scroll, Shift+h/Shift+l back/forward, Ctrl+Alt+F12 pause; focus sequence g/i; grid key `;`. Triggers from `settings.GetTriggerBindings()` resolved; trigger kind built-in ShiftF/AltSemicolon/custom. `MatchesNudgeKey`: arrow VKs always; letters h/j/k/l via label matching; reject Ctrl/Win/AltGr (Shift/Alt allowed as nudge step modifiers).
- Tests use fake layouts (`Us`, `German` where `;` needs Shift and z/y swapped, `Azerty` where a/q swapped, `Russian` with `ProducesLatinLetters=false` and US fallback): parser valid/invalid/canonical format; `Shift+F`/`Alt+;`/named `Ctrl+Alt+F12`; German `;` requires Shift; AZERTY `a` resolves QWERTY key; Russian fallback for triggers/labels; AltGr does not match Alt/Ctrl; uppercase `Alt+J` requires no Shift; label map for shifted/Alt/CapsLock; grid key/trigger/actions/nudge/custom guarded triggers; duplicate trigger resolution.

- [ ] **Step 1: Write failing tests** per cases above.
- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~KeyChordTests|FullyQualifiedName~KeyResolverTests|FullyQualifiedName~KeymapTests"`
Expected: FAIL (types missing).

- [ ] **Step 3: Implement `KeyChordParser`, `KeyResolver`, `Keymap`**

Keep allocation-free in `Resolve`/`Matches`/`TryMatchTrigger`/`TryGetLabelCharacter` after construction (precompute resolved bindings and label maps in `Keymap` constructor; no LINQ per call). `Keymap` constructor resolves all triggers/actions once.

- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~KeyChordTests|FullyQualifiedName~KeyResolverTests|FullyQualifiedName~KeymapTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/KeyChord.cs src/KeyPeck.Core/KeyResolver.cs src/KeyPeck.Core/Keymap.cs tests/KeyPeck.Core.Tests/KeyChordTests.cs tests/KeyPeck.Core.Tests/KeyResolverTests.cs tests/KeyPeck.Core.Tests/KeymapTests.cs
git commit -m "add layout-aware key chords and keymap"
```

---

### Task 3: Core context policy and detected context lists

**Files:**
- Create: `src/KeyPeck.Core/ContextPolicy.cs`, `src/KeyPeck.Core/ContextDetectors.cs`
- Create: `tests/KeyPeck.Core.Tests/ContextPolicyTests.cs`, `tests/KeyPeck.Core.Tests/ContextDetectorsTests.cs`

**Interfaces:**
- Consumes: `UserProfile`, `AppMode`.
- Produces:
  ```csharp
  public enum ContextAction { AllowAll, PassPlainKeys, AutoPaused }
  public enum ContextReason { None, GlobalPause, PerAppSkip, Elevated, Fullscreen, ScreenReader, PerAppHintsOnly, Terminal, RemoteDesktop, Ime, StickyOrFilterKeys, SafeProfile }
  public readonly record struct ContextInput(
      bool Paused,
      UserProfile Profile,
      AppMode? AppMode,
      bool AutoPauseForScreenReader,
      bool IsTerminal,
      bool IsRemoteOrVm,
      bool ImeActive,
      bool StickyOrFilterKeys,
      bool ElevatedAboveSelf,
      bool FullscreenCover,
      bool ScreenReaderRunning);
  public readonly record struct ContextDecision(ContextAction Action, ContextReason Reason, bool AllowExplicitTrigger);
  public static class ContextPolicy
  {
      public static ContextDecision Evaluate(in ContextInput input);
  }
  public static class ContextDetectors
  {
      public static bool IsTerminal(string? processName, string? windowClass);
      public static bool IsRemoteOrVm(string? processName);
      public static bool IsScreenReader(string? processName);
      public static IReadOnlyCollection<string> TerminalProcesses { get; }
      public static IReadOnlyCollection<string> TerminalWindowClasses { get; }
      public static IReadOnlyCollection<string> RemoteOrVmProcesses { get; }
      public static IReadOnlyCollection<string> ScreenReaderProcesses { get; }
  }
  ```
- Detected lists (normalized process names without .exe, case-insensitive): terminals `windowsterminal, conhost, cmd, powershell, pwsh, wt, mintty, putty, wezterm, alacritty, kitty, conemu, conemu64, hyper, tabby, wsl, wslhost`; classes `CASCADIA_HOSTING_WINDOW_CLASS, ConsoleWindowClass, mintty, PuTTY, org.wezfurlong.wezterm, Alacritty, Kitty`; remote/VM `mstsc, vmconnect, vmware, vmplayer, vmware-vmx, virtualbox, virtualboxvm, vboxheadless, qemu-system-x86_64, vncviewer, tightvnc, teamviewer, anydesk, parsec, moonlight`; screen readers `nvda, narrator, jfw, jaws, fusion, zoomtext, dolphin, supernova`.
- Precedence/rules as Global Constraints: paused → AutoPaused GlobalPause false; AppMode.Skip → AutoPaused PerAppSkip false; hard auto-pause (ElevatedAboveSelf / FullscreenCover / ScreenReaderRunning && AutoPauseForScreenReader) → AutoPaused reason false; explicit AppMode.HintsOnly → PassPlainKeys PerAppHintsOnly true; explicit AppMode.Full → AllowAll None true (overrides soft pass-through and profile; hard already handled); AppMode null → soft (IsTerminal / IsRemoteOrVm / ImeActive / StickyOrFilterKeys) → PassPlainKeys reason true (pick order: Terminal, RemoteDesktop, Ime, StickyOrFilterKeys); Profile.Safe → PassPlainKeys SafeProfile true; else AllowAll None true.
- Tests: full precedence matrix (including explicit Full/Skip overriding Safe/soft, null mode following profile), each reason value, explicit trigger flags, ScreenReaderRunning with AutoPause false falls through (null+Full → AllowAll; null+Safe → PassPlainKeys; explicit Full → AllowAll), soft reason before SafeProfile, detector normalization/case/`.exe`, null inputs, list membership for listed names/classes.

- [ ] **Step 1: Write failing tests** per cases above.
- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~ContextPolicyTests|FullyQualifiedName~ContextDetectorsTests"`
Expected: FAIL.

- [ ] **Step 3: Implement `ContextPolicy` and `ContextDetectors`** with static case-insensitive hash sets; use `AppSettings.NormalizeProcessName` semantics.
- [ ] **Step 4: Run tests and confirm pass**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~ContextPolicyTests|FullyQualifiedName~ContextDetectorsTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/ContextPolicy.cs src/KeyPeck.Core/ContextDetectors.cs tests/KeyPeck.Core.Tests/ContextPolicyTests.cs tests/KeyPeck.Core.Tests/ContextDetectorsTests.cs
git commit -m "add context policy and detectors"
```

---

### Task 4: TypingGuard worker context detection and decisions

**Files:**
- Modify: `src/KeyPeck/TypingGuard.cs`, `src/KeyPeck.Core/TypingGuardPolicy.cs`, `src/KeyPeck/Native/NativeMethods.cs`
- Create: `src/KeyPeck/ScreenReaderDetector.cs`
- Modify/Add tests: `tests/KeyPeck.Core.Tests/TypingGuardPolicyTests.cs`

**Interfaces:**
- Consumes: `ContextDetectors`, `ContextPolicy`, `ContextInput`, `ContextDecision`, `ProcessResolver`, `ProcessNames`, `Monitors`, `AppSettings`.
- Produces:
  - `FocusSnapshot` end fields: `ContextInput ContextInput = default` (keeps all prior fields/defaults; existing tests remain valid). `ContextInput` includes Paused=false from probe; hook overrides paused.
  - `TypingGuard.GetContextDecision(bool paused)`: if current foreground matches snapshot (fresh version or age ≤1500 ms) return `ContextPolicy.Evaluate(snapshot.ContextInput with { Paused = paused })`; if snapshot missing/stale/foreground mismatch, request refresh and return `new ContextDecision(ContextAction.PassPlainKeys, ContextReason.None, true)`.
  - `TypingGuard.Keymap` (Task 6 adds actual Keymap; Task 4 leaves existing typing behavior and snapshot fields ready).
  - Probe fills: foreground window class (`NativeMethods.GetClassName(foreground)`), processName (already resolved appPid), `isTerminal = ContextDetectors.IsTerminal(processName, className)`, `isRemote = ContextDetectors.IsRemoteOrVm(processName)`, `stickyOrFilter = NativeMethods.AreStickyOrFilterKeysOn()` (new P/Invoke `SystemParametersInfoW` with `SPI_GETSTICKYKEYS=0x0036`, `SPI_GETFILTERKEYS=0x0032`; SKF_STICKYKEYSON=1, FKF_FILTERKEYSON=1), `fullscreenCover = IsFullscreenCover(foreground)` (window rect contains monitor rect via `Monitors.FromWindow(foreground)`; exclude desktop/shell/own; treat minimized/zero false), `screenReaderRunning = ScreenReaderDetector.IsRunning()` (new app static/worker cache enumerates processes at most every 5 s; compares normalized names via `ContextDetectors.IsScreenReader`), `appMode = settings.GetExplicitAppMode(processName)`. Compute `ContextInput` with settings Profile/AutoPauseForScreenReader/Paused=false plus flags; set in every FocusState return path. Existing skip early-return uses `GetExplicitAppMode(processName) == Skip` (`ShouldSkipProcess`) and sets context input with AppMode=Skip.
  - `ShouldPassShortcut`/`ShouldSkipShortcut` keep existing Phase 0 semantics (IME/elevated/skip/stale). Explicit triggers rely on context decision; guarded trigger still typing-guard checked.
- Tests: Core `TypingGuardPolicyTests` add `ContextInput`/defaults? `FocusSnapshot` default ContextInput has Paused=false, Profile=Full? `default(ContextInput)` has Profile=0 (Safe!) — careful: `ContextInput` default record struct fields would be Safe if enum 0; set `ContextInput.Default`? Define `ContextInput` parameterless defaults? record struct default values cannot have initializers unless explicit constructor; avoid using `default` in tests/app. In FocusSnapshot add `ContextInput? Context` nullable or bool `HasContext`? Use `ContextInput? Context = null`. `TypingGuard.GetContextDecision` if `snapshot.Context is null` fallback PassPlainKeys/allow true. Tests for `ContextInput` values via ContextPolicy. Keep FocusSnapshot record positional fields; add `ContextInput? Context = null` at end. No new Core policy logic beyond existing; tests for `TypingGuardPolicy` still pass.
- Live Debug/JIT check: controlled WinForms terminal-like class/process or skip app shows context decision logs; Sticky/Filter query returns false normally; fullscreen simulated with borderless form covering monitor; screen reader detection false; no hook-path process enumeration. Report limitations honestly (no CJK/NativeAOT).

- [ ] **Step 1: Write focused Core tests** (if adding helper) and implement NativeMethods P/Invokes + `ScreenReaderDetector` + Probe context fields/`GetContextDecision`.
- [ ] **Step 2: Run full tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: push 427+ tests pass, 0 warnings/errors.

- [ ] **Step 3: Live Debug/JIT check** per above; kill test instances; record evidence.
- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/TypingGuard.cs src/KeyPeck/ScreenReaderDetector.cs src/KeyPeck/Native/NativeMethods.cs src/KeyPeck.Core/TypingGuardPolicy.cs tests/KeyPeck.Core.Tests/TypingGuardPolicyTests.cs
git commit -m "detect input contexts in typing guard"
```

---

### Task 5: ShortcutStateMachine keymap/context/profile/toggle integration

**Files:**
- Modify: `src/KeyPeck.Core/ShortcutStateMachine.cs`, `src/KeyPeck.Core/OverlayCapturePolicy.cs`, `src/KeyPeck.Core/TriggerPolicy.cs` (keep compatibility helpers or remove dead once unused; keep existing public API if tests rely)
- Modify/Add tests: `tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs`, `tests/KeyPeck.Core.Tests/OverlayCapturePolicyTests.cs`

**Interfaces:**
- Consumes: `Keymap`, `TriggerKind`, `ContextDecision`, `ContextAction`, `ContextReason`, `GlobalAction`, `ModifierKeys`.
- Produces:
  - `ShortcutAction` add `ContextBlocked`.
  - `ShortcutDecision` add `ContextReason BlockedReason = ContextReason.None` (at end with default).
  - `ShortcutContext` additions (default preserves Phase 0 tests):
    ```csharp
    public Keymap Keymap { get; set; } = Keymap.UsDefault;
    public ContextDecision ContextDecision { get; set; } = new(ContextAction.AllowAll, ContextReason.None, true);
    public bool ScrollKeysEnabled { get; set; } = true;
    public bool CenterScrollEnabled { get; set; } = true;
    public bool NavigationKeysEnabled { get; set; } = true;
    public bool FocusInputEnabled { get; set; } = true;
    ```
  - `OverlayCapturePolicy.Route(..., Keymap? keymap = null)` overload/optional param: keep existing rules when keymap null; when provided use `keymap.MatchesGridKey` for grid key and `keymap.TryGetLabelCharacter` for label letters (so non-US layouts' label keys and grid-key VKs route as `SuppressAndRoute`), still pass modifier/chord rules (Ctrl/Win/AltGr cancel; Shift/Alt label modifiers route; Esc/Backspace; pause).
  - State machine rules:
    - `ShortcutContext.Keymap` used for trigger matching: `TryMatchTrigger`; built-in kinds honor `HintsEnabled`/`AltTriggerEnabled`; custom always. Match triggers before normal global keys; if context decision `AutoPaused` or `!AllowExplicitTrigger`:
      - Per-app Skip: suppress trigger key + `ShortcutAction.ContextBlocked`, `BlockedReason=PerAppSkip`.
      - Elevated/Fullscreen/ScreenReader: pass trigger key through + `ContextBlocked` with reason (unless paused: paused handled earlier pass-through no block).
      - If allowed and `guarded` and `TypingGuardPass()` true → pass through; else suppress + `ShowHints`.
    - Global actions (scroll j/k, centered Alt+J/K, back/forward Shift+H/L, focus gi) only when `ContextDecision.Action == AllowAll` and corresponding toggle enabled: use `Keymap.MatchesGlobalAction`/`MatchesFocusStart`/`MatchesFocusEnd` plus existing guard semantics (`TypingGuardPass` for non-center; `UnconditionalPass` for center scroll; focus start/end typing guard; pending g rules use focus keys). Otherwise pass through (Safe/PassPlainKeys/AutoPaused).
    - Pause uses `Keymap.MatchesGlobalAction(GlobalAction.Pause...)` regardless of context; blocked reason suppressed? Pause always allowed.
    - Pending `g`: start only if focus input enabled + AllowAll + guard false; `i` focus only same; global command detection during pending g uses Keymap triggers/actions/focus keys; recognized shortcuts clear pending g without replay (continue Phase 0 behavior); ordinary keys replay `[G, current]`.
    - Repeats/suppression/latched key-ups unchanged.
  - Tests: keep existing 427 tests green; add tests for: custom triggers/guarded flag; German keymap grid key requiring Shift; Russian fallback label/trigger; Safe profile (`AllowAll` false/PassPlainKeys) disables j/k/H/L/gi/Alt+J/K but explicit triggers still work if `AllowExplicitTrigger`; per-app Full overrides soft context decision (context decision is already computed by policy; state machine trusts it); toggles disable each action; context blocked skip suppresses + reason; elevated/fullscreen passes + reason; paused passes; pending g then Shift+F still triggers hints; overlay capture with keymap grid key non-US VK and label mapping; overlay higher priority rules unchanged.

- [ ] **Step 1: Write failing tests** per added cases.
- [ ] **Step 2: Run filtered tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~ShortcutStateMachineTests|FullyQualifiedName~OverlayCapturePolicyTests"`
Expected: FAIL (new members/behavior).

- [ ] **Step 3: Implement state machine/keymap/overlay changes**

Avoid per-event allocations in hot path: resolve keymap bindings in constructor; decisions use static/precomputed records/arrays (blocked decisions can be cached per reason; replay arrays precomputed). `ShortcutStateMachine` constructor optionally takes `Keymap`? Use context.Keymap per event (property read). Keep `Keymap.UsDefault` fallback.

- [ ] **Step 4: Run full Core tests**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo`
Expected: all pass (existing + new).

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/ShortcutStateMachine.cs src/KeyPeck.Core/OverlayCapturePolicy.cs src/KeyPeck.Core/TriggerPolicy.cs tests/KeyPeck.Core.Tests/ShortcutStateMachineTests.cs tests/KeyPeck.Core.Tests/OverlayCapturePolicyTests.cs
git commit -m "route shortcuts through keymap and context policy"
```

---

### Task 6: App integration — layout adapter, context wiring, tray Skip this app, settings preservation

**Files:**
- Create: `src/KeyPeck/WindowsKeyboardLayout.cs`
- Modify: `src/KeyPeck/KeyboardHook.cs`, `src/KeyPeck/TypingGuard.cs`, `src/KeyPeck/HintController.cs`, `src/KeyPeck/OverlayManager.cs` (only if signature needed), `src/KeyPeck/App.cs`, `src/KeyPeck/TrayIcon.cs`, `src/KeyPeck/SettingsWindow.cs`, `src/KeyPeck/Native/NativeMethods.cs`
- Add tests: Core tests only if extracting pure helpers (e.g., `TraySkipPolicy`/settings mutation helper); existing app tests none.

**Interfaces:**
- Consumes: `Keymap`, `Keymap.UsDefault`, `WindowsKeyboardLayout`, `ContextDecision`, `TypingGuard.GetContextDecision`, `AppSettings.Clone/SetAppMode`, `TrayIcon.ShowWarning/ShowInfo`.
- Produces:
  - `WindowsKeyboardLayout : IKeyboardLayout` in app: static `ForThread(uint threadId)`, `ForWindow(IntPtr hwnd)`, `UsFallback`; uses `GetKeyboardLayout`, `VkKeyScanExW`, `MapVirtualKeyExW(MAPVK_VK_TO_CHAR)`, `LoadKeyboardLayoutW("00000409", KLF_NOTELLSHELL)`; `ProducesLatinLetters` = `TryResolveCharacter('a', ...)` succeeds and mapped char is Latin (cache per HKL); thread-safe caches; no per-call allocations (StringBuilder not needed).
  - `TypingGuard` publishes `Keymap? Keymap` (snapshot field or property built in Probe using current settings + layout for foreground HKL/hosted HKL; fallback US). Probe builds `new Keymap(settings, layout, WindowsKeyboardLayout.UsFallback)`; store in FocusState/FocusSnapshot or separate property; `TypingGuard.Keymap` returns snapshot map or null. Update `FocusSnapshot`? Keep app-layer FocusState includes `Keymap? Keymap`; expose `TypingGuard.Keymap`.
  - `KeyboardHook` gets `Func<ContextDecision, ...>`? Add properties: `Func<bool, ContextDecision>? GetContextDecision`, `Func<Keymap?>? GetKeymap`, `Func<AppSettings>? GetSettings` (or individual toggles + enabled trigger callbacks). UpdateContext fills `ShortcutContext` with Keymap (`GetKeymap?.Invoke() ?? _fallbackKeymap`), ContextDecision (`GetContextDecision?.Invoke(paused) ?? AllowAll`), toggles from settings, HintsEnabled/AltTriggerEnabled. Add `SetFallbackKeymap(Keymap)`. New event `ContextBlocked` (`Action<ContextReason>`) raised on `ShortcutAction.ContextBlocked`; App shows notice via TrayIcon (e.g., "KeyPeck skipped this app" / "This app is elevated" / "Fullscreen app" / "Screen reader active") once per blocked press or throttled.
  - `HintController`: receives `Func<AppSettings>` (constructor addition); in `StartHintMode` builds `Keymap` for `_foregroundHwnd` layout (`WindowsKeyboardLayout.ForWindow` + `UsFallback`) and stores `_keymap`; use `MatchesGridKey` in Scanning/Hints/Grid; use `TryGetLabelCharacter` in ProcessHintsKey/Grid/Nudge (map lowercase char to uppercase for `HintMatcher.Type`), `MatchesNudgeKey` for nudge arrows/hjkl (pass shift/alt modifiers; retain R/Enter/Space/Backspace/Esc VK handling), Backspace/Esc fixed. No layout hardcoded `VK_OEM_1`.
  - `TrayIcon`: add menu item **Skip this app** (`CmdSkipApp`, enabled when not own foreground? always item; App handler ignores own/none), event `SkipCurrentAppRequested`; add `ShowInfo(title,text)` using `NIF_INFO`/`NIIF_INFO` (check `Shell_NotifyIconW` return/log); tooltip uses currently enabled triggers/settings? Minimal: App calls `_tray.SetHintTip(string?)` or keep existing; spec Phase 1B/feedback handles tooltip; at least add Skip menu + notice.
  - `App`: create `SettingsWindow` `_baseSettings` clone preservation: update `SettingsWindow.Show`/`Save` to copy `current` (`Clone()`) and mutate only UI-managed fields (UseShiftF, UseAltSemicolon, SkipBrowsers, ExtraSkippedProcesses), preserving Profile/PerAppModes/etc; Save handler in App receives full settings; rebuild `fallbackKeymap` and call `_typingGuard?.Refresh()`/`_hook.SetFallbackKeymap` on save. Wire `KeyboardHook.GetContextDecision = paused => _typingGuard.GetContextDecision(paused)`, `GetKeymap = () => _typingGuard.Keymap`, `GetSettings = () => _settings`, `ContextBlocked += reason => _dispatcher.Post(() => _tray?.ShowInfo(...))` (or warning for skip). Implement tray Skip: foreground HWND -> get app PID via `ProcessResolver.ResolveAppProcessId` (or `GetWindowThreadProcessId` + `ProcessNames.GetName`); if own process ignore; `settings.SetAppMode(procName, AppMode.Skip)`; save atomically; update fallback keymap; `_typingGuard.Refresh()`; show notice "KeyPeck skipped <name>"; maybe keep pause state unaffected. Add `SkipCurrentAppRequested += ...`.
  - Note: elevated/fullscreen/screen-reader block hides hints; explicit trigger feedback reason mapping.
- Tests: pure settings mutation (`AppSettings.SetAppMode` covered Task 1); Keymap/fake layout covered Task 2/5. App-level live Debug/JIT check (per controller ruling): German/AZERTY layout not installed locally maybe use fake? Live use default US plus spoof/harness if possible; verify Safe vs Full settings via temporary settings.json, terminal process/class pass-through (run a console window as foreground? controlled WinForms with class override or spawn `cmd.exe` safely? Use type-to-check with controlled foreground; do not risk host), tray Skip settings write, blocked trigger notice logs, Settings save preserves new fields. Record limitations honestly.

- [ ] **Step 1: Implement `WindowsKeyboardLayout` + NativeMethods P/Invokes**
- [ ] **Step 2: Wire TypingGuard Keymap + KeyboardHook context/keymap/blocked event + App handlers**
- [ ] **Step 3: Wire HintController layout-aware labels/grid/nudge + constructor settings**
- [ ] **Step 4: Add Tray Skip this app + ShowInfo + SettingsWindow Clone preservation**
- [ ] **Step 5: Run full tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all tests pass, 0 warnings/errors.

- [ ] **Step 6: Live Debug/JIT checks** per above; kill test instances; verify temporary settings file removed/restored; record evidence.
- [ ] **Step 7: Commit**

```powershell
git add src/KeyPeck/WindowsKeyboardLayout.cs src/KeyPeck/KeyboardHook.cs src/KeyPeck/TypingGuard.cs src/KeyPeck/HintController.cs src/KeyPeck/OverlayManager.cs src/KeyPeck/App.cs src/KeyPeck/TrayIcon.cs src/KeyPeck/SettingsWindow.cs src/KeyPeck/Native/NativeMethods.cs
git commit -m "integrate keymap context policy and tray skip"
```

---

### Task 7: Docs truth pass and Phase 1A validation

**Files:**
- Modify: `README.md`, `docs/design.md`, `HANDOFF.md`, `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (status only if appropriate)

**Interfaces:**
- Consumes: Tasks 1–6.
- Produces: docs matching Phase 1A behavior; updated test counts/live notes/limitations; spec status Phase 1A implemented.

- [ ] **Step 1: Update docs**
  - New-install Safe profile; existing settings migrate Full; profile/per-action toggles/custom trigger JSON examples; custom trigger `guarded` flag; layout-aware triggers/grid/labels + Russian/US fallback; extra browser forks skipped; context precedence table (pause > per-app Skip > hard auto-pause > per-app mode > soft pass-through > profile); terminal/RDP/VM/IME/Sticky/Filter lists behavior; screen-reader auto-pause setting; per-app modes + tray Skip this app; settings read-only/preservation; blocked trigger feedback.
  - Update README How to use: Safe vs Full defaults; global shortcuts table notes profile; settings file fields; limits updated (CJK live untested, NativeAOT deferred, mixed-DPI).
  - HANDOFF: branch/commit? note Phase 1A implemented, Phase 1B/2/3 pending; test count; live verification/limits; next steps.
- [ ] **Step 2: Full verification**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all tests pass (record total), 0 warnings/errors.
Attempt `dotnet publish src/KeyPeck/KeyPeck.csproj -c Release -r win-x64 --self-contained true -o dist` only to record local toolchain limitation; do not claim NativeAOT success.

- [ ] **Step 3: Live Debug/JIT smoke**
  Verify on Debug/JIT build: Safe profile default (temporary missing settings file -> Safe; `j/k/H/L/gi/Alt+J/K` pass through; Shift+F/Alt+; work; `;` grid); existing settings file without Profile -> Full; tray Skip this app writes `PerAppModes` Skip and blocks triggers with notice; explicit trigger works in terminal/console class context (if safe to test with controlled window/class) and per-app Full overrides soft pass; settings Save preserves new fields; layout adapter uses US layout (German/AZERTY/Russian not installed locally; Core tests cover fake layouts — record that live check limitation). Clean up test instances/settings/cursor/foreground.

- [ ] **Step 4: Commit**

```powershell
git add README.md docs/design.md HANDOFF.md docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md
git commit -m "document phase 1A conflict-proofing"
```

---

## Phase 1A exit checklist

- [ ] Full tests/build green (record count).
- [ ] Safe default for new installs; existing settings migrates Full; Settings save preserves new fields.
- [ ] Layout-aware triggers/grid/labels and fallback covered by Core fake-layout tests and app adapter compiles; live non-US layouts listed as untested if unavailable.
- [ ] Context precedence/profiles/per-app modes/blocked feedback covered by Core tests and Debug/JIT live smoke.
- [ ] Tray Skip this app persists and blocks triggers with notice.
- [ ] Docs/HANDOFF accurate; no NativeAOT claims added; local settings/process cleanup done.
- [ ] Phase 1B (Settings UI/per-app picker, grid subgrid/HUD/monitor, high contrast/badge scale, onboarding/feedback polish) and Phases 2–3 remain as separate plans.
