# KeyPeck Phase 1B-2 Settings & Onboarding Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish Phase 1B: expose all Phase 1 settings in a DPI-aware, accessible Settings window with per-app mode picker/reset/about; polish tray state, first-run onboarding, About/help copy; update docs and validate.

**Architecture:** Extend Core with 3-way settings merge (`SettingsMerge.ApplyWindowEdits`), per-app mode editor helpers, running-process normalization, badge-scale parsing, and tray text helper. Rewrite `SettingsWindow` layout/controls/DPI/scroll/accessibility and wire App save through 3-way merge. Extend `TrayIcon`/`App` with paused icon state, trigger tooltip, pause/resume notice, first-run balloon/click-to-Settings, and About. Phase 2/3 (versioning/release/signing/CI/live matrix/budgets) remain separate.

**Tech Stack:** C# 12, .NET 10 LTS (`net10.0-windows`), NativeAOT `win-x64`, xUnit, GDI+ (`System.Drawing.Common 10.0.0`), raw COM UIA vtables, Win32.

**Spec:** `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (Phase 1 sections 5–6)

## Global Constraints

- Target `net10.0-windows`; NativeAOT `win-x64`; one NuGet package `System.Drawing.Common 10.0.0`; no network/telemetry/WPF/WinForms/new runtime dependency. Opening the releases page via the user's browser (`ShellExecuteW`) is allowed; the app itself makes no network calls.
- Keyboard hook callback never does file I/O, `SendInput`, UIA, process lookup, unbounded locking, or collection growth. Only read cached snapshots/keymaps, classify and post/return.
- Preserve Phase 0/1A/1B behavior and all 858 existing tests. Published `AppSettings` remains immutable: clone → mutate → save → replace reference; no in-place mutations while TypingGuard worker reads.
- Existing settings.json compatibility: missing file starts Safe; existing JSON missing Profile migrates Full. Settings UI edits all UI-managed fields; `CustomTriggers` remain JSON-editable only (no recorder) and must be preserved through UI saves/reset. `PerAppModes` 3-way merge preserves concurrent tray Skip entries while applying UI edits/removals. `ExtraSkippedProcesses` migrates into per-app `Skip` entries in the editor and is cleared on save (still accepted from old JSON at load).
- Settings window: native Win32 only, keyboard-operable (Tab/Shift+Tab, Enter save, Esc cancel), handles `WM_DPICHANGED`/`GetDpiForWindow`, fits monitor work area, vertical scrolling when scaled content exceeds available height (usable at 200% DPI/secondary monitors), controls have accessible names (buttons/checks/radios via text; edits/combos/list selected via oleacc `SetHwndPropStr`/fallback labels), Reset defaults resets UI-managed settings to new-install Safe defaults (clears per-app/ExtraSkipped, resets BadgeScale 1.0/toggles on, preserves CustomTriggers and does not touch Start-with-Windows until Save).
- Tray: tooltip reflects enabled triggers and paused state; paused icon visibly differs; hotkey pause/resume shows info notice; first-run shows one info balloon on missing settings file (after saving defaults if writable), clicking balloon opens Settings; tray About shows version + releases URL; Help/Settings copy updated for profiles, per-app modes, n/m monitor cycling, subgrid/HUD, new options (no stale "edit settings.json to switch profiles").
- Local machine lacks MSVC/Windows SDK: NativeAOT publish/live checks deferred to CI/manual; Debug/JIT live checks accepted. Never touch `dist\KeyPeck.exe` or existing PID 13888. Local git commits approved; never push without explicit approval.
- Update README/design/HANDOFF where behavior changes; plain language, no stock AI phrasing; no NativeAOT claims.

## Review Focus

- Settings window Save while tray "Skip this app"/browser toggle occurred after open: UI edits apply, concurrent `PerAppModes` entries survive, `CustomTriggers`/Profile/options preserved (Task 1 tests + Task 2 live).
- Old `ExtraSkippedProcesses` settings load into the per-app editor as `Skip`, explicit modes (Full/HintsOnly/Skip) round-trip sorted/normalized, removing an entry deletes only that app (Task 1 tests + Task 2 live).
- DPI/accessibility: moving Settings to another monitor DPI rescales/repositions, window fits work area, 200% content remains reachable via scroll, edit/combo/list controls have accessible names (Task 2 live/harness).
- Badge scale input: invalid/out-of-range handled per rules (`0.8`–`2.0` parse/validate; invalid shows validation error and keeps window open), Reset defaults returns Safe new-install settings while preserving CustomTriggers/startup checkbox state (Task 1 tests + Task 2 live).
- Tray/onboarding: tooltip shows enabled triggers/paused state; paused icon differs; first-run balloon appears once, click opens Settings; About/Help copy accurate (Task 3 live + Core tray text tests).

---

### Task 1: Core merge, per-app editor, and input helpers

**Files:**
- Modify: `src/KeyPeck.Core/SettingsMerge.cs`, `src/KeyPeck.Core/AppSettings.cs` (only if needed)
- Create: `src/KeyPeck.Core/PerAppModeEditor.cs`, `src/KeyPeck.Core/ProcessNameList.cs`, `src/KeyPeck.Core/BadgeScaleParser.cs`, `src/KeyPeck.Core/TrayPresentation.cs`
- Create tests: `tests/KeyPeck.Core.Tests/SettingsMergeTests.cs` (extend), `PerAppModeEditorTests.cs`, `ProcessNameListTests.cs`, `BadgeScaleParserTests.cs`, `TrayPresentationTests.cs`

**Interfaces:**
- Consumes: `AppSettings` (`Clone`, `Normalize`, `PerAppModes`, `ExtraSkippedProcesses`, `CustomTriggers`, `Profile`, toggles/options, `BadgeScale`, enums), `AppSettings.NormalizeProcessName`, `KeyChordParser.TryParse`.
- Produces:
  ```csharp
  public static class SettingsMerge
  {
      // Existing ApplyUiFields kept for compatibility if still used; new primary:
      public static AppSettings ApplyWindowEdits(AppSettings latest, AppSettings baseline, AppSettings edited);
  }
  // Copies UI-managed scalar fields from edited onto latest clone:
  // UseShiftF, UseAltSemicolon, SkipBrowsers, Profile, EnableScrollKeys, EnableCenterScrollKeys,
  // EnableNavigationKeys, EnableFocusInput, SubgridInNudge, BadgeScale, AutoPauseForScreenReader,
  // OnlyForeground, DebugLog, ExtraSkippedProcesses.
  // Preserves latest.CustomTriggers (JSON-only).
  // PerAppModes 3-way merge (normalized keys): for each key in union(baseline, edited, latest):
  //   normalize baseline/edited maps; if edited entry != baseline entry (incl add/remove) apply edited to merged;
  //   else keep latest entry. Then Normalize().
  public static class PerAppModeEditor
  {
      public static List<KeyValuePair<string, AppMode>> BuildEntries(AppSettings settings);
      // Union PerAppModes + ExtraSkippedProcesses mapped to Skip; explicit PerAppModes wins; normalized;
      // sorted ordinal by process name.
      public static AppSettings ApplyEntries(AppSettings settings, IEnumerable<KeyValuePair<string, AppMode>> entries);
      // Clone settings; replace PerAppModes normalized from entries (drop invalid/empty; keep explicit Full/HintsOnly/Skip);
      // clear ExtraSkippedProcesses; Normalize(); return.
  }
  public static class ProcessNameList
  {
      public static List<string> NormalizeSorted(IEnumerable<string?>? names); // distinct normalized, sorted ordinal, no empties
  }
  public static class BadgeScaleParser
  {
      public const double Min = 0.8, Max = 2.0;
      public static bool TryParse(string? text, out double value);
      // Accepts invariant/current culture decimal ("1.5"/"1,5" via current culture or invariant), trims, rejects non-numeric/NaN/Infinity;
      // accepts in-range only? Define: parses finite number; value accepted when >=Min && <=Max; out value clamped? Choose exact:
      // returns true only for finite numbers in [0.8, 2.0]; out = parsed value; false otherwise (out=1.0).
  }
  public static class TrayPresentation
  {
      public const string PausedTip = "KeyPeck - paused (Ctrl+Alt+F12)";
      public static string BuildTip(bool paused, string? triggerSummary);
      // paused => PausedTip; else summary non-empty => "KeyPeck - {summary}"; else "KeyPeck - Shift+F hints" fallback.
  }
  ```
- Tests:
  - `SettingsMerge.ApplyWindowEdits`: UI scalar changes apply; latest CustomTriggers preserved; per-app concurrent tray addition preserved when UI unchanged; UI add/modify/remove applied; UI change overrides concurrent change on same key; ExtraSkippedProcesses copied/normalized; Normalize clamps badge scale; old `ApplyUiFields` tests stay green.
  - `PerAppModeEditor`: union/sort/normalization; ExtraSkipped -> Skip; explicit PerAppModes wins; ApplyEntries clears ExtraSkipped, preserves other fields; empty entries; `.exe`/spaces/case; explicit Full/HintsOnly/Skip kept.
  - `ProcessNameList`: null/empty/garbage handling, normalization, dedupe, sort order.
  - `BadgeScaleParser`: "0.8"/"2"/"1.25" true, "1,25" (current culture) true if current culture comma? Test invariant with CultureInfo.InvariantCulture and explicit culture cases; "0.79"/"2.01"/"abc"/""/null/"NaN"/"Infinity" false; whitespace trimmed; out=1.0 on false.
  - `TrayPresentation`: paused tip exact constant; non-empty trimmed summary ("Shift+F, Alt+;") -> "KeyPeck - Shift+F, Alt+;"; null/whitespace fallback.

- [ ] **Step 1: Write failing tests** per cases.
- [ ] **Step 2: Run tests and confirm failure**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo --filter "FullyQualifiedName~SettingsMergeTests|FullyQualifiedName~PerAppModeEditorTests|FullyQualifiedName~ProcessNameListTests|FullyQualifiedName~BadgeScaleParserTests|FullyQualifiedName~TrayPresentationTests"`
Expected: FAIL.

