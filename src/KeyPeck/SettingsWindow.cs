using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal static class SettingsWindow
{
    private const string ClassName = "KeyPeckSettings";
    private const string ContentClassName = "KeyPeckSettingsContent";
    private const uint IdOk = 1;
    private const uint IdDialogCancel = 2;

    private const uint IdSafe = 101;
    private const uint IdFull = 102;
    private const uint IdShiftF = 110;
    private const uint IdAltSemicolon = 111;
    private const uint IdCustomTriggers = 112;
    private const uint IdScrollKeys = 120;
    private const uint IdCenterScrollKeys = 121;
    private const uint IdNavigationKeys = 122;
    private const uint IdFocusInput = 123;
    private const uint IdSkipBrowsers = 130;
    private const uint IdAutoPause = 131;
    private const uint IdSubgrid = 132;
    private const uint IdOnlyForeground = 133;
    private const uint IdDebugLog = 134;
    private const uint IdStartWithWindows = 135;
    private const uint IdBadgeScale = 136;
    private const uint IdProcessCombo = 140;
    private const uint IdModeCombo = 141;
    private const uint IdAddUpdate = 142;
    private const uint IdAppList = 143;
    private const uint IdRemoveSelected = 144;
    private const uint IdReleases = 150;
    private const uint IdResetDefaults = 151;
    private const uint IdSave = 160;
    private const uint IdCancel = 161;
    private const uint IdValidation = 170;

    private const int LogicalClientWidth = 604;
    private const int ContentHeightLogical = 466;
    private const int FooterHeightLogical = 52;

    private const int WmCtlColorStatic = 0x0138;
    private const int BkModeTransparent = 1;
    private const int ColorBtnFace = 15;
    private const int DefaultCharset = 1;
    private const int CleartypeQuality = 5;
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;

    private const uint WindowStyle = NativeMethods.WS_CAPTION | NativeMethods.WS_SYSMENU | NativeMethods.WS_CLIPCHILDREN;

    private static readonly NativeMethods.WndProc WindowProcDelegate = SettingsWndProc;
    private static readonly NativeMethods.WndProc ContentProcDelegate = ContentWndProc;
    private static bool _classRegistered;
    private static bool _contentClassRegistered;
    private static IntPtr _hwnd;
    private static IntPtr _content;
    private static IntPtr _font;
    private static double _scale = 1.0;
    private static int _dpi = 96;

    private static Action? _onClosed;
    private static Func<AppSettings, bool>? _onSave;
    private static AppSettings? _current;
    private static Draft? _draft;
    private static List<string> _runningNames = new();
    private static readonly List<ControlEntry> Controls = new();
    private static readonly List<ControlEntry> TabStops = new();
    private static int _scrollOffset;
    private static bool _scrollBarShown;
    private static bool _updatingLayout;
    private static bool _applyingDraft;
    private static bool _layoutStacked;
    private static int _layoutContentHeightLogical = SettingsLayout.TwoColumnContentHeightLogical;
    private static uint _focusedId = IdSafe;

    private static IntPtr _safeRadio;
    private static IntPtr _fullRadio;
    private static IntPtr _shiftFCheck;
    private static IntPtr _altSemicolonCheck;
    private static IntPtr _customTriggers;
    private static IntPtr _scrollKeysCheck;
    private static IntPtr _centerScrollKeysCheck;
    private static IntPtr _navigationKeysCheck;
    private static IntPtr _focusInputCheck;
    private static IntPtr _skipBrowsersCheck;
    private static IntPtr _autoPauseCheck;
    private static IntPtr _subgridCheck;
    private static IntPtr _onlyForegroundCheck;
    private static IntPtr _debugLogCheck;
    private static IntPtr _startWithWindowsCheck;
    private static IntPtr _badgeEdit;
    private static IntPtr _processCombo;
    private static IntPtr _modeCombo;
    private static IntPtr _appList;
    private static IntPtr _validation;

    public static IntPtr Handle => _hwnd;

    public static bool HandlePageKey(int virtualKey)
    {
        if (!_scrollBarShown || (virtualKey != VkPrior && virtualKey != VkNext))
        {
            return false;
        }

        HandleVScroll(new IntPtr(virtualKey == VkPrior ? NativeMethods.SB_PAGEUP : NativeMethods.SB_PAGEDOWN));
        return true;
    }

    private sealed class ControlEntry
    {
        public IntPtr Handle;
        public uint Id;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public bool Footer;
        public bool Annotated;
    }

    private sealed class Draft
    {
        public UserProfile Profile;
        public bool UseShiftF;
        public bool UseAltSemicolon;
        public bool EnableScrollKeys;
        public bool EnableCenterScrollKeys;
        public bool EnableNavigationKeys;
        public bool EnableFocusInput;
        public bool SkipBrowsers;
        public bool AutoPauseForScreenReader;
        public bool SubgridInNudge;
        public bool OnlyForeground;
        public bool DebugLog;
        public string BadgeScaleText = "1.0";
        public bool StartWithWindows;
        public List<KeyValuePair<string, AppMode>> Entries = new();
        public int AppListSelection = -1;
        public string ProcessText = string.Empty;
        public int ModeIndex;
        public string ValidationText = string.Empty;
    }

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
        _runningNames = ProcessCatalog.RunningNames();
        _draft = CreateDraft(_current);
        _focusedId = _draft.Profile == UserProfile.Full ? IdFull : IdSafe;
        _scrollOffset = 0;
        _scrollBarShown = false;
        _layoutStacked = false;
        _layoutContentHeightLogical = SettingsLayout.TwoColumnContentHeightLogical;
        _updatingLayout = false;
        _dpi = (int)NativeMethods.GetDpiForSystem();
        if (_dpi <= 0)
        {
            _dpi = 96;
        }

        _scale = _dpi / 96.0;
        EnsureClassRegistered();

        var work = GetWorkArea(owner);
        var rect = ComputeWindowRect(work, _dpi, null);
        _hwnd = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_DLGMODALFRAME,
            ClassName,
            "KeyPeck Settings",
            WindowStyle,
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            owner,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            DebugLog.Write($"SettingsWindow create failed err={Marshal.GetLastWin32Error()}");
            _current = null;
            _draft = null;
            _onSave = null;
            _onClosed = null;
            return;
        }

        var actualDpi = (int)NativeMethods.GetDpiForWindow(_hwnd);
        if (actualDpi > 0 && actualDpi != _dpi)
        {
            _dpi = actualDpi;
            _scale = _dpi / 96.0;
            work = GetWorkArea(_hwnd);
            rect = ComputeWindowRect(work, _dpi, null);
            NativeMethods.SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                rect.Left,
                rect.Top,
                rect.Right - rect.Left,
                rect.Bottom - rect.Top,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        DebugLog.Write($"SettingsWindow created hwnd=0x{_hwnd.ToInt64():X} dpi={_dpi}");

        CreateControls(_draft);
        UpdateLayout();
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
        NativeMethods.SetFocus(GetFocusTarget());
    }

    private static Draft CreateDraft(AppSettings current) => new()
    {
        Profile = current.Profile,
        UseShiftF = current.UseShiftF,
        UseAltSemicolon = current.UseAltSemicolon,
        EnableScrollKeys = current.EnableScrollKeys,
        EnableCenterScrollKeys = current.EnableCenterScrollKeys,
        EnableNavigationKeys = current.EnableNavigationKeys,
        EnableFocusInput = current.EnableFocusInput,
        SkipBrowsers = current.SkipBrowsers,
        AutoPauseForScreenReader = current.AutoPauseForScreenReader,
        SubgridInNudge = current.SubgridInNudge,
        OnlyForeground = current.OnlyForeground,
        DebugLog = current.DebugLog,
        BadgeScaleText = current.BadgeScale.ToString("0.0##", CultureInfo.InvariantCulture),
        StartWithWindows = StartupRegistration.IsEnabled(),
        Entries = PerAppModeEditor.BuildEntries(current),
        ProcessText = string.Empty,
        ModeIndex = 0,
    };

    private static void EnsureClassRegistered()
    {
        var hInstance = NativeMethods.GetModuleHandleW(null);
        var cursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW);
        if (!_classRegistered)
        {
            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WindowProcDelegate),
                hInstance = hInstance,
                hCursor = cursor,
                hbrBackground = NativeMethods.ColorBtnFace,
                lpszClassName = ClassName,
            };
            var atom = NativeMethods.RegisterClassExW(ref wc);
            DebugLog.Write($"SettingsWindow RegisterClass atom={atom} err={Marshal.GetLastWin32Error()}");
            _classRegistered = true;
        }

        if (!_contentClassRegistered)
        {
            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(ContentProcDelegate),
                hInstance = hInstance,
                hCursor = cursor,
                hbrBackground = NativeMethods.ColorBtnFace,
                lpszClassName = ContentClassName,
            };
            var atom = NativeMethods.RegisterClassExW(ref wc);
            DebugLog.Write($"SettingsWindow RegisterClass content atom={atom} err={Marshal.GetLastWin32Error()}");
            _contentClassRegistered = true;
        }
    }

    private static void EnsureContentWindow()
    {
        if (_content != IntPtr.Zero || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _content = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_CONTROLPARENT,
            ContentClassName,
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPCHILDREN | NativeMethods.WS_CLIPSIBLINGS,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (_content == IntPtr.Zero)
        {
            DebugLog.Write($"SettingsWindow content container create failed err={Marshal.GetLastWin32Error()}");
        }
    }

    private static IntPtr ContentWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_COMMAND:
            case (uint)NativeMethods.WM_MOUSEWHEEL:
                if (_hwnd != IntPtr.Zero)
                {
                    return NativeMethods.SendMessageW(_hwnd, msg, wParam, lParam);
                }

                return IntPtr.Zero;

            case WmCtlColorStatic:
                NativeMethods.SetBkMode(wParam, BkModeTransparent);
                return NativeMethods.GetSysColorBrush(ColorBtnFace);

            default:
                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    private static int S(int value) => (int)Math.Round(value * _scale);

    private static int Px(int value, double scale) => (int)Math.Round(value * scale);

    private static NativeMethods.RECT GetWorkArea(IntPtr hwnd, NativeMethods.RECT? suggested = null)
    {
        var monitor = IntPtr.Zero;
        if (suggested is { } target && target.Right > target.Left && target.Bottom > target.Top)
        {
            var rect = target;
            monitor = NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST);
        }

        if (monitor == IntPtr.Zero)
        {
            monitor = hwnd != IntPtr.Zero
                ? NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST)
                : NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = 0, Y = 0 }, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        }

        if (monitor != IntPtr.Zero)
        {
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfoW(monitor, ref info))
            {
                return info.rcWork;
            }
        }

        var bounds = Monitors.Enumerate()[0].Bounds;
        return new NativeMethods.RECT
        {
            Left = bounds.X,
            Top = bounds.Y,
            Right = bounds.X + bounds.Width,
            Bottom = bounds.Y + bounds.Height,
        };
    }

    private static NativeMethods.RECT ComputeWindowRect(NativeMethods.RECT work, int dpi, NativeMethods.RECT? suggested)
    {
        var scale = dpi / 96.0;
        var desired = new NativeMethods.RECT
        {
            Left = 0,
            Top = 0,
            Right = Px(LogicalClientWidth, scale),
            Bottom = Px(ContentHeightLogical + FooterHeightLogical, scale),
        };
        if (!NativeMethods.AdjustWindowRectExForDpi(
                ref desired,
                WindowStyle,
                false,
                NativeMethods.WS_EX_DLGMODALFRAME,
                (uint)dpi))
        {
            desired.Right += Px(16, scale);
            desired.Bottom += Px(39, scale);
        }

        var desiredWidth = desired.Right - desired.Left;
        var desiredHeight = desired.Bottom - desired.Top;
        var workWidth = work.Right - work.Left;
        var workHeight = work.Bottom - work.Top;
        if (workWidth <= 0 || workHeight <= 0)
        {
            work = new NativeMethods.RECT { Left = 0, Top = 0, Right = desiredWidth, Bottom = desiredHeight };
            workWidth = desiredWidth;
            workHeight = desiredHeight;
        }

        var width = desiredWidth;
        var height = desiredHeight;
        var x = work.Left + ((workWidth - width) / 2);
        var y = work.Top + ((workHeight - height) / 2);
        if (suggested is { } target)
        {
            var targetWidth = target.Right - target.Left;
            var targetHeight = target.Bottom - target.Top;
            width = Math.Max(width, targetWidth);
            height = Math.Max(height, targetHeight);
            x = target.Left;
            y = target.Top;
        }

        width = Math.Clamp(width, Math.Min(desiredWidth, workWidth), workWidth);
        height = Math.Clamp(height, Math.Min(desiredHeight, workHeight), workHeight);
        x = Math.Clamp(x, work.Left, work.Right - width);
        y = Math.Clamp(y, work.Top, work.Bottom - height);
        return new NativeMethods.RECT { Left = x, Top = y, Right = x + width, Bottom = y + height };
    }

    private static void CreateControls(Draft draft)
    {
        if (_font != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_font);
            _font = IntPtr.Zero;
        }

        var fontHeight = -(int)Math.Round(9.0 * _dpi / 72.0);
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

        EnsureContentWindow();
        Controls.Clear();
        TabStops.Clear();
        ResetHandles();

        const uint childStatic = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_NOPREFIX;
        const uint childCheck = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX | NativeMethods.BS_NOTIFY;
        const uint childButton = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_NOTIFY;
        const uint childEdit = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.WS_BORDER | NativeMethods.ES_AUTOHSCROLL;
        const uint childReadOnly = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.WS_BORDER
            | NativeMethods.WS_VSCROLL | NativeMethods.ES_MULTILINE | NativeMethods.ES_READONLY | NativeMethods.ES_AUTOVSCROLL;

        AddControl("STATIC", "Profile", childStatic, 16, 8, SettingsLayout.LeftColumnWidth, 15, 0);
        _safeRadio = AddControl("BUTTON", "Safe", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.WS_GROUP | NativeMethods.BS_AUTORADIOBUTTON | NativeMethods.BS_NOTIFY, 16, 24, 286, 17, IdSafe);
        _fullRadio = AddControl("BUTTON", "Full", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTORADIOBUTTON | NativeMethods.BS_NOTIFY, 16, 42, 286, 17, IdFull);
        AddControl("STATIC", "Safe passes global keys through to apps. Full runs the actions you enable below. Hints work in both profiles.", childStatic, 16, 61, 286, 30, 0);
        AddControl("STATIC", "Triggers", childStatic, 16, 95, 286, 15, 0);
        _shiftFCheck = AddControl("BUTTON", "Enable Shift+F (passes through while typing)", childCheck | NativeMethods.WS_GROUP, 16, 111, 286, 17, IdShiftF);
        _altSemicolonCheck = AddControl("BUTTON", "Enable Alt+; fallback trigger", childCheck, 16, 129, 286, 17, IdAltSemicolon);
        var customSummary = BuildCustomTriggerSummary(_current ?? new AppSettings());
        _customTriggers = AddControl(
            "EDIT",
            customSummary,
            childReadOnly,
            16,
            148,
            286,
            44,
            IdCustomTriggers,
            accessibleName: "Custom triggers (settings.json)");
        AddControl("STATIC", "Global actions (Full profile required)", childStatic, 16, 198, 286, 15, 0);
        _scrollKeysCheck = AddControl("BUTTON", "Enable j/k scroll", childCheck | NativeMethods.WS_GROUP, 16, 214, 286, 17, IdScrollKeys);
        _centerScrollKeysCheck = AddControl("BUTTON", "Enable Alt+J/K centered scroll (works while typing)", childCheck, 16, 232, 286, 17, IdCenterScrollKeys);
        _navigationKeysCheck = AddControl("BUTTON", "Enable H/L back/forward", childCheck, 16, 250, 286, 17, IdNavigationKeys);
        _focusInputCheck = AddControl("BUTTON", "Enable gi focus input", childCheck, 16, 268, 286, 17, IdFocusInput);
        AddControl("STATIC", "Options", childStatic, 16, 289, 286, 15, 0);
        _skipBrowsersCheck = AddControl(
            "BUTTON",
            "Skip web browsers",
            childCheck | NativeMethods.WS_GROUP,
            16,
            305,
            286,
            17,
            IdSkipBrowsers,
            accessibleName: "Skip web browsers (Chrome, Edge, Firefox, Brave, Opera, Vivaldi, and common forks)");
        AddControl("STATIC", "(Chrome, Edge, Firefox, Brave, Opera, Vivaldi, and common forks)", childStatic, 16, 323, 286, 28, 0);
        _autoPauseCheck = AddControl("BUTTON", "Auto-pause for screen readers", childCheck, 16, 353, 286, 17, IdAutoPause);
        _subgridCheck = AddControl("BUTTON", "Subgrid in nudge mode", childCheck, 16, 371, 286, 17, IdSubgrid);
        _onlyForegroundCheck = AddControl("BUTTON", "Only label the foreground window", childCheck, 16, 389, 286, 17, IdOnlyForeground);
        _debugLogCheck = AddControl("BUTTON", "Enable debug log (KEYPECK_DEBUG also enables it)", childCheck, 16, 407, 286, 17, IdDebugLog);
        _startWithWindowsCheck = AddControl("BUTTON", "Start KeyPeck with Windows", childCheck, 16, 425, 286, 17, IdStartWithWindows);
        AddControl("STATIC", "Badge scale:", childStatic, 16, 445, 98, 20, 0);
        _badgeEdit = AddControl("EDIT", string.Empty, childEdit, 118, 443, 56, 22, IdBadgeScale, accessibleName: "Badge scale");

        var rightX = SettingsLayout.RightColumnX;
        var rightWidth = SettingsLayout.RightColumnWidth;
        var modeX = rightX + 158;
        AddControl("STATIC", "Per-app modes", childStatic, rightX, 8, rightWidth, 15, 0);
        AddControl("STATIC", "Pick a running app or type a process name. Full runs enabled actions, HintsOnly allows triggers, Skip blocks unguarded triggers and scans; guarded Shift+F still types.", childStatic, rightX, 25, rightWidth, 42, 0);
        AddControl("STATIC", "Process", childStatic, rightX, 70, 150, 15, 0);
        AddControl("STATIC", "Mode", childStatic, modeX, 70, 102, 15, 0);
        _processCombo = AddControl(
            "COMBOBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.CBS_DROPDOWN | NativeMethods.CBS_AUTOHSCROLL,
            rightX,
            86,
            150,
            22,
            IdProcessCombo,
            createHeight: 180,
            accessibleName: "Running process");
        _modeCombo = AddControl(
            "COMBOBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.CBS_DROPDOWNLIST,
            modeX,
            86,
            102,
            22,
            IdModeCombo,
            createHeight: 120,
            accessibleName: "App mode");
        AddControl("BUTTON", "Add / Update", childButton, rightX, 112, 104, 24, IdAddUpdate);
        _appList = AddControl(
            "LISTBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_BORDER | NativeMethods.WS_VSCROLL
                | NativeMethods.WS_TABSTOP | NativeMethods.LBS_NOTIFY | NativeMethods.LBS_NOINTEGRALHEIGHT,
            rightX,
            139,
            rightWidth,
            140,
            IdAppList,
            accessibleName: "Per-app modes");
        AddControl("BUTTON", "Remove selected", childButton, rightX, 283, 124, 24, IdRemoveSelected);
        AddControl("STATIC", "KeyPeck " + AppVersion.Display, childStatic, rightX, 313, rightWidth, 16, 0);
        AddControl("BUTTON", "Releases...", childButton, rightX, 331, 100, 24, IdReleases);

        AddControl("STATIC", string.Empty, childStatic, 16, 4, 566, 18, IdValidation, footer: true);
        _validation = FindControl(IdValidation);
        AddControl("BUTTON", "Reset defaults", childButton, 16, 24, 112, 24, IdResetDefaults, footer: true);
        AddControl("BUTTON", "Save", childButton | NativeMethods.BS_DEFPUSHBUTTON, 420, 24, 76, 24, IdSave, footer: true);
        AddControl("BUTTON", "Cancel", childButton, 504, 24, 76, 24, IdCancel, footer: true);

        EnforceTabOrder();
        ApplyDraftToControls();
        PositionControls();
    }

    private static void ResetHandles()
    {
        _safeRadio = IntPtr.Zero;
        _fullRadio = IntPtr.Zero;
        _shiftFCheck = IntPtr.Zero;
        _altSemicolonCheck = IntPtr.Zero;
        _customTriggers = IntPtr.Zero;
        _scrollKeysCheck = IntPtr.Zero;
        _centerScrollKeysCheck = IntPtr.Zero;
        _navigationKeysCheck = IntPtr.Zero;
        _focusInputCheck = IntPtr.Zero;
        _skipBrowsersCheck = IntPtr.Zero;
        _autoPauseCheck = IntPtr.Zero;
        _subgridCheck = IntPtr.Zero;
        _onlyForegroundCheck = IntPtr.Zero;
        _debugLogCheck = IntPtr.Zero;
        _startWithWindowsCheck = IntPtr.Zero;
        _badgeEdit = IntPtr.Zero;
        _processCombo = IntPtr.Zero;
        _modeCombo = IntPtr.Zero;
        _appList = IntPtr.Zero;
        _validation = IntPtr.Zero;
    }

    private static IntPtr AddControl(
        string className,
        string text,
        uint style,
        int x,
        int y,
        int width,
        int height,
        uint id,
        bool footer = false,
        int createHeight = 0,
        string? accessibleName = null)
    {
        NativeMethods.GetClientRect(_hwnd, out var client);
        var px = S(x);
        var py = footer ? client.Bottom - S(FooterHeightLogical) + S(y) : S(y);
        var parent = footer || _content == IntPtr.Zero ? _hwnd : _content;
        var annotated = !string.IsNullOrEmpty(accessibleName);
        var control = NativeMethods.CreateWindowExW(
            0,
            className,
            text,
            style,
            px,
            py,
            S(width),
            S(createHeight > 0 ? createHeight : height),
            parent,
            new IntPtr((int)id),
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (control != IntPtr.Zero)
        {
            if (_font != IntPtr.Zero)
            {
                NativeMethods.SendMessageW(control, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
            }

            if (annotated)
            {
                AccessibleName.TrySet(control, accessibleName!);
            }
        }

        var entry = new ControlEntry
        {
            Handle = control,
            Id = id,
            X = x,
            Y = y,
            Width = width,
            Height = height,
            Footer = footer,
            Annotated = annotated,
        };
        Controls.Add(entry);
        if ((style & NativeMethods.WS_TABSTOP) != 0)
        {
            TabStops.Add(entry);
        }

        return control;
    }

    private static void EnforceTabOrder()
    {
        OrderTabStops(TabStops.FindAll(entry => !entry.Footer));
        OrderTabStops(TabStops.FindAll(entry => entry.Footer));
        if (_content != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _content,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static void OrderTabStops(List<ControlEntry> tabStops)
    {
        for (var i = 1; i < tabStops.Count; i++)
        {
            NativeMethods.SetWindowPos(
                tabStops[i].Handle,
                tabStops[i - 1].Handle,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static string BuildCustomTriggerSummary(AppSettings current)
    {
        var chords = new List<string>();
        foreach (var trigger in current.CustomTriggers)
        {
            var chord = trigger?.Chord?.Trim();
            if (!string.IsNullOrEmpty(chord))
            {
                chords.Add(chord);
            }
        }

        return chords.Count == 0
            ? "Custom triggers (settings.json): none"
            : $"Custom triggers (settings.json): {chords.Count}\r\n{string.Join(", ", chords)}";
    }

    private static void ApplyDraftToControls()
    {
        if (_draft == null)
        {
            return;
        }

        _applyingDraft = true;
        try
        {
            SetRadioState(_draft.Profile);
            SetCheck(_shiftFCheck, _draft.UseShiftF);
            SetCheck(_altSemicolonCheck, _draft.UseAltSemicolon);
            SetCheck(_scrollKeysCheck, _draft.EnableScrollKeys);
            SetCheck(_centerScrollKeysCheck, _draft.EnableCenterScrollKeys);
            SetCheck(_navigationKeysCheck, _draft.EnableNavigationKeys);
            SetCheck(_focusInputCheck, _draft.EnableFocusInput);
            SetCheck(_skipBrowsersCheck, _draft.SkipBrowsers);
            SetCheck(_autoPauseCheck, _draft.AutoPauseForScreenReader);
            SetCheck(_subgridCheck, _draft.SubgridInNudge);
            SetCheck(_onlyForegroundCheck, _draft.OnlyForeground);
            SetCheck(_debugLogCheck, _draft.DebugLog);
            SetCheck(_startWithWindowsCheck, _draft.StartWithWindows);
            NativeMethods.SetWindowTextW(_badgeEdit, _draft.BadgeScaleText);

            if (_modeCombo != IntPtr.Zero)
            {
                NativeMethods.SendMessageW(_modeCombo, NativeMethods.CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
                SendMessageString(_modeCombo, NativeMethods.CB_ADDSTRING, "Full");
                SendMessageString(_modeCombo, NativeMethods.CB_ADDSTRING, "HintsOnly");
                SendMessageString(_modeCombo, NativeMethods.CB_ADDSTRING, "Skip");
                var modeIndex = Math.Clamp(_draft.ModeIndex, 0, 2);
                NativeMethods.SendMessageW(_modeCombo, NativeMethods.CB_SETCURSEL, new IntPtr(modeIndex), IntPtr.Zero);
            }

            RebuildProcessCombo(_draft.ProcessText);
            RefreshListBox();
            if (_appList != IntPtr.Zero
                && _draft.AppListSelection >= 0
                && _draft.AppListSelection < _draft.Entries.Count)
            {
                NativeMethods.SendMessageW(_appList, NativeMethods.LB_SETCURSEL, new IntPtr(_draft.AppListSelection), IntPtr.Zero);
            }

            NativeMethods.SetWindowTextW(_validation, _draft.ValidationText);
        }
        finally
        {
            _applyingDraft = false;
        }
    }

    private static void CaptureDraft()
    {
        if (_draft == null)
        {
            return;
        }

        _draft.Profile = GetCheck(_safeRadio) ? UserProfile.Safe : UserProfile.Full;
        _draft.UseShiftF = GetCheck(_shiftFCheck);
        _draft.UseAltSemicolon = GetCheck(_altSemicolonCheck);
        _draft.EnableScrollKeys = GetCheck(_scrollKeysCheck);
        _draft.EnableCenterScrollKeys = GetCheck(_centerScrollKeysCheck);
        _draft.EnableNavigationKeys = GetCheck(_navigationKeysCheck);
        _draft.EnableFocusInput = GetCheck(_focusInputCheck);
        _draft.SkipBrowsers = GetCheck(_skipBrowsersCheck);
        _draft.AutoPauseForScreenReader = GetCheck(_autoPauseCheck);
        _draft.SubgridInNudge = GetCheck(_subgridCheck);
        _draft.OnlyForeground = GetCheck(_onlyForegroundCheck);
        _draft.DebugLog = GetCheck(_debugLogCheck);
        _draft.StartWithWindows = GetCheck(_startWithWindowsCheck);
        _draft.BadgeScaleText = ReadText(_badgeEdit);
        _draft.ProcessText = ReadText(_processCombo);
        var listSelection = _appList != IntPtr.Zero
            ? NativeMethods.SendMessageW(_appList, NativeMethods.LB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64()
            : -1;
        _draft.AppListSelection = listSelection is >= 0 and < int.MaxValue ? (int)listSelection : -1;
        var modeSelection = _modeCombo != IntPtr.Zero
            ? NativeMethods.SendMessageW(_modeCombo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64()
            : 0;
        _draft.ModeIndex = modeSelection is >= 0 and <= 2 ? (int)modeSelection : 0;
        _draft.ValidationText = ReadText(_validation);
    }

    private static bool GetCheck(IntPtr control) =>
        control != IntPtr.Zero
        && NativeMethods.SendMessageW(control, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64() == NativeMethods.BST_CHECKED;

    private static void SetCheck(IntPtr control, bool value)
    {
        if (control != IntPtr.Zero)
        {
            NativeMethods.SendMessageW(control, NativeMethods.BM_SETCHECK, new IntPtr(value ? NativeMethods.BST_CHECKED : NativeMethods.BST_UNCHECKED), IntPtr.Zero);
        }
    }

    private static void SetRadioState(UserProfile profile)
    {
        SetCheck(_safeRadio, profile == UserProfile.Safe);
        SetCheck(_fullRadio, profile == UserProfile.Full);
        SetTabStop(_safeRadio, profile == UserProfile.Safe);
        SetTabStop(_fullRadio, profile == UserProfile.Full);
    }

    // Only the checked radio is a Tab stop; arrow keys move within the group.
    private static void SetTabStop(IntPtr control, bool enabled)
    {
        if (control == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(control, NativeMethods.GWL_STYLE).ToInt64();
        var updated = enabled ? style | NativeMethods.WS_TABSTOP : style & ~(long)NativeMethods.WS_TABSTOP;
        if (updated != style)
        {
            NativeMethods.SetWindowLongPtr(control, NativeMethods.GWL_STYLE, new IntPtr(updated));
        }
    }

    private static IntPtr GetFocusTarget()
    {
        var target = FindControl(_focusedId);
        if (target == _safeRadio && _draft?.Profile == UserProfile.Full)
        {
            return _fullRadio;
        }

        if (target == _fullRadio && _draft?.Profile == UserProfile.Safe)
        {
            return _safeRadio;
        }

        if (target != IntPtr.Zero)
        {
            return target;
        }

        return _draft?.Profile == UserProfile.Full ? _fullRadio : _safeRadio;
    }

    private static string ReadText(IntPtr control)
    {
        if (control == IntPtr.Zero)
        {
            return string.Empty;
        }

        var length = (int)NativeMethods.SendMessageW(control, NativeMethods.WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero).ToInt64();
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        NativeMethods.SendMessageText(control, NativeMethods.WM_GETTEXT, new IntPtr(length + 1), builder);
        return builder.ToString();
    }

    private static IntPtr FindControl(uint id)
    {
        foreach (var entry in Controls)
        {
            if (entry.Id == id)
            {
                return entry.Handle;
            }
        }

        return IntPtr.Zero;
    }

    private static void SendMessageString(IntPtr control, uint message, string text)
    {
        if (control == IntPtr.Zero)
        {
            return;
        }

        var pointer = Marshal.StringToHGlobalUni(text);
        try
        {
            NativeMethods.SendMessageW(control, message, IntPtr.Zero, pointer);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static void RebuildProcessCombo(string keepText)
    {
        if (_processCombo == IntPtr.Zero || _draft == null)
        {
            return;
        }

        var names = new List<string>(_runningNames);
        foreach (var entry in _draft.Entries)
        {
            names.Add(entry.Key);
        }

        var sorted = ProcessNameList.NormalizeSorted(names);
        NativeMethods.SendMessageW(_processCombo, NativeMethods.CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
        foreach (var name in sorted)
        {
            SendMessageString(_processCombo, NativeMethods.CB_ADDSTRING, name);
        }

        NativeMethods.SendMessageW(_processCombo, NativeMethods.CB_SETCURSEL, new IntPtr(-1), IntPtr.Zero);
        NativeMethods.SetWindowTextW(_processCombo, keepText);
    }

    private static void RefreshListBox()
    {
        if (_appList == IntPtr.Zero || _draft == null)
        {
            return;
        }

        NativeMethods.SendMessageW(_appList, NativeMethods.LB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
        foreach (var entry in _draft.Entries)
        {
            SendMessageString(_appList, NativeMethods.LB_ADDSTRING, $"{entry.Key} — {entry.Value}");
        }

        NativeMethods.SendMessageW(_appList, NativeMethods.LB_SETCURSEL, new IntPtr(-1), IntPtr.Zero);
    }

    private static void AddOrUpdateEntry()
    {
        if (_draft == null)
        {
            return;
        }

        var normalized = AppSettings.NormalizeProcessName(ReadText(_processCombo));
        if (normalized.Length == 0)
        {
            ShowValidation("Enter a process name.");
            return;
        }

        var selection = NativeMethods.SendMessageW(_modeCombo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        var mode = selection switch
        {
            1 => AppMode.HintsOnly,
            2 => AppMode.Skip,
            _ => AppMode.Full,
        };
        _draft.Entries.RemoveAll(entry => string.Equals(entry.Key, normalized, StringComparison.OrdinalIgnoreCase));
        _draft.Entries.Add(new KeyValuePair<string, AppMode>(normalized, mode));
        _draft.Entries.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        _draft.ProcessText = normalized;
        ClearValidation();
        RefreshListBox();
        RebuildProcessCombo(normalized);
    }

    private static void RemoveSelectedEntry()
    {
        if (_draft == null || _appList == IntPtr.Zero)
        {
            return;
        }

        var selected = NativeMethods.SendMessageW(_appList, NativeMethods.LB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64();
        if (selected < 0 || selected >= _draft.Entries.Count)
        {
            ShowValidation("Select an app entry to remove.");
            return;
        }

        _draft.Entries.RemoveAt((int)selected);
        ClearValidation();
        RefreshListBox();
        RebuildProcessCombo(ReadText(_processCombo));
    }

    private static void ResetDefaults()
    {
        if (_draft == null)
        {
            return;
        }

        var result = NativeMethods.MessageBoxW(
            _hwnd,
            "Reset settings to defaults?\r\nCustom triggers and Start with Windows stay as they are.",
            "KeyPeck",
            NativeMethods.MB_OKCANCEL | NativeMethods.MB_ICONQUESTION | NativeMethods.MB_SETFOREGROUND);
        if (result != IdOk)
        {
            return;
        }

        _draft.Profile = UserProfile.Safe;
        _draft.UseShiftF = true;
        _draft.UseAltSemicolon = true;
        _draft.EnableScrollKeys = true;
        _draft.EnableCenterScrollKeys = true;
        _draft.EnableNavigationKeys = true;
        _draft.EnableFocusInput = true;
        _draft.SkipBrowsers = true;
        _draft.AutoPauseForScreenReader = true;
        _draft.SubgridInNudge = true;
        _draft.OnlyForeground = false;
        _draft.DebugLog = false;
        _draft.BadgeScaleText = "1.0";
        _draft.Entries.Clear();
        _draft.ProcessText = string.Empty;
        _draft.ModeIndex = 0;
        _draft.ValidationText = string.Empty;
        ApplyDraftToControls();
        ApplyScroll(0);
    }

    private static void OpenReleases()
    {
        var result = NativeMethods.ShellExecuteW(_hwnd, "open", AppVersion.ReleasesUrl, null, null, NativeMethods.SW_SHOWNORMAL);
        if (result.ToInt64() > 32)
        {
            return;
        }

        DebugLog.Write($"Releases link failed code={result.ToInt64()}");
        ShowValidation("Could not open the releases page in your browser.");
    }

    private static void ShowValidation(string message)
    {
        if (_draft != null)
        {
            _draft.ValidationText = message;
        }

        if (_validation != IntPtr.Zero)
        {
            NativeMethods.SetWindowTextW(_validation, message);
        }
    }

    private static void ClearValidation()
    {
        if (_draft != null)
        {
            _draft.ValidationText = string.Empty;
        }

        if (_validation != IntPtr.Zero)
        {
            NativeMethods.SetWindowTextW(_validation, string.Empty);
        }
    }

    private static void Save()
    {
        if (_draft == null || _current == null)
        {
            return;
        }

        CaptureDraft();
        if (!BadgeScaleParser.TryParse(_draft.BadgeScaleText, out var badgeScale))
        {
            ShowValidation("Badge scale must be a number from 0.8 to 2.0.");
            EnsureVisible(_badgeEdit);
            NativeMethods.SetFocus(_badgeEdit);
            return;
        }

        var updated = _current.Clone();
        updated.Profile = _draft.Profile;
        updated.UseShiftF = _draft.UseShiftF;
        updated.UseAltSemicolon = _draft.UseAltSemicolon;
        updated.EnableScrollKeys = _draft.EnableScrollKeys;
        updated.EnableCenterScrollKeys = _draft.EnableCenterScrollKeys;
        updated.EnableNavigationKeys = _draft.EnableNavigationKeys;
        updated.EnableFocusInput = _draft.EnableFocusInput;
        updated.SkipBrowsers = _draft.SkipBrowsers;
        updated.AutoPauseForScreenReader = _draft.AutoPauseForScreenReader;
        updated.SubgridInNudge = _draft.SubgridInNudge;
        updated.OnlyForeground = _draft.OnlyForeground;
        updated.DebugLog = _draft.DebugLog;
        updated.BadgeScale = badgeScale;
        updated.ExtraSkippedProcesses = new List<string>();
        updated = PerAppModeEditor.ApplyEntries(updated, _draft.Entries);

        if (!updated.HasEnabledTrigger)
        {
            ShowValidation("Enable at least one valid trigger (built-in or custom).");
            return;
        }

        if (_onSave?.Invoke(updated) == false)
        {
            return;
        }

        var startWithWindows = _draft.StartWithWindows;
        if (StartupPolicy.NeedsUpdate(
                startWithWindows,
                StartupRegistration.IsEnabled(),
                StartupRegistration.HasValue())
            && !StartupRegistration.TrySetEnabled(startWithWindows, out var startupError))
        {
            ShowValidation(startupError ?? "Could not update the startup setting.");
            return;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }

    private static int MaxScrollOffset()
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetClientRect(_hwnd, out var client))
        {
            return 0;
        }

        var visible = client.Bottom - S(FooterHeightLogical);
        return Math.Max(0, S(_layoutContentHeightLogical) - Math.Max(1, visible));
    }

    private static void UpdateLayout()
    {
        if (_hwnd == IntPtr.Zero || Controls.Count == 0 || _updatingLayout)
        {
            return;
        }

        _updatingLayout = true;
        try
        {
            NativeMethods.GetClientRect(_hwnd, out var client);
            var visible = Math.Max(1, client.Bottom - S(FooterHeightLogical));
            var scrollbarWidth = Math.Max(0, NativeMethods.GetSystemMetrics(2));
            var stacked = false;
            var needScroll = false;
            for (var i = 0; i < 4; i++)
            {
                var usableWidth = Math.Max(1, client.Right - (needScroll ? scrollbarWidth : 0));
                var nextStacked = !SettingsLayout.UseTwoColumns(usableWidth, _scale);
                var nextNeedScroll = S(SettingsLayout.ContentHeightLogical(nextStacked)) > visible;
                if (nextStacked == stacked && nextNeedScroll == needScroll)
                {
                    break;
                }

                stacked = nextStacked;
                needScroll = nextNeedScroll;
            }

            _layoutStacked = stacked;
            _layoutContentHeightLogical = SettingsLayout.ContentHeightLogical(stacked);
            if (needScroll != _scrollBarShown)
            {
                SetScrollBarVisible(needScroll);
                _scrollBarShown = needScroll;
                NativeMethods.GetClientRect(_hwnd, out client);
            }
            else
            {
                NativeMethods.ShowScrollBar(_hwnd, NativeMethods.SB_VERT, needScroll);
            }

            var maxOffset = Math.Max(0, S(_layoutContentHeightLogical) - Math.Max(1, client.Bottom - S(FooterHeightLogical)));
            _scrollOffset = Math.Clamp(_scrollOffset, 0, maxOffset);
            var page = Math.Max(1, client.Bottom - S(FooterHeightLogical));
            var info = new NativeMethods.SCROLLINFO
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS,
                nMin = 0,
                nMax = Math.Max(0, S(_layoutContentHeightLogical) - 1),
                nPage = (uint)page,
                nPos = _scrollOffset,
            };
            NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref info, true);
            PositionControls();
            EnsureVisible(GetFocusTarget());
        }
        finally
        {
            _updatingLayout = false;
        }
    }

    private static void SetScrollBarVisible(bool show)
    {
        var style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_STYLE).ToInt64();
        var updated = show ? style | NativeMethods.WS_VSCROLL : style & ~(long)NativeMethods.WS_VSCROLL;
        if (updated != style)
        {
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_STYLE, new IntPtr(updated));
            NativeMethods.SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER
                | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        }

        NativeMethods.ShowScrollBar(_hwnd, NativeMethods.SB_VERT, show);
    }

    private static void PositionControls()
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetClientRect(_hwnd, out var client))
        {
            return;
        }

        var footerTop = client.Bottom - S(FooterHeightLogical);
        if (_content != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _content,
                IntPtr.Zero,
                0,
                0,
                Math.Max(1, client.Right),
                Math.Max(1, footerTop),
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        var cancelWidth = S(76);
        var cancelX = Math.Max(S(SettingsLayout.LeftMargin), client.Right - S(SettingsLayout.RightMargin) - cancelWidth);
        var saveWidth = S(76);
        var saveX = Math.Max(S(SettingsLayout.LeftMargin) + S(112) + S(8), cancelX - S(8) - saveWidth);
        foreach (var entry in Controls)
        {
            if (entry.Handle == IntPtr.Zero)
            {
                continue;
            }

            if (entry.Footer)
            {
                var (x, y, width, height) = entry.Id switch
                {
                    IdValidation => (
                        S(SettingsLayout.LeftMargin),
                        footerTop + S(entry.Y),
                        Math.Max(1, client.Right - S(SettingsLayout.LeftMargin + SettingsLayout.RightMargin)),
                        S(entry.Height)),
                    IdResetDefaults => (
                        S(SettingsLayout.LeftMargin),
                        footerTop + S(entry.Y),
                        S(entry.Width),
                        S(entry.Height)),
                    IdSave => (
                        saveX,
                        footerTop + S(entry.Y),
                        saveWidth,
                        S(entry.Height)),
                    IdCancel => (
                        cancelX,
                        footerTop + S(entry.Y),
                        cancelWidth,
                        S(entry.Height)),
                    _ => (S(entry.X), footerTop + S(entry.Y), S(entry.Width), S(entry.Height)),
                };
                NativeMethods.SetWindowPos(
                    entry.Handle,
                    IntPtr.Zero,
                    x,
                    y,
                    width,
                    height,
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                continue;
            }

            var rightColumn = entry.X >= SettingsLayout.RightColumnX;
            var mappedX = SettingsLayout.MapX(entry.X, _layoutStacked);
            var mappedY = SettingsLayout.MapY(entry.Y, _layoutStacked, rightColumn);
            var controlY = S(mappedY) - _scrollOffset;
            NativeMethods.SetWindowPos(
                entry.Handle,
                IntPtr.Zero,
                S(mappedX),
                controlY,
                0,
                0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static void ApplyScroll(int offset)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var clamped = Math.Clamp(offset, 0, MaxScrollOffset());
        if (clamped == _scrollOffset)
        {
            return;
        }

        _scrollOffset = clamped;
        var info = new NativeMethods.SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
            fMask = NativeMethods.SIF_POS,
            nPos = _scrollOffset,
        };
        NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref info, true);
        PositionControls();
    }

    private static void HandleVScroll(IntPtr wParam)
    {
        var request = (int)(wParam.ToInt64() & 0xFFFF);
        NativeMethods.GetClientRect(_hwnd, out var client);
        var page = Math.Max(1, client.Bottom - S(FooterHeightLogical));
        var line = S(24);
        switch (request)
        {
            case NativeMethods.SB_LINEUP:
                ApplyScroll(_scrollOffset - line);
                break;
            case NativeMethods.SB_LINEDOWN:
                ApplyScroll(_scrollOffset + line);
                break;
            case NativeMethods.SB_PAGEUP:
                ApplyScroll(_scrollOffset - page);
                break;
            case NativeMethods.SB_PAGEDOWN:
                ApplyScroll(_scrollOffset + page);
                break;
            case NativeMethods.SB_TOP:
                ApplyScroll(0);
                break;
            case NativeMethods.SB_BOTTOM:
                ApplyScroll(int.MaxValue);
                break;
            case NativeMethods.SB_THUMBPOSITION:
            case NativeMethods.SB_THUMBTRACK:
            {
                var info = new NativeMethods.SCROLLINFO
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                    fMask = NativeMethods.SIF_TRACKPOS,
                };
                if (NativeMethods.GetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref info))
                {
                    ApplyScroll(info.nTrackPos);
                }
                else
                {
                    ApplyScroll((int)((wParam.ToInt64() >> 16) & 0xFFFF));
                }

                break;
            }
        }
    }

    private static void EnsureVisible(IntPtr control)
    {
        if (_hwnd == IntPtr.Zero || control == IntPtr.Zero || _scrollBarShown == false)
        {
            return;
        }

        if (!NativeMethods.GetClientRect(_hwnd, out var client))
        {
            return;
        }

        foreach (var entry in Controls)
        {
            if (entry.Handle != control)
            {
                continue;
            }

            if (entry.Footer)
            {
                return;
            }

            var rightColumn = entry.X >= SettingsLayout.RightColumnX;
            var mappedY = SettingsLayout.MapY(entry.Y, _layoutStacked, rightColumn);
            var top = S(mappedY) - _scrollOffset;
            var bottom = top + S(entry.Height);
            var visibleBottom = client.Bottom - S(FooterHeightLogical);
            if (top < 0)
            {
                ApplyScroll(_scrollOffset + top);
            }
            else if (bottom > visibleBottom)
            {
                ApplyScroll(_scrollOffset + (bottom - visibleBottom));
            }

            return;
        }
    }

    private static void HandleDpiChanged(IntPtr wParam, IntPtr lParam)
    {
        var newDpi = (int)((wParam.ToInt64() >> 16) & 0xFFFF);
        if (newDpi <= 0)
        {
            newDpi = _dpi;
        }

        CaptureDraft();
        NativeMethods.RECT? suggested = null;
        if (lParam != IntPtr.Zero)
        {
            suggested = Marshal.PtrToStructure<NativeMethods.RECT>(lParam);
        }

        DestroyChildControls();
        SetScrollBarVisible(false);
        _dpi = newDpi;
        _scale = _dpi / 96.0;
        _scrollOffset = 0;
        _scrollBarShown = false;
        var work = GetWorkArea(_hwnd, suggested);
        var rect = ComputeWindowRect(work, _dpi, suggested);
        NativeMethods.SetWindowPos(
            _hwnd,
            IntPtr.Zero,
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        CreateControls(_draft!);
        UpdateLayout();
        var focusTarget = GetFocusTarget();
        NativeMethods.SetFocus(focusTarget);
        EnsureVisible(focusTarget);
    }

    private static void DestroyChildControls()
    {
        foreach (var entry in Controls)
        {
            if (entry.Handle != IntPtr.Zero)
            {
                if (entry.Annotated)
                {
                    AccessibleName.ClearName(entry.Handle);
                }

                NativeMethods.DestroyWindow(entry.Handle);
            }
        }

        if (_content != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_content);
            _content = IntPtr.Zero;
        }

        Controls.Clear();
        TabStops.Clear();
        ResetHandles();
        if (_font != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_font);
            _font = IntPtr.Zero;
        }
    }

    private static void HandleClick(uint id)
    {
        switch (id)
        {
            case IdSafe:
                SetRadioState(UserProfile.Safe);
                ClearValidation();
                break;
            case IdFull:
                SetRadioState(UserProfile.Full);
                ClearValidation();
                break;
            case IdShiftF:
            case IdAltSemicolon:
            case IdScrollKeys:
            case IdCenterScrollKeys:
            case IdNavigationKeys:
            case IdFocusInput:
            case IdSkipBrowsers:
            case IdAutoPause:
            case IdSubgrid:
            case IdOnlyForeground:
            case IdDebugLog:
            case IdStartWithWindows:
                ClearValidation();
                break;
            case IdAddUpdate:
                AddOrUpdateEntry();
                break;
            case IdRemoveSelected:
                RemoveSelectedEntry();
                break;
            case IdResetDefaults:
                ResetDefaults();
                break;
            case IdReleases:
                OpenReleases();
                break;
            case IdSave:
            case IdOk:
                Save();
                break;
            case IdCancel:
            case IdDialogCancel:
                if (_hwnd != IntPtr.Zero)
                {
                    NativeMethods.DestroyWindow(_hwnd);
                }

                break;
        }
    }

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
                    HandleClick(id);
                    return IntPtr.Zero;
                }

                if (code is NativeMethods.BN_SETFOCUS or NativeMethods.EN_SETFOCUS or NativeMethods.CBN_SETFOCUS or NativeMethods.LBN_SETFOCUS)
                {
                    _focusedId = id;
                    EnsureVisible(lParam);
                    return IntPtr.Zero;
                }

                if (!_applyingDraft && (code is NativeMethods.EN_CHANGE or NativeMethods.CBN_EDITCHANGE))
                {
                    ClearValidation();
                }

                return IntPtr.Zero;
            }

            case NativeMethods.WM_CLOSE:
                NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_SIZE:
                if (_hwnd != IntPtr.Zero && Controls.Count > 0)
                {
                    UpdateLayout();
                }

                return IntPtr.Zero;

            case NativeMethods.WM_VSCROLL:
                if (_scrollBarShown)
                {
                    HandleVScroll(wParam);
                }

                return IntPtr.Zero;

            case (uint)NativeMethods.WM_MOUSEWHEEL:
                if (_scrollBarShown)
                {
                    var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    if (delta != 0)
                    {
                        ApplyScroll(_scrollOffset - ((delta * S(48)) / 120));
                    }
                }

                return IntPtr.Zero;

            case NativeMethods.WM_DPICHANGED:
                HandleDpiChanged(wParam, lParam);
                return IntPtr.Zero;

            case (uint)NativeMethods.WM_KEYDOWN:
            {
                var vk = (int)wParam.ToInt64();
                if (vk == NativeMethods.VK_ESCAPE)
                {
                    if (_hwnd != IntPtr.Zero)
                    {
                        NativeMethods.DestroyWindow(_hwnd);
                    }

                    return IntPtr.Zero;
                }

                if (vk == NativeMethods.VK_RETURN)
                {
                    Save();
                    return IntPtr.Zero;
                }

                if (HandlePageKey(vk))
                {
                    return IntPtr.Zero;
                }

                return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
            }

            case NativeMethods.WM_DESTROY:
                DestroyChildControls();
                _hwnd = IntPtr.Zero;
                _scrollOffset = 0;
                _scrollBarShown = false;
                _layoutStacked = false;
                _layoutContentHeightLogical = SettingsLayout.TwoColumnContentHeightLogical;
                _focusedId = IdSafe;
                _onSave = null;
                _current = null;
                _draft = null;
                _runningNames = new List<string>();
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
}
