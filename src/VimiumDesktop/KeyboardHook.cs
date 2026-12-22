using System.Runtime.InteropServices;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class KeyboardHook : IDisposable
{
    private static KeyboardHook? _current;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly HashSet<int> _pressed = new();
    private IntPtr _hook;
    private Thread? _thread;
    private uint _threadId;
    private int _latchedVk;
    private bool _lshift;
    private bool _rshift;
    private bool _lctrl;
    private bool _rctrl;
    private bool _lalt;
    private bool _ralt;
    private bool _lwin;
    private bool _rwin;
    private bool _disposed;

    public KeyboardHook()
    {
        _proc = HookProc;
    }

    public Func<bool>? IsPaused { get; set; }

    public Func<bool>? IsOverlayActive { get; set; }

    public Func<bool>? ShouldPassShiftF { get; set; }

    public Func<bool>? ShiftFEnabled { get; set; }

    public Func<bool>? AltSemicolonEnabled { get; set; }

    public event Action? ShiftFTriggered;

    public event Action? AltSemicolonTriggered;

    public event Action? PauseHotkeyTriggered;

    public event Action<int>? OverlayKeyDown;

    private bool ShiftDown => _lshift || _rshift;

    private bool CtrlDown => _lctrl || _rctrl;

    private bool AltDown => _lalt || _ralt;

    private bool WinDown => _lwin || _rwin;

    public void Start()
    {
        if (_thread != null)
        {
            return;
        }

        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "VimiumDesktop KeyboardHook",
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
        _ready.Set();

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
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

    private IntPtr Handle(IntPtr wParam, IntPtr lParam)
    {
        try
        {
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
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
        var isRepeat = !_pressed.Add(vk);
        UpdateModifier(vk, true);

        if (IsOverlayActive?.Invoke() == true)
        {
            if (IsModifier(vk))
            {
                return PassThrough(wParam, lParam);
            }

            if (!isRepeat)
            {
                try
                {
                    OverlayKeyDown?.Invoke(vk);
                }
                catch
                {
                }
            }

            return Suppress();
        }

        if (isRepeat)
        {
            return vk == _latchedVk ? Suppress() : PassThrough(wParam, lParam);
        }

        var paused = IsPaused?.Invoke() ?? false;
        var action = TriggerPolicy.Classify(
            vk,
            ShiftDown,
            CtrlDown,
            AltDown,
            WinDown,
            repeat: false,
            paused,
            ShiftFEnabled?.Invoke() ?? true,
            AltSemicolonEnabled?.Invoke() ?? true);
        if (action != TriggerAction.None)
        {
            DebugLog.Write($"Hook action={action} vk=0x{vk:X2} shift={ShiftDown} ctrl={CtrlDown} alt={AltDown} win={WinDown} paused={paused}");
        }

        switch (action)
        {
            case TriggerAction.PauseToggle:
                _latchedVk = vk;
                Raise(PauseHotkeyTriggered);
                return Suppress();

            case TriggerAction.AltSemicolon:
                _latchedVk = vk;
                Raise(AltSemicolonTriggered);
                return Suppress();

            case TriggerAction.ShiftF:
                if (ShouldPassShiftF?.Invoke() == true)
                {
                    DebugLog.Write("ShiftF pass-through");
                    return PassThrough(wParam, lParam);
                }

                _latchedVk = vk;
                DebugLog.Write("ShiftF trigger");
                Raise(ShiftFTriggered);
                return Suppress();

            default:
                return PassThrough(wParam, lParam);
        }
    }

    private IntPtr HandleKeyUp(int vk, IntPtr wParam, IntPtr lParam)
    {
        _pressed.Remove(vk);
        UpdateModifier(vk, false);
        if (vk == _latchedVk)
        {
            _latchedVk = 0;
        }

        if (IsOverlayActive?.Invoke() == true && !IsModifier(vk))
        {
            return Suppress();
        }

        return PassThrough(wParam, lParam);
    }

    private void UpdateModifier(int vk, bool down)
    {
        switch (vk)
        {
            case NativeMethods.VK_SHIFT:
                _lshift = _rshift = down;
                break;
            case NativeMethods.VK_LSHIFT:
                _lshift = down;
                break;
            case NativeMethods.VK_RSHIFT:
                _rshift = down;
                break;
            case NativeMethods.VK_CONTROL:
                _lctrl = _rctrl = down;
                break;
            case NativeMethods.VK_LCONTROL:
                _lctrl = down;
                break;
            case NativeMethods.VK_RCONTROL:
                _rctrl = down;
                break;
            case NativeMethods.VK_MENU:
                _lalt = _ralt = down;
                break;
            case NativeMethods.VK_LMENU:
                _lalt = down;
                break;
            case NativeMethods.VK_RMENU:
                _ralt = down;
                break;
            case NativeMethods.VK_LWIN:
                _lwin = down;
                break;
            case NativeMethods.VK_RWIN:
                _rwin = down;
                break;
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
}