- [ ] **Step 3: Implement Core helpers**.
- [ ] **Step 4: Run full Core tests**

Run: `dotnet test tests/KeyPeck.Core.Tests/KeyPeck.Core.Tests.csproj --nologo`
Expected: all pass.

- [ ] **Step 5: Commit**

```powershell
git add src/KeyPeck.Core/SettingsMerge.cs src/KeyPeck.Core/PerAppModeEditor.cs src/KeyPeck.Core/ProcessNameList.cs src/KeyPeck.Core/BadgeScaleParser.cs src/KeyPeck.Core/TrayPresentation.cs tests/KeyPeck.Core.Tests/SettingsMergeTests.cs tests/KeyPeck.Core.Tests/PerAppModeEditorTests.cs tests/KeyPeck.Core.Tests/ProcessNameListTests.cs tests/KeyPeck.Core.Tests/BadgeScaleParserTests.cs tests/KeyPeck.Core.Tests/TrayPresentationTests.cs
git commit -m "add settings merge per-app editor and tray helpers"
```

---

### Task 2: Settings window redesign, DPI/scroll/accessibility, and App wiring

**Files:**
- Create: `src/KeyPeck/AccessibleName.cs`, `src/KeyPeck/ProcessCatalog.cs` (or similar), `src/KeyPeck/AppVersion.cs` (version/release URL helper)
- Modify: `src/KeyPeck/SettingsWindow.cs` (rewrite layout/controls), `src/KeyPeck/App.cs` (OpenSettings 3-way merge baseline; version; startup wiring), `src/KeyPeck/Native/NativeMethods.cs` (WM_DPICHANGED, GetDpiForWindow maybe exists, ShellExecuteW, Monitor work area already via Monitors/GetMonitorInfo, oleacc SetHwndPropStr, scroll APIs if needed), `src/KeyPeck.Core/` only if a pure helper is added
- Tests: Core helpers already tested; app-layer verified live/harness.

