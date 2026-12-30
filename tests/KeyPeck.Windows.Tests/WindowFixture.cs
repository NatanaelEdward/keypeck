using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace KeyPeck.Windows.Tests;

internal sealed class WindowFixture : IDisposable
{
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_NCDESTROY = 0x0082;
    private const uint WM_APP = 0x8000;
    private const uint WM_QUIT = 0x0012;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_BORDER = 0x00800000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_TABSTOP = 0x00010000;
    private const uint BS_PUSHBUTTON = 0;
    private const uint SW_SHOW = 5;
    private const uint SW_SHOWNOACTIVATE = 4;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint BN_CLICKED = 0;
    private const int GWLP_USERDATA = -21;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private static readonly object ClassGate = new();
    private static readonly string ClassName = "KeyPeckTestWindow_" + Guid.NewGuid().ToString("N");
    private static readonly WndProc WindowProcDelegate = WindowProc;
    private static bool _classRegistered;

    private readonly ConcurrentQueue<Action> _actions = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread _thread;
    private readonly bool _visible;
    private IntPtr _window;
    private uint _threadId;
    private Exception? _startupError;
    private int _leftClicks;
    private int _rightClicks;
    private int _commandClicks;
    private bool _disposed;

    public WindowFixture(bool visible = false, int x = 120, int y = 120, int width = 360, int height = 240)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        _visible = visible;
        EnsureClass();
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "KeyPeckTestWindow",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Wait(5000))
        {
            throw new TimeoutException("Test window thread did not start.");
        }

        if (_startupError != null)
        {
            throw new InvalidOperationException("Test window creation failed.", _startupError);
        }
    }

    public IntPtr Handle
    {
        get
        {
            Invoke(() => { });
            return _window;
        }
    }

    public int X { get; }

    public int Y { get; }

    public int Width { get; }

    public int Height { get; }

    public int CenterX => X + (Width / 2);

    public int CenterY => Y + (Height / 2);

    public bool IsAlive => Invoke(() => _window != IntPtr.Zero && IsWindow(_window));

    public int LeftClicks => Volatile.Read(ref _leftClicks);

    public int RightClicks => Volatile.Read(ref _rightClicks);

    public int CommandClicks => Volatile.Read(ref _commandClicks);

    public IntPtr CreateButton(string text, int x, int y, int width, int height) =>
        Invoke(() => CreateWindowExW(
            0,
            "BUTTON",
            text,
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON,
            x,
            y,
            width,
            height,
            _window,
            new IntPtr(42),
            GetModuleHandleW(null),
            IntPtr.Zero));

    public void Show(bool activate = false) =>
        Invoke(() => ShowWindow(_window, activate ? SW_SHOW : SW_SHOWNOACTIVATE));

    public void Move(int x, int y, int width, int height, bool topmost = false) =>
        Invoke(() =>
        {
            SetWindowPos(
                _window,
                topmost ? HWND_TOPMOST : IntPtr.Zero,
                x,
                y,
                width,
                height,
                SWP_NOACTIVATE | SWP_SHOWWINDOW);
        });

    public bool TryBringToForeground() => Invoke(() =>
    {
        ShowWindow(_window, SW_SHOW);
        var foreground = GetForegroundWindow();
        var foregroundThread = GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0
            && foregroundThread != currentThread
            && AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(_window);
            SetForegroundWindow(_window);
            SetFocus(_window);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        return GetForegroundWindow() == _window;
    });

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            Invoke(() =>
            {
                if (_window != IntPtr.Zero && IsWindow(_window))
                {
                    DestroyWindow(_window);
                }
            });
        }
        catch
        {
        }

        PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(2000);
        _ready.Dispose();
    }

    private void ThreadMain()
    {
        try
        {
            PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
            _threadId = GetCurrentThreadId();
            _window = CreateWindowExW(
                0,
                ClassName,
                "KeyPeck Test Window",
                WS_POPUP | WS_BORDER | (_visible ? WS_VISIBLE : 0),
                X,
                Y,
                Width,
                Height,
                IntPtr.Zero,
                IntPtr.Zero,
                GetModuleHandleW(null),
                IntPtr.Zero);
            if (_window == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateWindowExW failed: " + Marshal.GetLastWin32Error());
            }

            SetWindowLongPtrW(_window, GWLP_USERDATA, GCHandle.ToIntPtr(GCHandle.Alloc(this)));
            _ready.Set();
            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                if (message.message == WM_APP)
                {
                    while (_actions.TryDequeue(out var action))
                    {
                        action();
                    }

                    continue;
                }

                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
        }
        catch (Exception ex)
        {
            _startupError = ex;
            _ready.Set();
        }
    }

    private void Invoke(Action action)
    {
        if (Environment.CurrentManagedThreadId == (int)_threadId)
        {
            action();
            return;
        }

        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        _actions.Enqueue(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        PostThreadMessageW(_threadId, WM_APP, IntPtr.Zero, IntPtr.Zero);
        if (!done.Wait(5000))
        {
            throw new TimeoutException("Test window action timed out.");
        }

        if (error != null)
        {
            throw new AggregateException(error);
        }
    }

    private T Invoke<T>(Func<T> action)
    {
        T result = default!;
        Invoke(() =>
        {
            result = action();
        });
        return result;
    }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered)
            {
                return;
            }

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProcDelegate),
                hInstance = GetModuleHandleW(null),
                lpszClassName = ClassName,
            };
            if (RegisterClassExW(ref wc) == 0)
            {
                throw new InvalidOperationException("RegisterClassExW failed: " + Marshal.GetLastWin32Error());
            }

            _classRegistered = true;
        }
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var ptr = GetWindowLongPtrW(hwnd, GWLP_USERDATA);
        if (ptr != IntPtr.Zero)
        {
            try
            {
                var fixture = (WindowFixture)GCHandle.FromIntPtr(ptr).Target!;
                switch (msg)
                {
                    case WM_LBUTTONUP:
                        Interlocked.Increment(ref fixture._leftClicks);
                        return IntPtr.Zero;
                    case WM_RBUTTONUP:
                        Interlocked.Increment(ref fixture._rightClicks);
                        return IntPtr.Zero;
                    case WM_COMMAND:
                        if (((long)wParam >> 16) == BN_CLICKED)
                        {
                            Interlocked.Increment(ref fixture._commandClicks);
                        }

                        return IntPtr.Zero;
                }
            }
            catch
            {
            }
        }

        if (msg == WM_NCDESTROY && ptr != IntPtr.Zero)
        {
            GCHandle.FromIntPtr(ptr).Free();
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public readonly record struct NativePoint(int X, int Y);

    public static NativePoint CaptureCursor()
    {
        GetCursorPos(out var point);
        return new NativePoint(point.X, point.Y);
    }

    public static void RestoreCursor(NativePoint point) => SetCursorPos(point.X, point.Y);

    public static void MoveCursor(int x, int y) => SetCursorPos(x, y);

    public static void SendKey(ushort vk, bool down)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = down ? 0u : 2u,
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    public static void RestoreForeground(IntPtr foreground)
    {
        if (foreground != IntPtr.Zero && IsWindow(foreground))
        {
            SetForegroundWindow(foreground);
        }
    }

    public static IntPtr GetForeground() => GetForegroundWindow();

    public static (int Left, int Top, int Right, int Bottom) GetScreenBounds(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var rect);
        return (rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, uint nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] inputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out MSG message, IntPtr hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG message, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
}
