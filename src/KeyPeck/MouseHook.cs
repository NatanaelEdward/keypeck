using System.Runtime.InteropServices;
using KeyPeck.Native;

namespace KeyPeck;

// The low-level mouse hook lives on its own message-loop thread so mouse input
// never waits on overlay rendering or other UI-thread work.
internal sealed class MouseHook : IDisposable
{
    private const uint WmInstall = NativeMethods.WM_APP + 10;
    private const uint WmUninstall = NativeMethods.WM_APP + 11;
    private static MouseHook? _current;
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private readonly ManualResetEventSlim _threadReady = new(false);
    private readonly ManualResetEventSlim _opDone = new(false);
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private bool _disposed;

    public MouseHook()
    {
        _proc = HookProc;
    }

    public Action? CancelRequested { get; set; }

    public void Install()
    {
        if (_disposed || _hook != IntPtr.Zero)
        {
            return;
        }

        EnsureThread();
        if (_threadId == 0)
        {
            return;
        }

        _current = this;
        _opDone.Reset();
        NativeMethods.PostThreadMessageW(_threadId, WmInstall, IntPtr.Zero, IntPtr.Zero);
        _opDone.Wait(500);
    }

    public void Uninstall()
    {
        if (_threadId != 0)
        {
            _opDone.Reset();
            NativeMethods.PostThreadMessageW(_threadId, WmUninstall, IntPtr.Zero, IntPtr.Zero);
            _opDone.Wait(500);
        }

        if (ReferenceEquals(_current, this))
        {
            _current = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Uninstall();
        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        _thread?.Join(500);
        _thread = null;
        _threadId = 0;
        _threadReady.Dispose();
        _opDone.Dispose();
    }

    private void EnsureThread()
    {
        if (_thread != null)
        {
            return;
        }

        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "KeyPeck MouseHook",
        };
        _thread.Start();
        _threadReady.Wait(1000);
    }

    private void ThreadMain()
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        NativeMethods.PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
        _threadReady.Set();

        while (NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.message == WmInstall)
            {
                InstallOnThread();
                _opDone.Set();
                continue;
            }

            if (message.message == WmUninstall)
            {
                UninstallOnThread();
                _opDone.Set();
                continue;
            }

            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }

        UninstallOnThread();
    }

    private void InstallOnThread()
    {
        if (_hook == IntPtr.Zero)
        {
            _hook = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_MOUSE_LL,
                Marshal.GetFunctionPointerForDelegate(_proc),
                NativeMethods.GetModuleHandleW(null),
                0);
        }
    }

    private void UninstallOnThread()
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
        if (nCode >= 0 && hook != null)
        {
            var message = wParam.ToInt32();
            if (message is NativeMethods.WM_LBUTTONDOWN
                or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN
                or NativeMethods.WM_XBUTTONDOWN
                or NativeMethods.WM_MOUSEWHEEL
                or NativeMethods.WM_MOUSEHWHEEL)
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
