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
    private HintController? _controller;
    private OverlayManager? _overlays;
    private MouseHook? _mouseHook;
    private TypingGuard? _typingGuard;
    private bool _paused;
    private bool _settingsReadOnly;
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
        Exception? settingsLoadError = null;
        try
        {
            _settings = _settingsStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _settings = new AppSettings { Profile = UserProfile.Safe };
            _settingsReadOnly = true;
            settingsLoadError = ex;
        }

        DebugLog.SetEnabled(_settings.DebugLog);
        DebugLog.Write($"Session notification registered={_sessionNotificationRegistered} error={sessionError}");
        if (settingsLoadError != null)
        {
            DebugLog.Write($"Settings load failed; running with Safe defaults read-only: {settingsLoadError.GetType().Name}: {settingsLoadError.Message}");
        }
        _fallbackKeymap = CreateFallbackKeymap(_settings);
        _typingGuard = new TypingGuard(() => _settings);
        var scanner = new UiaScanner(() => _settings);
        var executor = new ActionExecutor();
        _overlays = new OverlayManager();
        _mouseHook = new MouseHook();
        _controller = new HintController(_dispatcher, _hwnd, scanner, executor, _overlays, _mouseHook, () => _settings);
        _controller.StatusNotice += msg => _dispatcher.Post(() => ShowStatusNotice(msg));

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
        _hook.ShiftFTriggered += () => _controller?.RequestHintMode();
        _hook.AltSemicolonTriggered += () => _controller?.RequestHintMode();
        _hook.CustomTriggered += () => _controller?.RequestHintMode();
        _hook.PauseHotkeyTriggered += () => _dispatcher.Post(TogglePause);
        _hook.CancelRequested += () => _controller?.RequestCancel();
        _hook.OverlayKeyDown += (vk, shift, alt) => _controller?.HandleHookKey(vk, shift, alt);
        _hook.ContextBlocked += reason => _dispatcher.Post(() => ShowContextBlocked(reason));
        _hook.HookFailed += OnHookFailed;
        _controller.ForegroundChanged = () => _hook?.ResetInputState();
        _typingGuard.ForegroundChanged = () => _hook?.ResetInputState();
        _hook.ScrollDown += () => _controller?.RequestScroll(true);
        _hook.ScrollUp += () => _controller?.RequestScroll(false);
        _hook.ScrollCentered += down => _controller?.RequestScroll(down, true);
        _hook.GoBack += () => _controller?.RequestNavigate(true);
        _hook.GoForward += () => _controller?.RequestNavigate(false);
        _hook.FocusInput += () => _controller?.RequestFocusInput();
        _hook.Start();

        _tray = new TrayIcon(_hwnd);
        _tray.SetSkipBrowsers(_settings.SkipBrowsers);
        _tray.PauseToggled += TogglePause;
        _tray.SkipBrowsersToggled += OnSkipBrowsersToggled;
        _tray.SkipCurrentAppRequested += OnSkipCurrentApp;
        _tray.SettingsRequested += OpenSettings;
        _tray.HelpRequested += ShowHelp;
        _tray.QuitRequested += () => NativeMethods.PostQuitMessage(0);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        if (_settingsReadOnly)
        {
            NativeMethods.MessageBoxW(
                _hwnd,
                "KeyPeck could not read settings.json, so it is running with default settings and will not save changes. " +
                "Fix or remove the file, then restart KeyPeck.",
                "KeyPeck",
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_SETFOREGROUND);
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
        _hook?.Reinstall();
        _hook?.ResetInputState();
        _typingGuard?.Refresh();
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

    private void TogglePause()
    {
        if (_controller == null)
        {
            return;
        }

        _controller.TogglePause();
        _hook?.ClearPendingG();
        _paused = _controller.IsPaused;
        _tray?.SetPaused(_paused);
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
        _settings = settings;
        DebugLog.SetEnabled(settings.DebugLog);
        _fallbackKeymap = CreateFallbackKeymap(settings);
        _hook?.SetFallbackKeymap(_fallbackKeymap);
        _typingGuard?.Refresh();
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
            ShowSaveError("Settings could not be loaded at startup, so KeyPeck will not overwrite the existing settings file. Restart KeyPeck after fixing the file.");
            return false;
        }

        try
        {
            _settingsStore.Save(settings);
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

    private void ShowHelp()
    {
        NativeMethods.MessageBoxW(
            _hwnd,
            "Shift+F (when not typing in a text field) or Alt+; shows hint labels on clickable things. " +
            "In a text field, Esc leaves the field so Shift+F works; Esc still reaches the app first.\n\n" +
            "Outside hints, the global Vim keys only work in the Full profile and when that action is enabled: " +
            "j and k scroll, Alt+J and Alt+K scroll even while typing in a text field, g then i focuses the first text input, " +
            "H goes back, and L goes forward. New installs start in the Safe profile, where those keys pass through to the app; " +
            "existing settings files keep Full. Edit settings.json to switch profiles or turn actions on and off.\n\n" +
            "Type a label to click it. Hold Shift while typing the label to right-click instead, or hold Alt to single-click (selects a file instead of opening it). Esc cancels. Backspace removes a typed character.\n\n" +
            "Press ; while hints are up, or when nothing is found, to switch to grid mode. " +
            "Type the cell label, nudge with arrow keys or h/j/k/l (Shift = 50 px, Alt = 1 px), " +
            "then Enter or Space to click, or press R (or Shift+Enter/Space) to right-click. Backspace returns to the grid.\n\n" +
            "Ctrl+Alt+F12 pauses or resumes hints, even while hints or the grid are open. " +
            "The tray menu also has Pause, Skip browsers, Skip this app, Settings, and Quit. " +
            "Skip this app blocks every KeyPeck key in that app and leaves its windows out of hints; " +
            "remove it from PerAppModes in settings.json to undo.\n\n" +
            "Web browsers are skipped by default so your Vimium extension keeps handling web pages. " +
            "Uncheck \"Skip web browsers\" in Settings to label browser controls with this app too.\n\n" +
            "If Shift+F misfires in an app, use the tray's Skip this app (or add its process name in Settings), " +
            "or turn off Shift+F and use Alt+; instead.",
            "KeyPeck - How to use",
            NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_SETFOREGROUND);
    }
}
