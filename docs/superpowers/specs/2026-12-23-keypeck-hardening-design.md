# KeyPeck hardening, conflict-proofing, and trust — design

Date: 2026-12-23
Status: Phase 0 implemented on branch `keypeck-phase0`; Phase 1A (settings/profiles, layout-aware keys, context policy/detection, state-machine/overlay integration, tray Skip this app) implemented on branch `keypeck-phase1a`; Phase 1B-1 (grid subgrid/HUD/monitor cycling, high contrast/badge scale, OnlyForeground, DebugLog setting, grid fallback notice) implemented on branch `keypeck-phase1b`; Phase 1B-2 (Settings window with profiles, toggles, options, per-app picker, Reset defaults, version/Releases, DPI/scroll/accessibility; 3-way settings save merge; tray tooltip/paused icon/pause notice; first-run balloon/click-to-Settings; About/Help copy) implemented on branch `keypeck-phase1b2` (Debug/JIT verified; NativeAOT publish/live verification and measurements pending CI/Windows build tools); Phase 2 and Phase 3 pending.
Scope: option B from the research report — Phase 0 correctness + Phase 1 conflict-proofing/coverage + Phase 2 UX/trust/distribution, with the Core state-machine extraction needed to test it.

## Intent and why

KeyPeck is a lightweight Windows tray app that puts Vimium-style hints on clickable controls across the desktop, with a grid fallback. The research pass found real correctness bugs (overlay key capture can click via Ctrl+label, UWP apps are misclassified, pending `g` replays out of order, stale clicks, invisible overlay trapping input), a large conflict surface (bare global `j/k/H/L/gi`, unconditional `Alt+J/K`, US-only key codes, no escape hatches), and trust/distribution gaps (unsigned exe blocked by Smart App Control, no versioning/release automation, .NET 8 out of support).

The goal is to keep KeyPeck's edge — a ~3.4 MB NativeAOT single exe, ~14 MB idle, no runtime, no network, UIA + grid — while making it behave predictably in every common Windows context and not fight the apps or input methods people already use.

## Goals

- Fix confirmed bugs and silent-failure paths before adding features.
- Make shortcuts conflict-safe by default for new installs while preserving existing users' behavior.
- Work correctly with non-US keyboard layouts, IMEs, UWP/WinUI/Electron, terminals, RDP/VM, elevated windows, fullscreen apps, mixed-DPI multi-monitor setups, and screen readers.
- Surface failures instead of silently swallowing input; never trap the keyboard.
- Make the risky logic unit-testable and add a repeatable live test matrix.
- Ship trustworthy releases: versioning, checksums, tag-driven CI, signing path, WinGet/Scoop manifests, clear privacy/security docs.
- Stay small: no new runtime dependencies, no network in the app, no rewrite of NativeAOT/UIA vtables/GDI+ overlay.

## Non-goals

- OCR/CV/LLM target detection.
- Launcher/search/macro/plugin system/window manager features.
- Built-in auto-update or telemetry.
- macOS/Linux support.
- UIAccess unsigned builds, Windows service/driver, admin-by-default.
- Microsoft Store/MSIX packaging unless signing proves impossible.
- Full localization or a settings redesign beyond what is listed.

## Anti-goals

- A change that increases idle memory materially, adds a background polling loop, adds network calls, or makes the hook callback slower.
- A "works everywhere" claim that contradicts a documented limit.
- Per-app scripting or a large configuration surface.

## Constraints

- .NET 10 LTS (`net10.0-windows`), NativeAOT `win-x64`, single `System.Drawing.Common` NuGet package (updated to matching major version), hand-written UIA COM vtables, source-generated JSON, Win32 tray/settings/overlay, one STA UI thread, off-thread hooks/UIA/scanning, snapshot-based typing guard.
- Existing keyboard hook must never block on UIA, process lookup, file I/O, or `SendInput`.
- Public repo, plain-language docs/release notes, no personal data in screenshots, commit/push/release only with explicit approval.
- Existing settings files must keep working. Correctness and conflict-safety fixes (overlay capture, click revalidation, UWP/IME handling, UIA/hook robustness, auto-pass contexts, layout-aware triggers, extra default browser skips, screen-reader auto-pause, subgrid-in-nudge) apply to all users. The existing shortcut surface is preserved for existing users via the migrated `Full` profile; only new installs get the `Safe` profile default.

