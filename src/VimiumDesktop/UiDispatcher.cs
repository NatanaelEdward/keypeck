using System.Collections.Concurrent;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class UiDispatcher
{
    public const uint WmDispatch = NativeMethods.WM_APP + 1;

    private readonly ConcurrentQueue<Action> _queue = new();
    private IntPtr _hwnd;

    public void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
        if (!_queue.IsEmpty)
        {
            NativeMethods.PostMessageW(hwnd, WmDispatch, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void Post(Action action)
    {
        _queue.Enqueue(action);
        var hwnd = _hwnd;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.PostMessageW(hwnd, WmDispatch, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public void Drain()
    {
        while (_queue.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                DebugLog.Write("Dispatch exception: " + ex);
            }
        }
    }
}