**Interfaces:**
- Consumes: `PerAppModeEditor.BuildEntries/ApplyEntries`, `SettingsMerge.ApplyWindowEdits`, `ProcessNameList.NormalizeSorted`, `BadgeScaleParser.TryParse`, `AppSettings` fields, `StartupRegistration`, `TrayIcon`, `Monitors`.
- Produces:
  - `AccessibleName.TrySet(IntPtr hwnd, string name)`: P/Invoke oleacc `SetHwndPropStr(HWND, DWORD idObject, DWORD idChild, MSAAPROPID idProp, LPCWSTR str)` with `OBJID_CLIENT = unchecked((int)0xFFFFFFFC)`, `CHILDID_SELF = 0`, `PROPID_ACC_NAME` GUID `{0x608d3df8,0x8128,0x4aa7,{0xa4,0x28,0xf5,0x5e,0x49,0x26,0x72,0x91}}` (verify signature/GUID against oleacc headers/docs; test return HRESULT on real controls in live harness; failures logged under DebugLog, non-fatal fallback relies on adjacent labels).
  - `ProcessCatalog.RunningNames()`: enumerate `Process.GetProcesses()`, collect names, dispose Process objects, return `ProcessNameList.NormalizeSorted`; never called on hook path.
  - `AppVersion.Display`: read `AssemblyInformationalVersionAttribute` or assembly version (`typeof(App).Assembly`), return trimmed non-empty string; `ReleasesUrl = "https://github.com/NatanaelEdward/keypeck/releases"`.
  - `SettingsWindow.Show` layout/controls (native Win32; exact copy plain):
    - Window base ~620×480 logical two-column layout (left: profile/triggers/global actions/options; right: per-app modes + version/releases), resizable? fixed with vertical scroll fallback; WS_CAPTION|WS_SYSMENU|WS_VSCROLL when needed; min/fit to monitor work area; position centered/on owner monitor.
    - Controls/IDs: profile radio Safe (default new) / Full with group label "Profile" and short explanation; trigger checkboxes "Enable Shift+F (passes through while typing)", "Enable Alt+; fallback trigger"; label showing custom trigger count/chords summary (read-only; JSON-edited); global action checkboxes "Enable j/k scroll", "Enable Alt+J/K centered scroll (works while typing)", "Enable H/L back/forward", "Enable gi focus input" (enabled toggles regardless of profile, profile radios decide effective); options checkboxes "Skip web browsers (Chrome, Edge, Firefox, Brave, Opera, Vivaldi, and common forks)", "Auto-pause for screen readers", "Subgrid in nudge mode", "Only label the foreground window", "Enable debug log (KEYPECK_DEBUG also enables it)", "Start KeyPeck with Windows"; Badge scale label + EDIT (default current, pre-filled `0.8`–`2.0`) with validation; per-app section: label "Per-app modes", process COMBOBOX editable/dropdown (CBS_DROPDOWN, populated with `ProcessCatalog.RunningNames()` plus current entries; manual entry allowed), mode COMBOBOX (Full/HintsOnly/Skip; order Full/HintsOnly/Skip), "Add / Update" button, LISTBOX showing sorted entries formatted `"process — Full|HintsOnly|Skip"`, "Remove selected" button; list updates on add/remove; save reads list back via `PerAppModeEditor.ApplyEntries` (combined entries; baseline capture for 3-way merge done in App with window's initial settings).
    - Version label "KeyPeck {AppVersion.Display}" + "Releases..." button opening `AppVersion.ReleasesUrl` via `ShellExecuteW` (failure logged/validation).
    - Reset defaults button: confirm MessageBox ("Reset settings to defaults? ..."), sets Profile Safe, built-in triggers on, all action toggles on, SkipBrowsers true, AutoPauseForScreenReader true, SubgridInNudge true, OnlyForeground false, DebugLog false, BadgeScale 1.0, clears per-app list/entries; preserves CustomTriggers (not in UI) and leaves Start-with-Windows checkbox as-is (not reset).
    - Validation: BadgeScale invalid/out-of-range -> validation text "Badge scale must be a number from 0.8 to 2.0." stay open; at least one valid trigger including preserved CustomTriggers -> else "Enable at least one valid trigger (built-in or custom)." stay open; process entry normalized/empty rejected with validation text; registry error shown as before stay open.
    - DPI: initial scale from `GetDpiForSystem()` or window's monitor `GetDpiForWindow`; handle `WM_DPICHANGED` (0x02E0): update scale from `HIWORD(wParam)/96.0`, recreate font, re-layout/rescale all controls preserving current UI values (draft state), apply suggested rect clamped to monitor work area; work-area fit via `MonitorFromWindow`/`GetMonitorInfo rcWork`; vertical scroll when client-height < content-height (`WS_VSCROLL`, `WM_VSCROLL`, `WM_MOUSEWHEEL`, PageUp/PageDown/Tab focus keep control visible); accessible names via `AccessibleName.TrySet` for edit/combo/list controls; all controls have tab stops and WS_TABSTOP order left-to-right/top-to-bottom; static labels `SS_NOPREFIX`.
    - Settings values: initialize from current clone; on Save build `AppSettings` with all UI fields + `PerAppModeEditor.ApplyEntries` (preserves CustomTriggers from current) and invoke `_onSave(updated)`; existing startup registration ordering/behavior/cancellation preserved.
  - App.OpenSettings: capture `var baseline = _settings.Clone();` at Show time; save callback `updated => { var merged = SettingsMerge.ApplyWindowEdits(_settings, baseline, updated); if (!SaveSettings(merged)) return false; ApplySettings(merged); ... return true; }`; update tray skip browsers/trigger summary; preserve existing read-only/error handling.
  - SettingsSave should also update `_tray.SetTriggerSummary` (Task 3 adds API; Task 2 can store hook or call after Task 3; if Task 3 parallel not allowed—tasks sequential; Task 2 can leave call for Task 3; ensure compile).
- Live Debug/JIT harness (no host typing): call `SettingsWindow.Show` with temp settings/owner window; verify all controls exist with tab order/accessible names (call `SetHwndPropStr` return checked; maybe read via UIA/oleacc name? if feasible); simulate profile/toggles/badge scale/per-app add/remove/reset/save via window messages/clicks on isolated window; verify saved settings.json content and 3-way merge with concurrent tray entry; send `WM_DPICHANGED` with synthetic 192 DPI and suggested rect to verify rescale/fit/scroll, then close; verify Releases button shell execute path without actually opening duplicate? Can test URL constant/path or skip click; cleanup temp settings/owner, no dist/PID touch.

- [ ] **Step 1: Implement Core consumers + Settings UI/native helpers**
- [ ] **Step 2: Build/tests**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: 858+ tests pass, 0 warnings/errors.

- [ ] **Step 3: Live Debug/JIT harness checks** per above; record evidence/limitations (no real secondary monitor; synthetic DPI).
- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/SettingsWindow.cs src/KeyPeck/App.cs src/KeyPeck/Native/NativeMethods.cs src/KeyPeck/AccessibleName.cs src/KeyPeck/ProcessCatalog.cs src/KeyPeck/AppVersion.cs
git commit -m "expand settings window with profiles per-app picker and DPI support"
```

---

### Task 3: Tray state, onboarding, and About

**Files:**
- Modify: `src/KeyPeck/TrayIcon.cs`, `src/KeyPeck/App.cs`, `src/KeyPeck/SettingsWindow.cs` (help copy only if Settings help exists), `src/KeyPeck/Core`? `TrayPresentation` already Task 1; add `NativeMethods.cs` P/Invokes for GDI icon creation if needed (`CreateDIBSection`, `CreateIconIndirect`, `GetIconInfo`, `DrawIconEx`, `CreateBitmap`, `CreatePen`, `LineTo`/`MoveToEx`, `SelectObject`, `DeleteObject`, `DeleteDC`, `ImageList`?).
- Tests: Core `TrayPresentation` already Task 1; app-layer live/harness.

**Interfaces:**
- Consumes: `TrayPresentation.BuildTip`, `AppSettings.GetTriggerBindings()`, `KeyChordParser.Format`, `TrayIcon` existing balloon/events, `AppVersion` Task 2.
- Produces:
  - `TrayIcon.SetTriggerSummary(string summary)` updates `_triggerSummary` and tooltip; `SetPaused` updates tooltip + swaps icon (`hIcon` normal vs paused); `UpdateTip`/`CreateData` use `TrayPresentation.BuildTip(_paused, _triggerSummary)`.
  - Paused icon visibly differs: create lazily in TrayIcon (GDI only preferred to avoid GDI+ startup cost) or at construction from normal icon — e.g., copy/desaturate/overlay red diagonal slash into a 32×32/16×16 HICON via `GetIconInfo`/`CreateDIBSection`/`DrawIconEx`/GDI line; destroy in Dispose; fallback to normal icon if creation fails (log). Live/harness verify paused icon handle distinct from normal and `TrayIcon.SetPaused` updates NIM icon/tip; no handle leaks.
  - `TrayIcon.HandleCallback`: add `NIN_BALLOONUSERCLICK` (0x0405) -> raise `SettingsRequested` (or new event); keep right-click/double-click behavior.
  - `App`:
    - Build trigger summary from settings: join `GetTriggerBindings()` formatted chords (`KeyChordParser.Format` after parse; fallback chord text) with ", " (e.g., "Shift+F, Alt+;"); call `_tray.SetTriggerSummary(...)` at startup and in ApplySettings and after Settings save/tray toggles.
    - TogglePause: add `TogglePause(bool showNotice)`; hotkey path calls with notice (show `TrayIcon.ShowInfo("KeyPeck", _paused ? "KeyPeck paused" : "KeyPeck resumed")`), tray menu path without notice; existing ResetInputState/ClearPendingG preserved.
    - First run: before Load check `var firstRun = !File.Exists(_settingsStore.Path);` store flag; after tray creation if firstRun && !_settingsReadOnly (and maybe !openSettings? still show) show info balloon "KeyPeck is running — Shift+F or Alt+; shows hints. Right-click the tray icon for Settings."; save defaults to mark first run complete (best-effort, ignore save failure; do not overwrite if read-only); ensure one balloon per new install. Clicking balloon opens Settings via NIN_BALLOONUSERCLICK. (Existing settings file missing Profile loads Safe.)
    - Tray menu "About KeyPeck..." (`CmdAbout`): App shows MessageBox with `KeyPeck {version}\n{ReleasesUrl}\nNo network, no telemetry.`; add event `AboutRequested`.
    - Help copy: update to reference Settings UI for profile/toggles/per-app modes (instead of "edit settings.json to switch"), n/m monitor cycling (n Grid+Nudge, m Nudge alias), subgrid/HUD, OnlyForeground, high contrast/badge scale, DebugLog setting; keep concise/plain.
    - Tray menu ordering: Pause, Skip browsers, Skip this app, Settings, How to use, About, Quit.
- Live Debug/JIT checks: build tray icon in harness or real app? Avoid duplicate tray/hook interfering; harness can instantiate TrayIcon with hidden owner window, call SetTriggerSummary/SetPaused, verify tooltip text and icon handle changes/GDI count stable/dispose; call HandleCallback with NIN_BALLOONUSERCLICK -> SettingsRequested raised; App.TogglePause notice path? Test via reflection/direct if safe; first-run logic extract pure helper? If not live-run full App, verify code/unit for `TrayPresentation`; record limitations. Never touch dist/PID 13888; cleanup temp owner/tray.

- [ ] **Step 1: Implement TrayIcon tooltip/paused icon/balloon click/About + App wiring/Help copy**.
- [ ] **Step 2: Run tests/build**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all pass, 0 warnings/errors.

- [ ] **Step 3: Live Debug/JIT harness checks** per above; record evidence/limitations.
- [ ] **Step 4: Commit**

```powershell
git add src/KeyPeck/TrayIcon.cs src/KeyPeck/App.cs src/KeyPeck/Native/NativeMethods.cs src/KeyPeck/SettingsWindow.cs
git commit -m "polish tray state onboarding and about"
```

---

### Task 4: Docs and Phase 1B-2 validation

**Files:**
- Modify: `README.md`, `docs/design.md`, `HANDOFF.md`, `docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md` (status line; optionally note n/m alias if doc truth requires, but keep body design stable)

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces: docs accurate for Settings UI/controls/profile/toggles/per-app picker/reset/about/releases, tray tooltip/paused icon/pause notice, first-run balloon/click, About; updated test counts; honest limits (DPI/secondary monitor synthetic or not live, accessibility names tested via API/harness, NativeAOT/multi-monitor/high-contrast session pending).

- [ ] **Step 1: Update docs**
  - README: Settings screenshot/description updated? Screenshots exist `docs/screenshots/settings.png`; cannot easily update screenshot headless? Avoid claiming updated screenshot; note screenshot may be stale or replace if easy; keep no sensitive data. Add Settings sections: Profile Safe/Full, global actions, triggers/custom triggers (JSON), options (Skip browsers, Auto-pause screen readers, Subgrid nudge, Only foreground, Debug log, Badge scale 0.8–2.0, Start with Windows), per-app modes picker/list/reset behavior, About/releases link; tray tooltip/paused icon/first-run/About; Help copy mention n/m alias/subgrid; limits updated; test count actual.
  - docs/design.md: files/architecture (`SettingsMerge.ApplyWindowEdits`, PerAppModeEditor, ProcessNameList, BadgeScaleParser, TrayPresentation, AccessibleName, ProcessCatalog, AppVersion), Settings UI layout/DPI/scroll/accessibility/reset/merge, tray/onboarding/About behavior, verification Phase 1B-2, known limits.
  - HANDOFF.md: branch/main state, tests count, files table, behavior updates, verification/limitations, Phase 2/3 next steps, local commits approval, dist/PID note.
  - Spec status line: Phase 0+1A+1B-1+1B-2 implemented; Phase 2/3 pending.
- [ ] **Step 2: Full verification**

Run: `dotnet test KeyPeck.sln --nologo`; `dotnet build KeyPeck.sln --nologo`
Expected: all tests pass (record actual count), 0 warnings/errors.
- [ ] **Step 3: Live Debug/JIT smoke** (reuse Task 2/3 harness evidence or rerun safe subset: Settings window show/save/merge/DPI/accessible names, tray tooltip/paused icon/balloon click/About); cleanup; no NativeAOT claims; do not touch dist/PID 13888.
- [ ] **Step 4: Commit**

```powershell
git add README.md docs/design.md HANDOFF.md docs/superpowers/specs/2026-12-23-keypeck-hardening-design.md
git commit -m "document phase 1B-2 settings and onboarding"
```

---

## Phase 1B-2 exit checklist

- [ ] Full tests/build green (record count).
- [ ] Settings UI exposes Profile, triggers, per-action toggles, options (Skip browsers, Auto-pause screen reader, Subgrid nudge, Only foreground, Debug log, Badge scale, Start with Windows), per-app modes picker/list, Reset defaults, version/Releases.
- [ ] 3-way save preserves concurrent tray `PerAppModes` and JSON-only `CustomTriggers`; ExtraSkippedProcesses migrates to Skip entries.
- [ ] DPI `WM_DPICHANGED` rescale/re-layout/work-area fit/scroll; accessible names set on edit/combo/list controls.
- [ ] Tray tooltip reflects triggers/paused; paused icon visibly differs; hotkey pause/resume notice; first-run balloon (click opens Settings); About menu; Help copy accurate.
- [ ] Docs/HANDOFF accurate; no NativeAOT claims; cleanup done; Phase 2 (versioning/release/signing/distribution) and Phase 3 (live matrix/budgets) remain.
