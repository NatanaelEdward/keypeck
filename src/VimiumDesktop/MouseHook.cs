using System.Runtime.InteropServices;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class MouseHook : IDisposable
{
    private static MouseHook? _current;
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private IntPtr _hook;

    public MouseHook()
    {
        _proc = HookProc;
    }

    public Action? CancelRequested { get; set; }

    public bool IsInstalled => _hook != IntPtr.Zero;

    public void Install()
    {
        if (_hook != IntPtr.Zero)
        {
            return;
        }

        _current = this;
        _hook = NativeMethods.SetWindowsHookExW(
            NativeMethods.WH_MOUSE_LL,
            Marshal.GetFunctionPointerForDelegate(_proc),
            NativeMethods.GetModuleHandleW(null),
            0);
    }

    public void Uninstall()
    {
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

    public void Dispose()
    {
        Uninstall();
    }

    private static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var hook = _current;
        if (nCode >= 0 && hook != null)
        {
            var message = wParam.ToInt32();
            if (message is NativeMethods.WM_LBUTTONDOWN
                or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN
                or NativeMethods.WM_XBUTTONDOWN)
            {
                try
                {
                    hook.CancelRequested?.Invoke();
                }
                catch
                {
                }
            }
        }

        return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }
}
