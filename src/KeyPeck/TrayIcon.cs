using System.Runtime.InteropServices;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TrayIcon : IDisposable
{
    public const uint WmTrayIcon = NativeMethods.WM_APP + 2;

    private const uint TrayIconId = 1;
    private const uint CmdPause = 1;
    private const uint CmdSkipBrowsers = 2;
    private const uint CmdSettings = 3;
    private const uint CmdHelp = 4;
    private const uint CmdQuit = 5;
    private const uint CmdSkipApp = 6;

    private readonly IntPtr _owner;
    private IntPtr _iconLarge;
    private IntPtr _iconSmall;
    private bool _paused;
    private bool _skipBrowsers = true;
    private bool _added;

    public TrayIcon(IntPtr owner)
    {
        _owner = owner;
        LoadIcons();
        AddIcon();
    }

    public event Action? PauseToggled;

    public event Action<bool>? SkipBrowsersToggled;

    public event Action<IntPtr>? SkipCurrentAppRequested;

    public event Action? SettingsRequested;

    public event Action? HelpRequested;

    public event Action? QuitRequested;

    public void HandleCallback(IntPtr lParam)
    {
        var message = lParam.ToInt32();
        if (message == (int)NativeMethods.WM_RBUTTONUP || message == (int)NativeMethods.WM_CONTEXTMENU)
        {
            ShowMenu();
        }
        else if (message == (int)NativeMethods.WM_LBUTTONDBLCLK)
        {
            SettingsRequested?.Invoke();
        }
    }

    public void HandleTaskbarCreated()
    {
        _added = false;
        AddIcon();
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        UpdateTip();
    }

    public void SetSkipBrowsers(bool skip)
    {
        _skipBrowsers = skip;
    }

    public void ShowWarning(string title, string text)
    {
        ShowBalloon(title, text, NativeMethods.NIIF_WARNING);
    }

    public void ShowInfo(string title, string text)
    {
        ShowBalloon(title, text, NativeMethods.NIIF_INFO);
    }

    private void ShowBalloon(string title, string text, uint infoFlags)
    {
        if (!_added)
        {
            return;
        }

        var data = CreateData(NativeMethods.NIF_INFO);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = infoFlags;
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data))
        {
            DebugLog.Write($"ShowBalloon failed flags={infoFlags} error={Marshal.GetLastWin32Error()}");
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData(0);
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
            _added = false;
        }

        if (_iconSmall != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconSmall);
            _iconSmall = IntPtr.Zero;
        }

        if (_iconLarge != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconLarge);
            _iconLarge = IntPtr.Zero;
        }
    }

    private void LoadIcons()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(path))
        {
            NativeMethods.ExtractIconExW(path, 0, out _iconLarge, out _iconSmall, 1);
        }
    }

    private void AddIcon()
    {
        var data = CreateData(NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP);
        if (NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data))
        {
            _added = true;
        }
    }

    private void UpdateTip()
    {
        if (!_added)
        {
            return;
        }

        var data = CreateData(NativeMethods.NIF_TIP);
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    private NativeMethods.NOTIFYICONDATAW CreateData(uint flags)
    {
        var icon = _iconSmall != IntPtr.Zero ? _iconSmall : _iconLarge;
        return new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _owner,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = WmTrayIcon,
            hIcon = icon,
            szTip = _paused
                ? "KeyPeck - paused (Ctrl+Alt+F12)"
                : "KeyPeck - Shift+F hints",
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
    }

    private void ShowMenu()
    {
        // Capture before SetForegroundWindow(_owner): the tray owner/menu becomes
        // foreground before the command fires, so it must not be the skip target.
        var target = NativeMethods.GetForegroundWindow();
        NativeMethods.SetForegroundWindow(_owner);
        NativeMethods.GetCursorPos(out var cursor);
        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            NativeMethods.AppendMenuW(
                menu,
                NativeMethods.MF_STRING | (_paused ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdPause),
                _paused ? "Resume hints" : "Pause hints");
            NativeMethods.AppendMenuW(
                menu,
                NativeMethods.MF_STRING | (_skipBrowsers ? NativeMethods.MF_CHECKED : 0),
                new UIntPtr(CmdSkipBrowsers),
                "Skip web browsers");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CmdSkipApp), "Skip this app");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CmdSettings), "Settings...");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CmdHelp), "How to use");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CmdQuit), "Quit");

            var command = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_NONOTIFY,
                cursor.X,
                cursor.Y,
                _owner,
                IntPtr.Zero);
            HandleCommand(command, target);
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
            NativeMethods.PostMessageW(_owner, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void HandleCommand(uint command, IntPtr target)
    {
        switch (command)
        {
            case CmdPause:
                PauseToggled?.Invoke();
                break;
            case CmdSkipBrowsers:
                var newValue = !_skipBrowsers;
                SetSkipBrowsers(newValue);
                SkipBrowsersToggled?.Invoke(newValue);
                break;
            case CmdSkipApp:
                SkipCurrentAppRequested?.Invoke(target);
                break;
            case CmdSettings:
                SettingsRequested?.Invoke();
                break;
            case CmdHelp:
                HelpRequested?.Invoke();
                break;
            case CmdQuit:
                QuitRequested?.Invoke();
                break;
        }
    }
}