## Approaches considered

- **A. Surgical hardening only.** Fix Phase 0 bugs, .NET 10, tests. Lowest risk, but leaves the conflict surface (bare global keys, US-only layout, no skip escape hatch) and trust gaps untouched.
- **B. Hardening + conflict-proofing + trust (chosen).** Phase 0 + Phase 1 + Phase 2, plus Core state-machine extraction for testability. Keeps the architecture and footprint while addressing the goals directly.
- **C. Rewrite / parity with desktop automation suites.** New stack, CV/OCR layer, UIAccess service/installer, launcher features. Rejected: loses the lightweight edge, adds conflict/AV/trust risk, and duplicates tools like win-vind/Fluent Search/Neverclick.

## Design

### 1. Architecture: pure decision logic in KeyPeck.Core

Keep `KeyPeck` as thin Win32 adapters. Extract the risky state machines and policies into `KeyPeck.Core` so they are unit-testable without Windows:

- **Keymap / bindings model**: global actions (Hints trigger(s), ScrollDown/Up, ScrollAtCenterDown/Up, FocusInput, Back, Forward, Pause) mapped to chords. Chord = modifiers + key resolved by character under the active keyboard layout (or a special key such as F12). Grid is not a global chord: it is an overlay-only toggle (`;` inside hints/scanning, plus automatic fallback); `Safe` therefore enables the hint triggers, overlay labels/grid/nudge, and pause. Each trigger binding has a `guarded` flag: the built-in `Shift+F` trigger is guarded (typing guard applies), other triggers default to explicit/unguarded; `settings.json` may set the flag per binding. Add profiles: `Safe` (hint triggers, overlay/grid/nudge, pause) and `Full` (today's bindings incl. bare `j/k/H/L/gi` and `Alt+J/K`). Custom bindings live in `settings.json`; parsing/validation/migration in Core.
- **KeyResolver**: resolve trigger/grid/label keys against the foreground thread's active HKL using `VkKeyScanExW`/`ToUnicodeEx`. Character match first; when the active layout produces no Latin letters (e.g. Russian, Arabic, CJK), trigger chords, grid key, labels, and label modifier chords (Shift/Alt) fall back to US physical key positions, so KeyPeck stays usable without switching layouts. Handles AltGr (Ctrl+Alt) as a distinct state, CapsLock, and required Shift for punctuation like `;` on QWERTZ/AZERTY. No hardcoded `VK_OEM_1` in policy.
- **ContextPolicy**: pure decision from inputs (foreground process name/class, typing snapshot, IME active, elevated relative to KeyPeck's own integrity level, fullscreen, screen reader running, Sticky/Filter Keys on, per-app mode, paused). Outputs one of `AllowAll`, `PassPlainKeys` (allow explicit trigger/grid/pause only), `AutoPaused` (pause hotkey only). Terminal/console classes and RDP/VM processes => `PassPlainKeys`; IME active or Sticky/Filter Keys => `PassPlainKeys`; screen reader running => `AutoPaused` unless `AutoPauseForScreenReader` is off; elevated (foreground token integrity higher than KeyPeck's own, or protected process) or fullscreen game cover => `AutoPaused` (with toast reason where useful). If KeyPeck is running elevated, only windows above KeyPeck's integrity level auto-pause; same/lower-integrity elevated windows are reachable. Per-app mode: `Full`, `HintsOnly` (explicit triggers/grid/pause only), `Skip` (block all including explicit triggers). Precedence, highest first: (1) global pause; (2) per-app `Skip`; (3) hard auto-pause (elevated-above-KeyPeck, exclusive fullscreen cover, screen reader when setting is on) — cannot be overridden by per-app `Full`; (4) per-app `Full`/`HintsOnly`; (5) soft context pass-through (terminal/RDP/VM/IME/Sticky/Filter) — per-app `Full` overrides it, per-app `HintsOnly` matches it; (6) active profile.
- **ShortcutStateMachine**: owns modifier tracking from hook events (not `GetAsyncKeyState`), pressed/suppressed key sets (fixed-size/bitmask to stay allocation-free), pending `g` (ordering, timeout, focus/guard/pause checks, replay queued off-hook), repeat handling, overlay/nudge key routing rules (modifier/chord escape rules, Ctrl/Win/Alt+Tab cancellation). Emits actions; the hook only classifies and posts.
- **HintSessionState**: scan → hints → grid → nudge transitions, generation/active flags, timeout/cancel/foreground-change rules, modifier-aware label routing, subgrid/nudge state. Pure with injectable clock; app code renders/executes.
- Remove dead/duplicated policy: wire or delete `FocusBlurPolicy.ChooseTarget`; share editable-document, modifier-check, Explorer-class, and UIA condition helpers.

Keep the UIA vtable layer as-is; add only `IUIAutomation2` timeout methods and a client facade used by scanner/typing guard.

### 2. Safe defaults, profiles, and existing-user migration

- New installs default to **Safe** profile: `Shift+F` and `Alt+;` triggers (both enabled, layout-aware), overlay grid/nudge via `;` or automatic fallback, label clicks/right-click/single-click, `Ctrl+Alt+F12` pause. Global `j/k/H/L/gi` and `Alt+J/K` are off until the user selects **Full** or enables them individually.
- Existing `settings.json` without a profile field migrates to **Full** (today's shortcut surface) with no shortcut loss. Correctness and conflict-safety fixes listed in Constraints still apply to migrated users.
- Settings exposes profile selection and per-action enable toggles for the global Vim keys and `Alt+J/K`; trigger enable toggles remain. Custom chords are supported in `settings.json` (documented presets/templates) but no chord-recorder UI in this pass.
- Only Shift+F is typing-guarded; explicit trigger chords always work unless the app is `Skip`/auto-paused. `Skip` blocks every shortcut including explicit triggers (resolves the current README/design contradiction) and shows a brief tray/toast notice when an explicit trigger is pressed there.
- Default browser skip list stays, with extra common Chromium/Firefox forks added (`chromium`, `arc`, `zen`, `floorp`, `librewolf`, `waterfox`, `thorium`); toggle still covers all.

### 3. Overlay, input capture, and session correctness

- **Capture contract**: while hints/grid/nudge are open, only keys belonging to the active mode are suppressed. Modifier/chord combinations (`Ctrl+*`, `Win+*`, `Alt+Tab`, `Win+Tab`, `Win+Ctrl+Arrow`, media keys, AltGr) cancel the session and pass through to the app unchanged. Unrecognized plain keys during scan cancel the scan instead of being swallowed; show a small "Scanning…" or status state only if needed to keep feedback clear (no long invisible capture).
- **Overlay failure**: check `CreateWindowExW`, DC/DIB creation, `UpdateLayeredWindow`, and bitmap/draw results; any failure cancels the session and clears active state. Scan completion must verify the foreground HWND/generation is still current before showing hints. Cancel on mouse wheel (`WM_MOUSEWHEEL`/`WM_MOUSEHWHEEL`) in addition to mouse buttons; foreground-change cancellation stays event-driven/polled at ≤150 ms.
- **Stale clicks**: before any click/`gi`/pattern action, verify modifier release (same 800 ms rule, including `gi`), foreground HWND, and hit-test at the point still resolving to the expected window/element where available (compare cached runtime ID/bounds for pattern actions; top-level + element bounds/name check for coordinate clicks). Abort rather than click if changed.
- **Typing guard**: UWP `ApplicationFrameWindow` maps to the real app PID from the UIA root/content element for focus checks and Escape blur; IME active => pass plain keys; abandoned worker checks before blur/set-focus; fix lazy fallback refresh claim by implementing a real low-frequency fallback only when WinEvent hooks fail; Alt+J/K reads fresh-enough snapshot without requiring exact version match on unrelated focus events; focus-event bursts don't count as worker hangs; clear pending `g` on any pause path and foreground change.
- **Hooks**: move debug logging to an async queue/worker; replay off-hook; track modifiers from events with resync after lifecycle events; reinstall hooks on unlock/resume/display change and show clear tray/tooltip/status if install fails; fix mouse hook dispose race; suppress key-up leak for held keys started before overlay.
- **Grid**: keep the current flat ≤196-cell grid and immediate nudge after cell selection. Add a single in-nudge 3×3 subgrid overlay inside the selected cell (not recursive to further levels): arrow/hjkl move 10/50/1 px as today, typing one of the 9 sub-labels snaps the pointer to that sub-cell and stays in nudge mode. Setting name is `SubgridInNudge` (on by default for all users). Nudge shows a small HUD (crosshair + current cell); `M` cycles the active monitor on multi-monitor setups. Grid covers the chosen monitor (foreground monitor first).
- **Accessibility**: detect high contrast (`SPI_GETHIGHCONTRAST`) and adapt overlay colors from system colors; badge scale setting (e.g. 0.8×–2×); keep overlays no-activate/tool/click-through; verify `WM_MOUSEACTIVATE` returns `MA_NOACTIVATE`; avoid claiming UIA screen-reader announcements initially (optional later).

### 4. UIA robustness and coverage

- Create `CUIAutomation8` as `IUIAutomation2` with 1–3 s `ConnectionTimeout`/`TransactionTimeout`, fall back to `CUIAutomation` if QI fails. Quarantine HWNDs that time out for 1–5 min and skip them; cap/avoid leaking abandoned scan threads. Add timeouts/caps to `gi` and pattern-action threads as well.
- Cache built conditions and keep `FindAllBuildCache` + `AutomationElementMode_None`; avoid capping only after a full descendant cache where avoidable (per-window subtree/caps).
- Chromium/Electron/WebView2: if a window's tree is empty, retry once on the worker after a short delay / `ElementFromHandle`; never require browser flags.
- UWP/ApplicationFrameHost: resolve real app PID/process name for skip/per-app rules and typing checks; test Settings, Calculator, Photos.
- Occlusion: keep top-level check; count own-process windows (Settings/Help) as occluders but never as targets; where cheap, reject points covered by a different child/window via `WindowFromPoint`/`UIA ElementFromPoint`.
- Foreground-only setting ("Only label the foreground window", default off to preserve today's behavior).
- Unify docs: explicit skip semantics, "No accessible controls here — grid mode" status when timeout/zero targets falls back to grid.

### 5. Settings, per-app modes, startup

- Add `Profile`, per-action enabled flags/custom bindings (each trigger binding has `guarded`), `PerAppModes` (`Full`/`HintsOnly`/`Skip`), `SubgridInNudge` (on), `BadgeScale`, `AutoPauseForScreenReader` (on), `OnlyForeground` (off; the only foreground-scope setting — no separate `HintScope` field), `DebugLog` (off; mirrors env var). Keep `ExtraSkippedProcesses` compatibility by mapping to `Skip`.
- Settings window: handle `WM_DPICHANGED` and fit work area; usable at 200% and on secondary monitors. Add accessible names to controls, profile selector, checkboxes for shortcuts/options, per-app mode list with a picker of running processes (plus manual entry, normalized/validated), "Reset to defaults", and version/About link. Keep native Win32 + keyboard nav.
- Per-app "Skip this app" tray action for the foreground process; pause remains global. Tray tooltip reflects enabled triggers and paused state; paused icon visibly differs; first-run balloon with quick start and Start with Windows option.
- Settings persistence: distinguish corrupt JSON (backup `.corrupt`) from transient I/O/access errors (don't silently reset/overwrite; keep old file and show error); flush temp file before replace; do not serialize computed `HasEnabledTrigger`; only change Run key after settings save succeeds.
- Startup registration: `IsEnabled` verifies the Run value points at the current exe path; rewrite stale path on save/startup; surface registry errors; if moved exe is running, show clear message including running instance version.
- Tray/icon: retry initial `NIM_ADD` (keep `TaskbarCreated` handler), show hook/settings failure feedback, add About/version, Skip this app, Restart as administrator (optional explicit action with UIPI caveat), open releases page (manual update check without app network).

### 6. Feedback and onboarding

- Status feedback for: paused/resumed (tray tooltip + icon; optional tray balloon on hotkey pause), "No accessible controls — grid mode" on scan timeout/empty, skipped app trigger blocked, elevated/fullscreen auto-paused reason, hook install failure, scan failure.
- First run: one tray balloon explaining Shift+F / Alt+; / tray + a Settings checkbox for Start with Windows; open Settings from balloon or tray.

### 7. Packaging, versioning, trust, distribution

- Project files: explicit `Version`/`FileVersion`/`InformationalVersion` driven from one property/CI input; `--version` prints version; Settings About shows it. Target `net10.0-windows` and matching `System.Drawing.Common`; update test packages; add lock file/`global.json` pin and Dependabot.
- CI: least-privilege permissions, pinned action SHAs where practical, run tests + NativeAOT publish + smoke check (`--version`, settings window creation), tag-triggered release workflow that builds with tag version, generates `SHA256SUMS.txt`, attaches GitHub artifact attestation/provenance, and creates the GitHub release with notes. Signing steps wired but gated on secrets (SignPath Foundation first choice; Azure Artifact Signing/OV fallback); document unsigned Smart App Control limit until signed.
- Docs/repo hygiene: `SECURITY.md` (private disclosure), privacy statement (no network/telemetry/key logging; debug log contents), install/SmartScreen/Smart App Control/uninstall instructions, `CHANGELOG.md`, `CONTRIBUTING.md`, issue template asking app/Windows/DPI/layout/debug log, troubleshooting section for Sticky Keys/Filter Keys, README updated for new defaults/profiles/per-app modes/limits, short demo GIF.
- Distribution: WinGet portable manifest + Scoop Extras manifest (versioned URL + SHA256); update docs with both. No in-app network.

### 8. Testing, budgets, documentation

- Core tests for: KeyResolver layouts/AltGr/CapsLock/IME flags, ContextPolicy matrix, ShortcutStateMachine (modifiers, repeats, held keys, pending `g` ordering/timeout/pause/foreground, overlay chord cancellation, nudge routing), HintSessionState (scan/hints/grid/nudge/timeout/foreground races), settings migration/IO/corruption, per-app modes, profiles, grid/subgrid layout and badge placement.
- App-layer seams: injectable clock/native facade for state machines; testable scanner filter/occlusion logic; testable overlay failure detection; startup registration abstraction.
- Repo-hosted live test scripts (`tools/` or `tests/live/`) for the interactive matrix: Notepad, Explorer, Settings/Calculator (UWP), Edge/Chrome/Electron, Terminal, VS Code, Office/Word/Excel, elevated Notepad, canvas/borderless game; layouts US/German/French/Dvorak/Russian + CJK IME; mixed-DPI multi-monitor/negative coords/portrait; high contrast; Narrator; lock/unlock/resume; hung-provider simulation; key soak test.
- Performance/memory budgets re-baselined after .NET 10: idle, hints open, after close, handle counts across 100 sessions, launch-to-hook time, render timings, typing latency p99; keep README/design tables in sync with actual measurements. Remove debug-build numbers.
- Fix every documentation inaccuracy found in the audit (fallback probe, pending `g`, modifier wait, Escape blur, `.corrupt`, debug logging, taskbar order, grid label length, Alt+; vs skip, memory table, live-property wording, clean working tree).

## Phased delivery

1. **Phase 0 — Correctness & foundations:** .NET 10, Core extractions (ShortcutStateMachine, HintSessionState, KeyResolver, ContextPolicy), overlay capture rules/failure checks, pending `g`/click revalidation, UWP PID/IME/typing-guard fixes, hook hygiene/recovery, MouseHook race, settings/startup correctness, `IUIAutomation2` timeouts/quarantine, wheel cancel, tests. No new user-facing defaults yet except bug fixes.
2. **Phase 1 — Conflict-proofing & coverage:** settings model additions + migration (Safe default for new installs, Full for existing), profile/per-key toggles/custom bindings, layout-aware triggers/labels, per-app modes + tray skip + process picker, auto-pass contexts (terminals/RDP/VM/elevated/fullscreen/IME/Sticky/Filter/screen reader), foreground-only option, grid subgrid/HUD/monitor picker, high contrast/badge scale, settings DPI/a11y, feedback/toasts/first-run, docs truth pass.
3. **Phase 2 — Trust/distribution:** versioning/`--version`, release CI + checksums/attestation, signing wiring/docs, WinGet/Scoop manifests, SECURITY/CONTRIBUTING/CHANGELOG/issue template/privacy, README refresh/demo GIF.
4. **Phase 3 — Verification & polish:** repo-hosted live script suite, performance/memory baseline and budgets, soak/matrix pass, final docs and release candidate checks.

Each phase must keep the existing suite + new Core tests green and include a live check on the NativeAOT exe for behavior it changes.

## Calls made in this design

- New installs start in Safe profile; existing settings migrate to Full. Correctness/conflict-safety fixes (overlay capture, click revalidation, UWP/IME, UIA/hook robustness, auto-pass contexts, layout-aware keys, extra browser skips, screen-reader auto-pause, subgrid) apply to all users; profile defaults are the only new-vs-existing split. (User can change in Settings.)
- Skip blocks every trigger including explicit `Alt+;`; explicit triggers bypass typing guard/IME/terminal/RDP, but not `Skip`, hard auto-pause, or global pause.
- Context precedence: global pause > per-app Skip > hard auto-pause (elevated above KeyPeck's IL, exclusive fullscreen, screen reader when enabled) > per-app mode (Full overrides soft pass-through) > soft pass-through (terminal/RDP/VM/IME/Sticky/Filter) > profile.
- Elevation is relative to KeyPeck's own integrity level; running KeyPeck as administrator reaches same/lower-IL elevated windows, higher-IL windows still auto-pause.
- Grid is overlay-only (no global grid chord). Flat grid + immediate nudge stays; a single 3×3 `SubgridInNudge` snaps within nudge via typed 1-char labels; no change to existing nudge keys.
- Layouts with no Latin output fall back to US physical positions for triggers, grid key, labels, and label modifier chords.
- Custom trigger bindings carry a `guarded` flag in `settings.json` (built-in `Shift+F` guarded by default; custom triggers unguarded by default). Custom key chords are JSON-editable only in this pass; no key-recorder UI.
- Auto-pause for screen readers defaults on with an override; elevated/fullscreen keys pass through with feedback instead of capture; `OnlyForeground` is the single hint-scope setting.
- No in-app update check/network; "Check for updates" opens the releases page. Signing is CI-ready but activation depends on an external account.
- No in-app update check/network; "Check for updates" opens the releases page. Signing is CI-ready but activation depends on an external account.
- UIAccess and OCR are out of scope; "Restart as administrator" is an explicit tray action, not a default.

## What is left to the builder

- Exact internal class/method names and file layout inside Core/app; how to inject clock/native facade cleanly.
- Exact UI layout/copy for Settings and toasts; native control details, tab order, accessible-name wiring.
- Exact terminal/RDP/VM/browser/screen-reader process/class lists and fullscreen detection heuristic; exact quarantine duration/timeout values within stated ranges.
- Visual design of subgrid/HUD/high-contrast palette/badge scale steps.
- Which hook lifecycle messages to subscribe to beyond session/power/display; how to expose hook health in tray.
- CI signing provider integration details once an account is chosen; exact manifest template contents.
- Test fixture choices and live-script structure; how to drive UWP/Electron/elevated apps in live tests.
- How existing settings map when fields conflict (e.g., old mutable skip list entries also present in new per-app modes).

## Known risks

- Mixed-DPI, UWP, Chromium/Electron, IME, and fullscreen behavior vary by Windows build; must be validated on a clean interactive Win11 VM, not just CI.
- Auto-context detection can misclassify a terminal/IDE/screen reader; every auto-pause/skip must have a visible reason and override, and explicit triggers must still work where safe.
- Extracting state machines is a meaningful refactor; phase it with tests and preserve behavior before adding Safe defaults.
- Signing provider eligibility/cost is external; unsigned builds remain blocked on Smart App Control machines until signing is live.
