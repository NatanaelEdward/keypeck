using System.Runtime.InteropServices;
using KeyPeck.Native;

namespace KeyPeck;

// The low-level mouse hook lives on its own message-loop thread so mouse input
// never waits on overlay rendering or other UI-thread work.
internal sealed class MouseHook : IDisposable
{
    private const uint WmInstall = NativeMethods.WM_APP + 10;
    private const uint WmUninstall = NativeMethods.WM_APP + 11;
    private static volatile MouseHook? _current;
    private readonly NativeMethods.LowLevelMouseProc _proc;
    private readonly ManualResetEventSlim _threadReady = new(false);
    private readonly ManualResetEventSlim _opDone = new(false);
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private volatile bool _disposed;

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
        var threadId = Volatile.Read(ref _threadId);
        if (_disposed || threadId == 0)
        {
            return;
        }

        try
        {
            _current = this;
            _opDone.Reset();
            NativeMethods.PostThreadMessageW(threadId, WmInstall, IntPtr.Zero, IntPtr.Zero);
            _opDone.Wait(500);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Uninstall()
    {
        var threadId = Volatile.Read(ref _threadId);
        if (threadId != 0 && !_disposed)
        {
            try
            {
                _opDone.Reset();
                NativeMethods.PostThreadMessageW(threadId, WmUninstall, IntPtr.Zero, IntPtr.Zero);
                _opDone.Wait(500);
            }
            catch (ObjectDisposedException)
            {
            }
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
        var thread = _thread;
        _thread = null;
        if (thread != null)
        {
            var threadId = Volatile.Read(ref _threadId);
            if (threadId == 0)
            {
                try
                {
                    _threadReady.Wait(1000);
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

            var joined = thread.Join(1000);
            if (!joined && threadId != 0)
            {
                NativeMethods.PostThreadMessageW(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                joined = thread.Join(500);
            }

            Volatile.Write(ref _threadId, 0);
            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }

            // An unjoined background thread may still signal these; only dispose after it exits.
            // shortcut: a stuck hook thread leaks these two events for process lifetime; upgrade to a non-blocking hook teardown if hook callbacks can block.
            if (joined)
            {
                _threadReady.Dispose();
                _opDone.Dispose();
            }
        }
        else
        {
            Volatile.Write(ref _threadId, 0);
            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }

            _threadReady.Dispose();
            _opDone.Dispose();
        }
    }

    private void EnsureThread()
    {
        if (_thread != null)
        {
            return;
        }

        var thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "KeyPeck MouseHook",
        };
        _thread = thread;
        thread.Start();
        try
        {
            _threadReady.Wait(1000);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ThreadMain()
    {
        Volatile.Write(ref _threadId, NativeMethods.GetCurrentThreadId());
        NativeMethods.PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
        TrySet(_threadReady);

        while (!_disposed && NativeMethods.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.message == WmInstall)
            {
                InstallOnThread();
                TrySet(_opDone);
                continue;
            }

            if (message.message == WmUninstall)
            {
                UninstallOnThread();
                TrySet(_opDone);
                continue;
            }

            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessageW(ref message);
        }

        UninstallOnThread();
    }

    private void InstallOnThread()
    {
        _current = this;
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

    private static void TrySet(ManualResetEventSlim handle)
    {
        try
        {
            handle.Set();
        }
        catch (ObjectDisposedException)
        {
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
