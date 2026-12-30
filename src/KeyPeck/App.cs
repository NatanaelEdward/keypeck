using System.Runtime.InteropServices;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class App : IDisposable
{
    public const uint WmShowSettings = NativeMethods.WM_APP + 3;
    private const string HiddenClassName = "KeyPeckHidden";
    private const long ContextBlockedNoticeThrottleMs = 2000;
    private const long StatusNoticeThrottleMs = 2000;
    private static readonly NativeMethods.WndProc WindowProcDelegate = HiddenWndProc;
    private static App? _instance;
    private static bool _classRegistered;

    private readonly UiDispatcher _dispatcher = new();
    private IntPtr _hwnd;
    private uint _taskbarCreatedMessage;
    private SettingsStore _settingsStore = null!;
    private volatile AppSettings _settings = new();
    private Keymap _fallbackKeymap = Keymap.UsDefault;
    private TrayIcon? _tray;
    private KeyboardHook? _hook;
    private ActionExecutor? _executor;
    private HintController? _controller;
    private OverlayManager? _overlays;
    private MouseHook? _mouseHook;
    private TypingGuard? _typingGuard;
    private bool _paused;
    private bool _settingsReadOnly;
    private bool _settingsCorruptBackupFailed;
    private bool _firstRunPending;
    private bool _shuttingDown;
    private bool _sessionNotificationRegistered;
    private ContextReason _lastBlockedNoticeReason;
    private long _lastBlockedNoticeTicks;
    private string? _lastStatusNotice;
    private long _lastStatusNoticeTicks;

    public int Run(bool openSettings = false)
    {
        _instance = this;
        EnsureClassRegistered();
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            HiddenClassName,
            "KeyPeck",
            0,
            0,
            0,
            0,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            return 1;
        }

        _sessionNotificationRegistered = NativeMethods.WTSRegisterSessionNotification(_hwnd, NativeMethods.NOTIFY_FOR_THIS_SESSION);
        var sessionError = _sessionNotificationRegistered ? 0 : Marshal.GetLastWin32Error();
        _dispatcher.Attach(_hwnd);
        _settingsStore = new SettingsStore(SettingsStore.GetDefaultPath());
        var settingsFileMissing = !File.Exists(_settingsStore.Path);
        Exception? settingsLoadError = null;
        var corruptRecovered = false;
        var corruptBackupFailed = false;
        try
        {
            _settings = _settingsStore.Load(out corruptRecovered, out corruptBackupFailed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _settings = new AppSettings { Profile = UserProfile.Safe };
            _settingsReadOnly = true;
            settingsLoadError = ex;
        }

        if (corruptBackupFailed)
        {
            _settingsReadOnly = true;
            _settingsCorruptBackupFailed = true;
        }

        var firstRun = settingsFileMissing && !_settingsReadOnly && !corruptRecovered;
        DebugLog.SetEnabled(_settings.DebugLog);
        DebugLog.Write($"Session notification registered={_sessionNotificationRegistered} error={sessionError}");
        if (settingsLoadError != null)
        {
            DebugLog.Write($"Settings load failed; running with Safe defaults read-only: {settingsLoadError.GetType().Name}");
        }
        else if (corruptRecovered)
        {
            DebugLog.Write($"Settings corrupt recovery backupFailed={corruptBackupFailed}");
        }
        _fallbackKeymap = CreateFallbackKeymap(_settings);
        _typingGuard = new TypingGuard(() => _settings);
        var scanner = new UiaScanner(() => _settings);
        _executor = new ActionExecutor
        {
            ScrollAllowed = IsScrollAllowed,
        };
        _overlays = new OverlayManager();
        _mouseHook = new MouseHook();
        _controller = new HintController(_dispatcher, _hwnd, scanner, _executor, _overlays, _mouseHook, () => _settings);
        _controller.StatusNotice += msg => _dispatcher.Post(() => ShowStatusNotice(msg));
        _controller.GetContextVersion = () => _typingGuard.Version;
        _controller.GetContextDecision = paused => _typingGuard.GetContextDecision(paused);

        _hook = new KeyboardHook
        {
            IsPaused = () => _controller?.IsPaused ?? true,
            IsOverlayMode = () => _controller?.Mode ?? OverlayMode.None,
            ShouldPassShortcutKeys = _typingGuard.ShouldPassShortcut,
            ShouldPassUnconditionalShortcut = _typingGuard.ShouldSkipShortcut,
            EscapePressed = _typingGuard.HandleEscape,
            ShiftFEnabled = () => _settings.UseShiftF,
            AltSemicolonEnabled = () => _settings.UseAltSemicolon,
            GetContextDecision = paused => _typingGuard.GetContextDecision(paused),
            GetKeymap = () => _typingGuard.Keymap,
            GetSettings = () => _settings,
        };
        _hook.SetFallbackKeymap(_fallbackKeymap);
        _hook.ShiftFTriggered += RequestHintFromHook;
        _hook.AltSemicolonTriggered += RequestHintFromHook;
        _hook.CustomTriggered += RequestHintFromHook;
        _hook.PauseHotkeyTriggered += () => _dispatcher.Post(() => TogglePause(true));
        _hook.CancelRequested += () => _controller?.RequestCancel();
        _hook.OverlayKeyDown += (vk, shift, alt) => _controller?.HandleHookKey(vk, shift, alt);
        _hook.ContextBlocked += reason => _dispatcher.Post(() => ShowContextBlocked(reason));
        _hook.HookFailed += OnHookFailed;
        _controller.ForegroundChanged = OnForegroundChanged;
        _typingGuard.ForegroundChanged = OnForegroundChanged;
        _hook.ScrollDown += origin => _controller?.RequestScroll(true, false, origin);
        _hook.ScrollUp += origin => _controller?.RequestScroll(false, false, origin);
        _hook.ScrollCentered += (down, origin) => _controller?.RequestScroll(down, true, origin);
        _hook.GoBack += origin => _controller?.RequestNavigate(true, origin, _typingGuard?.Version ?? 0);
        _hook.GoForward += origin => _controller?.RequestNavigate(false, origin, _typingGuard?.Version ?? 0);
        _hook.FocusInput += origin => _controller?.RequestFocusInput(origin, _typingGuard?.Version ?? 0);
        _hook.Start();

        _tray = new TrayIcon(_hwnd);
        _tray.SetTriggerSummary(BuildTriggerSummary(_settings));
        _tray.SetSkipBrowsers(_settings.SkipBrowsers);
        _tray.PauseToggled += TogglePause;
        _tray.SkipBrowsersToggled += OnSkipBrowsersToggled;
        _tray.SkipCurrentAppRequested += OnSkipCurrentApp;
        _tray.SettingsRequested += OpenSettings;
        _tray.HelpRequested += ShowHelp;
        _tray.AboutRequested += ShowAbout;
        _tray.QuitRequested += () => NativeMethods.PostQuitMessage(0);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        if (_settingsReadOnly)
        {
            var readOnlyMessage = _settingsCorruptBackupFailed
                ? "KeyPeck found damaged settings.json but could not back it up to settings.json.corrupt, so it is running with Safe defaults read-only and will not overwrite the file. Fix the file or its folder permissions, then restart KeyPeck."
                : "KeyPeck could not read settings.json, so it is running with default settings and will not save changes. Fix or remove the file, then restart KeyPeck.";
            NativeMethods.MessageBoxW(
                _hwnd,
                readOnlyMessage,
                "KeyPeck",
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_SETFOREGROUND);
        }
        else if (corruptRecovered)
        {
            NativeMethods.MessageBoxW(
                _hwnd,
                "KeyPeck found damaged settings.json and restored Safe defaults. The damaged file was kept as settings.json.corrupt. " +
                "The damaged file will not be replaced until you save from Settings.",
                "KeyPeck",
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_SETFOREGROUND);
        }

        if (firstRun)
        {
            _firstRunPending = true;
            TryShowPendingFirstRun();
        }

        if (openSettings)
        {
            OpenSettings();
        }

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            var settingsHwnd = SettingsWindow.Handle;
            if (settingsHwnd != IntPtr.Zero
                && (message.hwnd == settingsHwnd || NativeMethods.IsChild(settingsHwnd, message.hwnd)))
            {
                if (message.message == (uint)NativeMethods.WM_KEYDOWN
                    && SettingsWindow.HandlePageKey((int)message.wParam.ToInt64()))
                {
                    continue;
                }

                if (NativeMethods.IsDialogMessageW(settingsHwnd, ref message))
                {
                    continue;
                }
            }

            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }

        Dispose();
        return 0;
    }

    public void Dispose()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _hook?.Dispose();
        _hook = null;
        _executor?.InvalidateScroll();
        _executor = null;
        _typingGuard?.Dispose();
        _typingGuard = null;
        _controller?.Dispose();
        _controller = null;
        _overlays?.Dispose();
        _overlays = null;
        _mouseHook?.Dispose();
        _mouseHook = null;
        _tray?.Dispose();
        _tray = null;
        if (_hwnd != IntPtr.Zero)
        {
            if (_sessionNotificationRegistered)
            {
                NativeMethods.WTSUnRegisterSessionNotification(_hwnd);
                _sessionNotificationRegistered = false;
            }

            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        if (ReferenceEquals(_instance, this))
        {
            _instance = null;
        }

        DebugLog.Shutdown();
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProcDelegate),
            hInstance = NativeMethods.GetModuleHandleW(null),
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = HiddenClassName,
        };
        NativeMethods.RegisterClassExW(ref wc);
        _classRegistered = true;
    }

    private static IntPtr HiddenWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var app = _instance;
        if (app != null)
        {
            if (msg == UiDispatcher.WmDispatch)
            {
                app._dispatcher.Drain();
                return IntPtr.Zero;
            }

            if (msg == WmShowSettings)
            {
                app.OpenSettings();
                return IntPtr.Zero;
            }

            if (msg == TrayIcon.WmTrayIcon)
            {
                app._tray?.HandleCallback(lParam);
                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WM_TIMER && wParam.ToInt64() == 1)
            {
                app._controller?.OnForegroundTimer();
                return IntPtr.Zero;
            }

            if (app._taskbarCreatedMessage != 0 && msg == app._taskbarCreatedMessage)
            {
                app._tray?.HandleTaskbarCreated();
                app.TryShowPendingFirstRun();
                return IntPtr.Zero;
            }

            if (!app._shuttingDown && msg == NativeMethods.WM_SETTINGCHANGE)
            {
                app._typingGuard?.Refresh();
                return IntPtr.Zero;
            }

            if (!app._shuttingDown && LifecyclePolicy.IsResume((int)msg, wParam.ToInt64()))
            {
                app.OnResumed(msg);
                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WM_CLOSE)
            {
                NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WM_DESTROY)
            {
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;
            }
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void OnResumed(uint message)
    {
        DebugLog.Write($"Resumed from lifecycle message=0x{message:X}; reinstalling hook");
        _executor?.InvalidateScroll();
        _hook?.Reinstall();
        _hook?.ResetInputState();
        _typingGuard?.Refresh();
    }

    private void OnForegroundChanged()
    {
        _executor?.InvalidateScroll();
        _hook?.ResetInputState();
    }

    private void RequestHintFromHook(IntPtr origin)
    {
        _controller?.RequestHintMode(origin, _typingGuard?.Version ?? 0);
    }

    private bool IsScrollAllowed(IntPtr origin, bool center)
    {
        if (_controller == null || _controller.IsPaused || _controller.IsActive)
        {
            return false;
        }

        if (origin == IntPtr.Zero || NativeMethods.GetForegroundWindow() != origin)
        {
            return false;
        }

        var typingGuard = _typingGuard;
        if (typingGuard == null
            || typingGuard.GetContextDecision(false).Action != ContextAction.AllowAll)
        {
            return false;
        }

        return center
            ? _settings.EnableCenterScrollKeys && !typingGuard.ShouldSkipShortcut()
            : _settings.EnableScrollKeys && !typingGuard.ShouldPassShortcut();
    }

    private void OnHookFailed()
    {
        _dispatcher.Post(ShowHookWarning);
    }

    private void ShowHookWarning()
    {
        if (_shuttingDown)
        {
            return;
        }

        DebugLog.Write("Keyboard hook unavailable; showing tray warning");
        _tray?.ShowWarning(
            "KeyPeck",
            "Keyboard hook could not be installed. KeyPeck shortcuts are unavailable until it recovers.");
    }

    private void TogglePause() => TogglePause(false);

    private void TogglePause(bool showNotice)
    {
        if (_controller == null)
        {
            return;
        }

        _controller.TogglePause();
        _executor?.InvalidateScroll();
        _hook?.ClearPendingG();
        _paused = _controller.IsPaused;
        _tray?.SetPaused(_paused);
        if (showNotice)
        {
            _tray?.ShowInfo("KeyPeck", _paused ? "KeyPeck paused" : "KeyPeck resumed");
        }
    }

    private void OnSkipBrowsersToggled(bool skipBrowsers)
    {
        if (_settings.SkipBrowsers == skipBrowsers)
        {
            return;
        }

        var updated = _settings.Clone();
        updated.SkipBrowsers = skipBrowsers;
        if (!SaveSettings(updated))
        {
            _tray?.SetSkipBrowsers(_settings.SkipBrowsers);
            return;
        }

        ApplySettings(updated);
    }

    private void OnSkipCurrentApp(IntPtr target)
    {
        if (target == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(target, out var framePid);
        if (framePid == 0 || framePid == Environment.ProcessId)
        {
            return;
        }

        var appPid = ProcessResolver.ResolveAppProcessId(target, (int)framePid);
        if (appPid <= 0 || appPid == Environment.ProcessId)
        {
            return;
        }

        var processName = ProcessNames.GetName(appPid);
        if (processName.Length == 0)
        {
            DebugLog.Write($"Skip this app ignored: unknown process pid={appPid} framePid={framePid}");
            return;
        }

        var updated = _settings.Clone();
        updated.SetAppMode(processName, AppMode.Skip);
        if (!SaveSettings(updated))
        {
            return;
        }

        ApplySettings(updated);
        _tray?.ShowInfo("KeyPeck", $"KeyPeck skipped {processName}");
    }

    private void OpenSettings()
    {
        var baseline = _settings.Clone();
        SettingsWindow.Show(
            _hwnd,
            _settings,
            updated =>
            {
                var merged = SettingsMerge.ApplyWindowEdits(_settings, baseline, updated);
                if (!SaveSettings(merged))
                {
                    return false;
                }

                ApplySettings(merged);
                _tray?.SetSkipBrowsers(merged.SkipBrowsers);
                return true;
            },
            static () => { });
    }

    private static Keymap CreateFallbackKeymap(AppSettings settings) =>
        new(settings, UsKeyboardLayout.Instance, UsKeyboardLayout.Instance);

    private void ApplySettings(AppSettings settings)
    {
        _executor?.InvalidateScroll();
        _settings = settings;
        DebugLog.SetEnabled(settings.DebugLog);
        _fallbackKeymap = CreateFallbackKeymap(settings);
        _hook?.SetFallbackKeymap(_fallbackKeymap);
        _typingGuard?.Refresh();
        _tray?.SetTriggerSummary(BuildTriggerSummary(settings));
    }

    internal static string BuildTriggerSummary(AppSettings settings)
    {
        var bindings = settings.GetTriggerBindings();
        var parts = new List<string>(bindings.Count);
        foreach (var binding in bindings)
        {
            var chord = binding.Chord?.Trim() ?? string.Empty;
            if (chord.Length == 0)
            {
                continue;
            }

            parts.Add(KeyChordParser.TryParse(chord, out var parsed) ? KeyChordParser.Format(parsed) : chord);
        }

        return string.Join(", ", parts);
    }

    private void ShowContextBlocked(ContextReason reason)
    {
        if (_shuttingDown)
        {
            return;
        }

        var message = reason switch
        {
            ContextReason.PerAppSkip => "KeyPeck is skipped for this app",
            ContextReason.Elevated => "This window is elevated; KeyPeck can't act here",
            ContextReason.Fullscreen => "KeyPeck is paused for a fullscreen app",
            ContextReason.ScreenReader => "KeyPeck auto-paused for screen reader",
            _ => null,
        };
        if (message == null)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (reason == _lastBlockedNoticeReason
            && now - _lastBlockedNoticeTicks < ContextBlockedNoticeThrottleMs)
        {
            return;
        }

        _lastBlockedNoticeReason = reason;
        _lastBlockedNoticeTicks = now;
        _tray?.ShowWarning("KeyPeck", message);
    }

    private void ShowStatusNotice(string message)
    {
        if (_shuttingDown || string.IsNullOrEmpty(message))
        {
            return;
        }

        var now = Environment.TickCount64;
        if (message == _lastStatusNotice
            && now - _lastStatusNoticeTicks < StatusNoticeThrottleMs)
        {
            return;
        }

        _lastStatusNotice = message;
        _lastStatusNoticeTicks = now;
        _tray?.ShowInfo("KeyPeck", message);
    }

    private bool SaveSettings(AppSettings settings)
    {
        if (_settingsReadOnly)
        {
            ShowSaveError(_settingsCorruptBackupFailed
                ? "KeyPeck could not back up the damaged settings file, so it will not overwrite it. Fix the file or folder permissions, then restart KeyPeck."
                : "Settings could not be loaded at startup, so KeyPeck will not overwrite the existing settings file. Restart KeyPeck after fixing the file.");
            return false;
        }

        try
        {
            _settingsStore.Save(settings);
            _firstRunPending = false;
            return true;
        }
        catch (Exception ex)
        {
            ShowSaveError("Could not save settings: " + ex.Message);
            return false;
        }
    }

    private void ShowSaveError(string message)
    {
        var owner = SettingsWindow.Handle != IntPtr.Zero ? SettingsWindow.Handle : _hwnd;
        NativeMethods.MessageBoxW(
            owner,
            message,
            "KeyPeck",
            NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_SETFOREGROUND);
    }

    internal const string FirstRunBalloonText =
        "KeyPeck is running — Shift+F or Alt+; shows hints. Right-click the tray icon for Settings.";

    private void TryShowPendingFirstRun()
    {
        if (!_firstRunPending || _tray == null || !_tray.IsAdded)
        {
            return;
        }

        _firstRunPending = false;
        ShowFirstRunOnboarding(_tray, _settingsStore, _settings);
    }

    internal static void ShowFirstRunOnboarding(TrayIcon tray, SettingsStore store, AppSettings settings)
    {
        tray.ShowInfo("KeyPeck", FirstRunBalloonText);
        try
        {
            store.Save(settings.Clone());
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("First-run settings save", ex);
        }
    }

    internal static string BuildAboutText() =>
        $"KeyPeck {AppVersion.Display}\n{AppVersion.ReleasesUrl}\nNo network, no telemetry.";

    private void ShowAbout()
    {
        NativeMethods.MessageBoxW(
            _hwnd,
            BuildAboutText(),
            "About KeyPeck",
            NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_SETFOREGROUND);
    }

    internal const string HelpText =
        "Shift+F (when not typing in a text field) or Alt+; shows hint labels on clickable things. " +
        "In a text field, Esc leaves the field so Shift+F works; Esc still reaches the app first.\n\n" +
        "Outside hints, the global Vim keys only work in the Full profile and when that action is enabled: " +
        "j and k scroll, Alt+J and Alt+K scroll even while typing in a text field, g then i focuses the first text input, " +
        "H goes back, and L goes forward. New installs start in the Safe profile, where those keys pass through to the app; " +
        "existing settings files keep Full. Open Settings from the tray menu (or double-click the tray icon) to switch the Profile between Safe and Full, " +
        "turn triggers and actions on or off, and change options: Skip web browsers, Auto-pause for screen readers, " +
        "Subgrid in nudge mode, Only label the foreground window, Debug log, Badge scale, and Start KeyPeck with Windows. " +
        "Hints and overlays switch to high-contrast colors when Windows high contrast is on. " +
        "While g waits for i, pressing any modifier cancels the pending g immediately and the chord runs normally without replay; changing apps, typing state or focus permission, or pausing also drops the pending g and routes the next key normally.\n\n" +
        "Type a label to click it. Hold Shift while typing the label to right-click instead, or hold Alt to single-click (selects a file instead of opening it). Esc cancels. Backspace removes a typed character.\n\n" +
        "Press ; while hints are up, or when nothing is found, to switch to grid mode. " +
        "Type the cell label to pick a cell. n cycles to the next monitor from grid or nudge mode and opens the grid there; m does the same in nudge mode only. " +
        "Move the pointer with arrow keys or h/j/k/l (Shift = 50 px, Alt = 1 px). " +
        "When Subgrid in nudge mode is on, type the subgrid label (s a d f e w c p g) to jump within the cell; " +
        "the HUD shows the monitor, cell, and pointer position, and a crosshair marks the pointer. " +
        "Enter or Space clicks, R or Shift+Enter/Space right-clicks, and Backspace returns to the grid.\n\n" +
        "Ctrl+Alt+F12 pauses or resumes hints, even while hints or the grid are open. " +
        "The tray menu also has Pause/Resume hints, Skip web browsers, Skip this app, Settings, How to use, About KeyPeck, and Quit. " +
        "Skip this app blocks unguarded KeyPeck triggers (Alt+; and unguarded custom triggers) and leaves its windows out of hints; guarded triggers like Shift+F still type normally because skip snapshots cannot tell whether a field has focus. Undo it in Settings under Per-app modes. " +
        "Per-app modes in Settings let you pick a running app (or type its process name) and choose Full, HintsOnly, or Skip.\n\n" +
        "Web browsers are skipped by default so your Vimium extension keeps handling web pages. " +
        "Uncheck \"Skip web browsers\" in Settings to label browser controls with this app too.\n\n" +
        "If Shift+F misfires in an app, use the tray's Skip this app, or add the app under Per-app modes in Settings with mode Skip, " +
        "so Shift+F types normally there and unguarded triggers and hints are blocked, or turn off Shift+F in Settings and use Alt+; instead.";

    private void ShowHelp()
    {
        NativeMethods.MessageBoxW(
            _hwnd,
            HelpText,
            "KeyPeck - How to use",
            NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_SETFOREGROUND);
    }
}
