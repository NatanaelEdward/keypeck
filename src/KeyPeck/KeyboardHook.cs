using System.Runtime.InteropServices;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class KeyboardHook : IDisposable
{
    private const uint WmResetInputState = NativeMethods.WM_APP + 20;
    private const uint WmClearPendingG = NativeMethods.WM_APP + 21;
    private const uint WmReinstall = NativeMethods.WM_APP + 22;
    private const uint PendingGCheckMs = 50;

    private static readonly int[] ModifierKeysToResync =
    {
        VirtualKeys.LShift, VirtualKeys.RShift,
        VirtualKeys.LCtrl, VirtualKeys.RCtrl,
        VirtualKeys.LAlt, VirtualKeys.RAlt,
        VirtualKeys.LWin, VirtualKeys.RWin,
    };

    private static readonly ShortcutContext ResyncContext = new();
    private static readonly int[] PendingGReplay = { VirtualKeys.G };
    private static readonly ContextDecision AllowAllContextDecision =
        new(ContextAction.AllowAll, ContextReason.None, true);

    private static KeyboardHook? _current;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly ShortcutStateMachine _machine = new();
    private readonly ShortcutContext _context = new();
    private readonly KeyReplayWorker _replay = new();
    private IntPtr _hook;
    private Thread? _thread;
    private uint _threadId;
    private UIntPtr _pendingGTimerId;
    private volatile Keymap _fallbackKeymap = Keymap.UsDefault;
    private bool _escapeDown;
    private bool _failureRaised;
    private volatile bool _hookInstalled;
    private volatile bool _installFailed;
    private volatile bool _disposed;

    public KeyboardHook()
    {
        _proc = HookProc;
    }

    public Func<bool>? IsPaused { get; set; }

    public Func<OverlayMode>? IsOverlayMode { get; set; }

    public Func<bool>? IsOverlayActive { get; set; }

    public Func<bool>? ShouldPassShortcutKeys { get; set; }

    public Func<bool>? ShouldPassUnconditionalShortcut { get; set; }

    public Action? EscapePressed { get; set; }

    public Func<bool>? ShiftFEnabled { get; set; }

    public Func<bool>? AltSemicolonEnabled { get; set; }

    public Func<bool, ContextDecision>? GetContextDecision { get; set; }

    public Func<Keymap?>? GetKeymap { get; set; }

    public Func<AppSettings>? GetSettings { get; set; }

    public bool IsInstalled => _hookInstalled;

    public bool HookInstalled => IsInstalled;

    public bool LastInstallFailed => _installFailed;

    public event Action? HookFailed;

    public event Action? ShiftFTriggered;

    public event Action? AltSemicolonTriggered;

    public event Action? CustomTriggered;

    public event Action? PauseHotkeyTriggered;

    public event Action? ScrollDown;

    public event Action? ScrollUp;

    public event Action<bool>? ScrollCentered;

    public event Action? GoBack;

    public event Action? GoForward;

    public event Action? FocusInput;

    public event Action? CancelRequested;

    public event Action<int, bool, bool>? OverlayKeyDown;

    public event Action<ContextReason>? ContextBlocked;

    public void SetFallbackKeymap(Keymap keymap)
    {
        _fallbackKeymap = keymap;
    }

    public void Start()
    {
        if (_thread != null)
        {
            return;
        }

        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "KeyPeck KeyboardHook",
        };
        _thread.Start();
        _ready.Wait(3000);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var thread = _thread;
        _thread = null;
        if (thread != null)
        {
            var threadId = Volatile.Read(ref _threadId);
            if (threadId == 0)
            {
                try
                {
                    _ready.Wait(1000);
                }
                catch (ObjectDisposedException)
                {
                }

                threadId = Volatile.Read(ref _threadId);
            }

            if (threadId != 0)
            {
                NativeMethods.PostThreadMessageW(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }

            var joined = thread.Join(1500);
            if (!joined && threadId != 0)
            {
                NativeMethods.PostThreadMessageW(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                thread.Join(500);
            }
        }

        Volatile.Write(ref _threadId, 0);
        _ready.Dispose();
        _replay.Dispose();
    }

    public void ClearPendingG()
    {
        var threadId = Volatile.Read(ref _threadId);
        if (threadId != 0 && !_disposed)
        {
            NativeMethods.PostThreadMessageW(threadId, WmClearPendingG, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void ResetInputState()
    {
        var threadId = Volatile.Read(ref _threadId);
        if (threadId != 0 && !_disposed)
        {
            NativeMethods.PostThreadMessageW(threadId, WmResetInputState, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void Reinstall()
    {
        var threadId = Volatile.Read(ref _threadId);
        if (threadId != 0 && !_disposed)
        {
            NativeMethods.PostThreadMessageW(threadId, WmReinstall, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void ThreadMain()
    {
        _current = this;
        Volatile.Write(ref _threadId, NativeMethods.GetCurrentThreadId());
        NativeMethods.PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
        InstallOnThread(reinstall: false);
        try
        {
            _ready.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.message == WmResetInputState)
            {
                ResetInputStateOnThread();
                continue;
            }

            if (message.message == WmClearPendingG)
            {
                ClearPendingGOnThread();
                continue;
            }

            if (message.message == WmReinstall)
            {
                InstallOnThread(reinstall: true);
                continue;
            }

            if (message.message == NativeMethods.WM_TIMER
                && message.hwnd == IntPtr.Zero
                && _pendingGTimerId != UIntPtr.Zero
                && message.wParam == new IntPtr((long)_pendingGTimerId.ToUInt64()))
            {
                HandlePendingGTimeout();
                continue;
            }

            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }

        KillPendingGTimer();
        _hookInstalled = false;
        UnhookOnThread();

        if (ReferenceEquals(_current, this))
        {
            _current = null;
        }
    }

    private void InstallOnThread(bool reinstall)
    {
        UnhookOnThread();
        _hook = NativeMethods.SetWindowsHookExW(
            NativeMethods.WH_KEYBOARD_LL,
            Marshal.GetFunctionPointerForDelegate(_proc),
            NativeMethods.GetModuleHandleW(null),
            0);
        var error = _hook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        var installed = _hook != IntPtr.Zero;
        _hookInstalled = installed;
        _installFailed = !installed;
        DebugLog.Write($"KeyboardHook {(reinstall ? "reinstall" : "install")} ok={installed} handle={_hook} error={error}");
        if (installed)
        {
            _failureRaised = false;
            return;
        }

        if (_failureRaised)
        {
            return;
        }

        _failureRaised = true;
        try
        {
            HookFailed?.Invoke();
        }
        catch
        {
        }
    }

    private void UnhookOnThread()
    {
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var hook = _current;
        if (nCode < 0 || hook == null)
        {
            return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        return hook.Handle(wParam, lParam);
    }

    private unsafe IntPtr Handle(IntPtr wParam, IntPtr lParam)
    {
        try
        {
            var info = *(NativeMethods.KBDLLHOOKSTRUCT*)lParam;
            if (info.dwExtraInfo == NativeMethods.SyntheticExtraInfo)
            {
                return PassThrough(wParam, lParam);
            }

            var message = wParam.ToInt32();
            var isDown = message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN;
            var isUp = message == NativeMethods.WM_KEYUP || message == NativeMethods.WM_SYSKEYUP;
            if (!isDown && !isUp)
            {
                return PassThrough(wParam, lParam);
            }

            var vk = (int)info.vkCode;
            var context = UpdateContext();
            // ShortcutStateMachine infers repeats from its pressed table; Escape also needs
            // the non-repeat edge here for the legacy EscapePressed callback.
            var escapeRepeat = vk == VirtualKeys.Escape && _escapeDown;
            var decision = _machine.ProcessKey(vk, isDown, escapeRepeat, ownInjected: false, context);
            if (vk == VirtualKeys.Escape)
            {
                if (isDown
                    && !escapeRepeat
                    && !context.Paused
                    && context.OverlayMode == OverlayMode.None
                    && _machine.Modifiers == ModifierKeys.None)
                {
                    Raise(EscapePressed);
                }

                _escapeDown = isDown;
            }

            ExecuteDecision(decision);
            SyncPendingGTimer();
            return decision.Disposition == HookDisposition.Suppress
                ? Suppress()
                : PassThrough(wParam, lParam);
        }
        catch
        {
            return PassThrough(wParam, lParam);
        }
    }

    private ShortcutContext UpdateContext()
    {
        _context.Paused = IsPaused?.Invoke() ?? false;
        _context.OverlayMode = IsOverlayMode != null
            ? IsOverlayMode()
            : (IsOverlayActive?.Invoke() == true ? OverlayMode.Hints : OverlayMode.None);
        _context.ForegroundId = NativeMethods.GetForegroundWindow().ToInt64();
        _context.HintsEnabled = ShiftFEnabled?.Invoke() ?? true;
        _context.AltTriggerEnabled = AltSemicolonEnabled?.Invoke() ?? true;
        _context.TypingGuardPass = ShouldPassShortcutKeys ?? DefaultGuardPass;
        _context.UnconditionalPass = ShouldPassUnconditionalShortcut ?? DefaultGuardPass;
        _context.Keymap = GetKeymap?.Invoke() ?? _fallbackKeymap;
        var settings = GetSettings?.Invoke();
        _context.ScrollKeysEnabled = settings?.EnableScrollKeys ?? true;
        _context.CenterScrollEnabled = settings?.EnableCenterScrollKeys ?? true;
        _context.NavigationKeysEnabled = settings?.EnableNavigationKeys ?? true;
        _context.FocusInputEnabled = settings?.EnableFocusInput ?? true;
        _context.ContextDecision = GetContextDecision?.Invoke(_context.Paused) ?? AllowAllContextDecision;
        return _context;
    }

    private static bool DefaultGuardPass() => false;

    private void ExecuteDecision(ShortcutDecision decision)
    {
        if (decision.ReplayKeys is { Count: > 0 } replay)
        {
            _replay.Enqueue(replay);
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"replay queued count={replay.Count}");
            }
        }

        if (decision.CancelOverlay)
        {
            Raise(CancelRequested);
        }

        switch (decision.Action)
        {
            case ShortcutAction.ShowHints:
                switch (decision.TriggerKind)
                {
                    case TriggerKind.ShiftF:
                        Raise(ShiftFTriggered);
                        break;
                    case TriggerKind.AltSemicolon:
                        Raise(AltSemicolonTriggered);
                        break;
                    default:
                        Raise(CustomTriggered);
                        break;
                }

                break;

            case ShortcutAction.PauseToggle:
                Raise(PauseHotkeyTriggered);
                break;

            case ShortcutAction.ScrollDown:
                Raise(ScrollDown);
                break;

            case ShortcutAction.ScrollUp:
                Raise(ScrollUp);
                break;

            case ShortcutAction.ScrollCenteredDown:
                RaiseScrollCentered(true);
                break;

            case ShortcutAction.ScrollCenteredUp:
                RaiseScrollCentered(false);
                break;

            case ShortcutAction.FocusInput:
                Raise(FocusInput);
                break;

            case ShortcutAction.GoBack:
                Raise(GoBack);
                break;

            case ShortcutAction.GoForward:
                Raise(GoForward);
                break;

            case ShortcutAction.OverlayKey:
                RaiseOverlayKey(decision);
                break;

            case ShortcutAction.ContextBlocked:
                RaiseContextBlocked(decision.BlockedReason);
                break;
        }
    }

    private void RaiseContextBlocked(ContextReason reason)
    {
        try
        {
            ContextBlocked?.Invoke(reason);
        }
        catch
        {
        }
    }

    private void SyncPendingGTimer()
    {
        if (_machine.HasPendingG)
        {
            if (_pendingGTimerId != UIntPtr.Zero)
            {
                return;
            }

            _pendingGTimerId = NativeMethods.SetTimer(IntPtr.Zero, UIntPtr.Zero, PendingGCheckMs, IntPtr.Zero);
            if (_pendingGTimerId == UIntPtr.Zero)
            {
                _machine.ClearPendingG();
                _replay.Enqueue(PendingGReplay);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("pending g timer failed; replayed");
                }
            }

            return;
        }

        KillPendingGTimer();
    }

    private void HandlePendingGTimeout()
    {
        try
        {
            if (!_machine.HasPendingG)
            {
                KillPendingGTimer();
                return;
            }

            var decision = _machine.ProcessPendingGTimeout(UpdateContext(), Environment.TickCount64);
            if (decision.ReplayKeys is { Count: > 0 } replay)
            {
                _replay.Enqueue(replay);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("pending g timeout replay");
                }
            }

            if (!_machine.HasPendingG)
            {
                KillPendingGTimer();
            }
        }
        catch
        {
        }
    }

    private void ClearPendingGOnThread()
    {
        _machine.ClearPendingG();
        KillPendingGTimer();
        if (DebugLog.Enabled)
        {
            DebugLog.Write("pending g cleared");
        }
    }

    private void ResetInputStateOnThread()
    {
        _machine.Reset();
        _escapeDown = false;
        KillPendingGTimer();
        ResyncModifiers();
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"input state reset modifiers={_machine.Modifiers}");
        }
    }

    private void ResyncModifiers()
    {
        // Off-callback resync after lifecycle events; per-key classification uses ModifierTracker only.
        foreach (var vk in ModifierKeysToResync)
        {
            if ((NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                _machine.ProcessKey(vk, isDown: true, isRepeat: true, ownInjected: false, ResyncContext);
            }
        }
    }

    private void KillPendingGTimer()
    {
        if (_pendingGTimerId != UIntPtr.Zero)
        {
            NativeMethods.KillTimer(IntPtr.Zero, _pendingGTimerId);
            _pendingGTimerId = UIntPtr.Zero;
        }
    }

    private void RaiseOverlayKey(ShortcutDecision decision)
    {
        try
        {
            var shift = (decision.OverlayModifiers & ModifierKeys.Shift) != 0;
            var alt = (decision.OverlayModifiers & ModifierKeys.Alt) != 0;
            OverlayKeyDown?.Invoke(decision.OverlayVirtualKey, shift, alt);
        }
        catch
        {
        }
    }

    private void RaiseScrollCentered(bool down)
    {
        try
        {
            ScrollCentered?.Invoke(down);
        }
        catch
        {
        }
    }

    private static IntPtr PassThrough(IntPtr wParam, IntPtr lParam) =>
        NativeMethods.CallNextHookEx(IntPtr.Zero, 0, wParam, lParam);

    private static IntPtr Suppress() => new(1);

    private static void Raise(Action? action)
    {
        try
        {
            action?.Invoke();
        }
        catch
        {
        }
    }
}
