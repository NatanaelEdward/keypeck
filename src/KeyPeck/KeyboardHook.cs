using System.Runtime.InteropServices;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class KeyboardHook : IDisposable
{
    private const int VkG = 0x47;
    private const int VkH = 0x48;
    private const int VkI = 0x49;
    private const int VkJ = 0x4A;
    private const int VkK = 0x4B;
    private const int VkL = 0x4C;
    private const uint PendingGTimeoutMs = 600;

    private static KeyboardHook? _current;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly HashSet<int> _pressed = new();
    private readonly Dictionary<int, bool> _scrollRepeats = new();
    private readonly HashSet<int> _suppressed = new();
    private IntPtr _hook;
    private Thread? _thread;
    private uint _threadId;
    private int _latchedVk;
    private bool _pendingG;
    private IntPtr _pendingGForeground;
    private UIntPtr _pendingGTimerId;
    private bool _disposed;

    public KeyboardHook()
    {
        _proc = HookProc;
    }

    public Func<bool>? IsPaused { get; set; }

    public Func<bool>? IsOverlayActive { get; set; }

    public Func<bool>? ShouldPassShortcutKeys { get; set; }

    public Func<bool>? ShouldPassUnconditionalShortcut { get; set; }

    public Action? EscapePressed { get; set; }

    public Func<bool>? ShiftFEnabled { get; set; }

    public Func<bool>? AltSemicolonEnabled { get; set; }

    public event Action? ShiftFTriggered;

    public event Action? AltSemicolonTriggered;

    public event Action? PauseHotkeyTriggered;

    public event Action? ScrollDown;

    public event Action? ScrollUp;

    public event Action<bool>? ScrollCentered;

    public event Action? GoBack;

    public event Action? GoForward;

    public event Action? FocusInput;

    public event Action<int, bool, bool>? OverlayKeyDown;

    private static bool ShiftDown => IsKeyDown(NativeMethods.VK_LSHIFT) || IsKeyDown(NativeMethods.VK_RSHIFT) || IsKeyDown(NativeMethods.VK_SHIFT);

    private static bool CtrlDown => IsKeyDown(NativeMethods.VK_LCONTROL) || IsKeyDown(NativeMethods.VK_RCONTROL) || IsKeyDown(NativeMethods.VK_CONTROL);

    private static bool AltDown => IsKeyDown(NativeMethods.VK_LMENU) || IsKeyDown(NativeMethods.VK_RMENU) || IsKeyDown(NativeMethods.VK_MENU);

    private static bool WinDown => IsKeyDown(NativeMethods.VK_LWIN) || IsKeyDown(NativeMethods.VK_RWIN);

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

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
        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        _thread?.Join(1500);
        _thread = null;
        _ready.Dispose();
    }

    private void ThreadMain()
    {
        _current = this;
        _threadId = NativeMethods.GetCurrentThreadId();
        _hook = NativeMethods.SetWindowsHookExW(
            NativeMethods.WH_KEYBOARD_LL,
            Marshal.GetFunctionPointerForDelegate(_proc),
            NativeMethods.GetModuleHandleW(null),
            0);
        DebugLog.Write($"KeyboardHook installed handle={_hook} error={Marshal.GetLastWin32Error()}");
        try
        {
            _ready.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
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

        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        if (ReferenceEquals(_current, this))
        {
            _current = null;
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

            var vk = (int)info.vkCode;
            var message = wParam.ToInt32();
            var isDown = message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN;
            var isUp = message == NativeMethods.WM_KEYUP || message == NativeMethods.WM_SYSKEYUP;

            if (isDown)
            {
                return HandleKeyDown(vk, wParam, lParam);
            }

            if (isUp)
            {
                return HandleKeyUp(vk, wParam, lParam);
            }

            return PassThrough(wParam, lParam);
        }
        catch
        {
            return PassThrough(wParam, lParam);
        }
    }

    private IntPtr HandleKeyDown(int vk, IntPtr wParam, IntPtr lParam)
    {
        var isRepeat = _pressed.Contains(vk) && IsKeyDown(vk);
        if (!isRepeat)
        {
            _pressed.Add(vk);
            _scrollRepeats.Remove(vk);
            _suppressed.Remove(vk);
        }

        if (IsOverlayActive?.Invoke() == true)
        {
            if (vk == NativeMethods.VK_F12
                && TriggerPolicy.IsPauseHotkey(vk, ShiftDown, CtrlDown, AltDown, WinDown, isRepeat))
            {
                _latchedVk = vk;
                _suppressed.Add(vk);
                Raise(PauseHotkeyTriggered);
                return Suppress();
            }

            if (IsModifier(vk))
            {
                return PassThrough(wParam, lParam);
            }

            _suppressed.Add(vk);
            if (!isRepeat)
            {
                try
                {
                    OverlayKeyDown?.Invoke(vk, ShiftDown, AltDown);
                }
                catch
                {
                }
            }

            return Suppress();
        }

        var paused = IsPaused?.Invoke() ?? false;

        if (_pendingG)
        {
            if (isRepeat && vk == VkG)
            {
                return Suppress();
            }

            var sameForeground = _pendingGForeground != IntPtr.Zero
                && NativeMethods.GetForegroundWindow() == _pendingGForeground;
            if (!isRepeat && vk == VkI && !ShiftDown && !CtrlDown && !AltDown && !WinDown && !paused)
            {
                if (sameForeground && ShouldPassShortcutKeys?.Invoke() != true)
                {
                    ClearPendingG();
                    _latchedVk = vk;
                    _suppressed.Add(vk);
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("shortcut focusInput");
                    }

                    Raise(FocusInput);
                    return Suppress();
                }

                ClearPendingG();
                if (sameForeground)
                {
                    NativeMethods.ReplayKey((ushort)VkG);
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("pending g replayed");
                    }
                }
                else if (DebugLog.Enabled)
                {
                    DebugLog.Write("pending g dropped after foreground change");
                }
            }
            else
            {
                var pauseHotkey = vk == NativeMethods.VK_F12
                    && TriggerPolicy.IsPauseHotkey(vk, ShiftDown, CtrlDown, AltDown, WinDown, isRepeat);
                ClearPendingG();
                if (sameForeground && !pauseHotkey)
                {
                    NativeMethods.ReplayKey((ushort)VkG);
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("pending g replayed");
                    }
                }
                else if (DebugLog.Enabled)
                {
                    DebugLog.Write(pauseHotkey ? "pending g dropped for pause" : "pending g dropped after foreground change");
                }
            }
        }

        if (isRepeat)
        {
            if (_scrollRepeats.TryGetValue(vk, out var centered))
            {
                if (!paused)
                {
                    RaiseScroll(vk == VkJ, centered);
                }

                return Suppress();
            }

            return vk == _latchedVk ? Suppress() : PassThrough(wParam, lParam);
        }

        if (vk == NativeMethods.VK_ESCAPE)
        {
            if (!paused && !ShiftDown && !CtrlDown && !AltDown && !WinDown)
            {
                EscapePressed?.Invoke();
            }

            return PassThrough(wParam, lParam);
        }

        if (!IsShortcutKey(vk))
        {
            return PassThrough(wParam, lParam);
        }

        var shift = ShiftDown;
        var ctrl = CtrlDown;
        var alt = AltDown;
        var win = WinDown;
        var action = TriggerPolicy.Classify(
            vk,
            shift,
            ctrl,
            alt,
            win,
            repeat: false,
            paused,
            vk == NativeMethods.VK_F && (ShiftFEnabled?.Invoke() ?? true),
            vk == NativeMethods.VK_OEM_1 && (AltSemicolonEnabled?.Invoke() ?? true));
        if (action != TriggerAction.None && DebugLog.Enabled)
        {
            DebugLog.Write($"Hook action={action} vk=0x{vk:X2} shift={shift} ctrl={ctrl} alt={alt} win={win} paused={paused}");
        }

        switch (action)
        {
            case TriggerAction.PauseToggle:
                _latchedVk = vk;
                _suppressed.Add(vk);
                Raise(PauseHotkeyTriggered);
                return Suppress();

            case TriggerAction.AltSemicolon:
                _latchedVk = vk;
                _suppressed.Add(vk);
                Raise(AltSemicolonTriggered);
                return Suppress();

            case TriggerAction.ShiftF:
                if (ShouldPassShortcutKeys?.Invoke() == true)
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("ShiftF pass-through");
                    }

                    return PassThrough(wParam, lParam);
                }

                _latchedVk = vk;
                _suppressed.Add(vk);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("ShiftF trigger");
                }

                Raise(ShiftFTriggered);
                return Suppress();
        }

        if (!paused)
        {
            if (!shift && !ctrl && !alt && !win)
            {
                if (vk is VkJ or VkK)
                {
                    if (ShouldPassShortcutKeys?.Invoke() == true)
                    {
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("scroll pass-through");
                        }

                        return PassThrough(wParam, lParam);
                    }

                    _scrollRepeats[vk] = false;
                    _suppressed.Add(vk);
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write(vk == VkJ ? "shortcut scrollDown" : "shortcut scrollUp");
                    }

                    RaiseScroll(vk == VkJ, false);
                    return Suppress();
                }

                if (vk == VkG)
                {
                    if (ShouldPassShortcutKeys?.Invoke() == true)
                    {
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("g pass-through");
                        }

                        return PassThrough(wParam, lParam);
                    }

                    _pendingG = true;
                    _latchedVk = vk;
                    _pendingGForeground = NativeMethods.GetForegroundWindow();
                    _pendingGTimerId = NativeMethods.SetTimer(IntPtr.Zero, UIntPtr.Zero, PendingGTimeoutMs, IntPtr.Zero);
                    if (_pendingGTimerId == UIntPtr.Zero)
                    {
                        _pendingG = false;
                        _latchedVk = 0;
                        _suppressed.Add(vk);
                        NativeMethods.ReplayKey((ushort)VkG);
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("pending g timer failed; replayed");
                        }

                        return Suppress();
                    }

                    _suppressed.Add(vk);
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("pending g");
                    }

                    return Suppress();
                }
            }
            else if (shift && !ctrl && !alt && !win && vk is VkH or VkL)
            {
                if (ShouldPassShortcutKeys?.Invoke() == true)
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("back/forward pass-through");
                    }

                    return PassThrough(wParam, lParam);
                }

                _latchedVk = vk;
                _suppressed.Add(vk);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write(vk == VkH ? "shortcut goBack" : "shortcut goForward");
                }

                Raise(vk == VkH ? GoBack : GoForward);
                return Suppress();
            }
            else if (alt && !ctrl && !shift && !win && vk is VkJ or VkK)
            {
                if (ShouldPassUnconditionalShortcut?.Invoke() == true)
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("centered scroll pass-through");
                    }

                    return PassThrough(wParam, lParam);
                }

                _scrollRepeats[vk] = true;
                _suppressed.Add(vk);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write(vk == VkJ ? "shortcut centeredScrollDown" : "shortcut centeredScrollUp");
                }

                RaiseScroll(vk == VkJ, true);
                return Suppress();
            }
        }

        return PassThrough(wParam, lParam);
    }

    private static bool IsShortcutKey(int vk) =>
        vk is VkG or VkH or VkJ or VkK or VkL
        || vk == NativeMethods.VK_F
        || vk == NativeMethods.VK_OEM_1
        || vk == NativeMethods.VK_F12;

    private IntPtr HandleKeyUp(int vk, IntPtr wParam, IntPtr lParam)
    {
        _pressed.Remove(vk);
        _scrollRepeats.Remove(vk);
        if (vk == _latchedVk)
        {
            _latchedVk = 0;
        }

        if (_suppressed.Remove(vk))
        {
            return Suppress();
        }

        return PassThrough(wParam, lParam);
    }

    private void HandlePendingGTimeout()
    {
        if (!_pendingG)
        {
            return;
        }

        var sameForeground = _pendingGForeground != IntPtr.Zero
            && NativeMethods.GetForegroundWindow() == _pendingGForeground;
        ClearPendingG();
        if (_latchedVk == VkG)
        {
            _latchedVk = 0;
        }

        if (!sameForeground)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("pending g dropped after foreground change");
            }

            return;
        }

        NativeMethods.ReplayKey((ushort)VkG);
        if (DebugLog.Enabled)
        {
            DebugLog.Write("pending g timeout replay");
        }
    }

    private void ClearPendingG()
    {
        _pendingG = false;
        _pendingGForeground = IntPtr.Zero;
        if (_pendingGTimerId != UIntPtr.Zero)
        {
            NativeMethods.KillTimer(IntPtr.Zero, _pendingGTimerId);
            _pendingGTimerId = UIntPtr.Zero;
        }
    }

    private static bool IsModifier(int vk) => vk is
        NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or
        NativeMethods.VK_CONTROL or NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or
        NativeMethods.VK_MENU or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or
        NativeMethods.VK_LWIN or NativeMethods.VK_RWIN;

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

    private void RaiseScroll(bool down, bool centered)
    {
        try
        {
            if (centered)
            {
                ScrollCentered?.Invoke(down);
            }
            else if (down)
            {
                ScrollDown?.Invoke();
            }
            else
            {
                ScrollUp?.Invoke();
            }
        }
        catch
        {
        }
    }
}
