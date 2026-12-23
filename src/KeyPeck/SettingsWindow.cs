using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal static class SettingsWindow
{
    private const string ClassName = "KeyPeckSettings";
    private const uint IdShiftF = 101;
    private const uint IdAltSemicolon = 102;
    private const uint IdSkipBrowsers = 103;
    private const uint IdExtra = 104;
    private const uint IdSave = 105;
    private const uint IdCancel = 106;
    private const uint IdValidation = 107;
    private const uint IdStartWithWindows = 108;
    private const uint IdOk = 1;
    private const uint IdDialogCancel = 2;
    private const int WmCtlColorStatic = 0x0138;
    private const int BkModeTransparent = 1;
    private const int ColorBtnFace = 15;
    private const int DefaultCharset = 1;
    private const int CleartypeQuality = 5;

    private static readonly NativeMethods.WndProc WindowProcDelegate = SettingsWndProc;
    private static bool _classRegistered;
    private static IntPtr _hwnd;
    private static IntPtr _shiftFCheck;
    private static IntPtr _altSemicolonCheck;
    private static IntPtr _skipBrowsersCheck;
    private static IntPtr _startWithWindowsCheck;
    private static IntPtr _extraBox;
    private static IntPtr _validation;
    private static IntPtr _font;
    private static Action? _onClosed;
    private static Func<AppSettings, bool>? _onSave;
    private static AppSettings? _current;
    private static double _scale = 1.0;

    public static IntPtr Handle => _hwnd;

    public static void Show(IntPtr owner, AppSettings current, Func<AppSettings, bool> onSave, Action onClosed)
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(_hwnd);
            return;
        }

        _onSave = onSave;
        _onClosed = onClosed;
        _current = current.Clone();
        var dpi = NativeMethods.GetDpiForSystem();
        _scale = dpi / 96.0;
        EnsureClassRegistered();

        var hInstance = NativeMethods.GetModuleHandleW(null);
        _hwnd = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_DLGMODALFRAME,
            ClassName,
            "KeyPeck Settings",
            NativeMethods.WS_CAPTION | NativeMethods.WS_SYSMENU,
            unchecked((int)0x80000000),
            unchecked((int)0x80000000),
            S(464),
            S(494),
            owner,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            DebugLog.Write($"SettingsWindow create failed err={Marshal.GetLastWin32Error()}");
            return;
        }

        DebugLog.Write($"SettingsWindow created hwnd=0x{_hwnd.ToInt64():X}");

        var fontHeight = -(int)Math.Round(9.0 * dpi / 72.0);
        _font = NativeMethods.CreateFontW(
            fontHeight,
            0,
            0,
            0,
            400,
            0,
            0,
            0,
            DefaultCharset,
            0,
            0,
            CleartypeQuality,
            0,
            "Segoe UI");

        CreateStatic("Triggers", 16, 14, 420, 20);
        _shiftFCheck = CreateCheckBox("Enable Shift+F (passes through while typing in a text field)", 16, 40, 430, 22, IdShiftF);
        _altSemicolonCheck = CreateCheckBox("Enable Alt+; fallback trigger (never blocked by typing)", 16, 66, 430, 22, IdAltSemicolon);
        _skipBrowsersCheck = CreateCheckBox("Skip web browsers (Chrome, Edge, Firefox, Brave, Opera, Vivaldi)", 16, 92, 430, 22, IdSkipBrowsers);
        CreateStatic("Skipped browsers keep using your Vimium extension.", 34, 116, 410, 18);
        _startWithWindowsCheck = CreateCheckBox("Start KeyPeck with Windows", 16, 140, 430, 22, IdStartWithWindows);
        CreateStatic("Extra apps to skip", 16, 172, 420, 20);
        CreateStatic("One process name per line (for example: notepad or excel.exe).", 16, 194, 430, 18);

        _extraBox = CreateControl(
            "EDIT",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_BORDER | NativeMethods.WS_VSCROLL
                | NativeMethods.WS_TABSTOP | NativeMethods.ES_MULTILINE | NativeMethods.ES_AUTOVSCROLL | NativeMethods.ES_WANTRETURN,
            16,
            216,
            432,
            116,
            IdExtra);

        _validation = CreateStatic(string.Empty, 16, 338, 432, 20);
        CreateStatic("Ctrl+Alt+F12 pauses. Safe profile passes j/k, Alt+J/K, gi, H/L through; Full profile runs those when enabled. Tray > Skip this app skips the current app. Shift+label right-clicks, Alt+label single-clicks.", 16, 362, 432, 44);
        CreateControl("BUTTON", "Save", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_DEFPUSHBUTTON, 270, 412, 84, 28, IdSave);
        CreateControl("BUTTON", "Cancel", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP, 362, 412, 84, 28, IdCancel);

        SetCheck(_shiftFCheck, current.UseShiftF);
        SetCheck(_altSemicolonCheck, current.UseAltSemicolon);
        SetCheck(_skipBrowsersCheck, current.SkipBrowsers);
        SetCheck(_startWithWindowsCheck, StartupRegistration.IsEnabled());
        NativeMethods.SetWindowTextW(_extraBox, string.Join("\r\n", current.ExtraSkippedProcesses));

        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOW);
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
        NativeMethods.SetForegroundWindow(_hwnd);
        NativeMethods.SetFocus(_shiftFCheck);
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
            hbrBackground = NativeMethods.ColorBtnFace,
            lpszClassName = ClassName,
        };
        var atom = NativeMethods.RegisterClassExW(ref wc);
        DebugLog.Write($"SettingsWindow RegisterClass atom={atom} err={Marshal.GetLastWin32Error()}");
        _classRegistered = true;
    }

    private static IntPtr CreateControl(string className, string text, uint style, int x, int y, int width, int height, uint id)
    {
        var control = NativeMethods.CreateWindowExW(
            0,
            className,
            text,
            style,
            S(x),
            S(y),
            S(width),
            S(height),
            _hwnd,
            new IntPtr((int)id),
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (control != IntPtr.Zero && _font != IntPtr.Zero)
        {
            NativeMethods.SendMessageW(control, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        }

        return control;
    }

    private static IntPtr CreateStatic(string text, int x, int y, int width, int height) =>
        CreateControl("STATIC", text, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_NOPREFIX, x, y, width, height, 0);

    private static IntPtr CreateCheckBox(string text, int x, int y, int width, int height, uint id) =>
        CreateControl("BUTTON", text, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX, x, y, width, height, id);

    private static int S(int value) => (int)Math.Round(value * _scale);

    private static void SetCheck(IntPtr control, bool value) =>
        NativeMethods.SendMessageW(control, NativeMethods.BM_SETCHECK, new IntPtr(value ? NativeMethods.BST_CHECKED : NativeMethods.BST_UNCHECKED), IntPtr.Zero);

    private static bool GetCheck(IntPtr control) =>
        NativeMethods.SendMessageW(control, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64() == NativeMethods.BST_CHECKED;

    private static IntPtr SettingsWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_COMMAND:
            {
                var id = (uint)(wParam.ToInt64() & 0xFFFF);
                var code = (uint)((wParam.ToInt64() >> 16) & 0xFFFF);
                if (code == 0)
                {
                    if (id is IdShiftF or IdAltSemicolon or IdSkipBrowsers or IdStartWithWindows)
                    {
                        NativeMethods.SetWindowTextW(_validation, string.Empty);
                    }
                    else if (id == IdSave || id == IdOk)
                    {
                        Save();
                    }
                    else if (id == IdCancel || id == IdDialogCancel)
                    {
                        NativeMethods.DestroyWindow(hWnd);
                    }
                }

                return IntPtr.Zero;
            }

            case NativeMethods.WM_CLOSE:
                NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_DESTROY:
                if (_font != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(_font);
                    _font = IntPtr.Zero;
                }

                _hwnd = IntPtr.Zero;
                _shiftFCheck = IntPtr.Zero;
                _altSemicolonCheck = IntPtr.Zero;
                _skipBrowsersCheck = IntPtr.Zero;
                _startWithWindowsCheck = IntPtr.Zero;
                _extraBox = IntPtr.Zero;
                _validation = IntPtr.Zero;
                _onSave = null;
                _current = null;
                var closed = _onClosed;
                _onClosed = null;
                closed?.Invoke();
                return IntPtr.Zero;

            case WmCtlColorStatic:
                NativeMethods.SetBkMode(wParam, BkModeTransparent);
                return NativeMethods.GetSysColorBrush(ColorBtnFace);

            default:
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    private static void Save()
    {
        var length = NativeMethods.GetWindowTextLengthW(_extraBox);
        var builder = new StringBuilder(Math.Max(0, length) + 2);
        NativeMethods.GetWindowTextW(_extraBox, builder, builder.Capacity);
        var lines = builder.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        var ui = new AppSettings
        {
            UseShiftF = GetCheck(_shiftFCheck),
            UseAltSemicolon = GetCheck(_altSemicolonCheck),
            SkipBrowsers = GetCheck(_skipBrowsersCheck),
            ExtraSkippedProcesses = AppSettings.NormalizeProcesses(lines),
        };
        var updated = SettingsMerge.ApplyUiFields(_current ?? new AppSettings(), ui);
        if (!updated.HasEnabledTrigger)
        {
            NativeMethods.SetWindowTextW(_validation, "Enable at least one valid trigger (built-in or custom).");
            return;
        }

        if (_onSave?.Invoke(updated) == false)
        {
            return;
        }

        var startWithWindows = GetCheck(_startWithWindowsCheck);
        if (StartupPolicy.NeedsUpdate(
                startWithWindows,
                StartupRegistration.IsEnabled(),
                StartupRegistration.HasValue())
            && !StartupRegistration.TrySetEnabled(startWithWindows, out var startupError))
        {
            NativeMethods.SetWindowTextW(_validation, startupError ?? "Could not update the startup setting.");
            return;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }
}
