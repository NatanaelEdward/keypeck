using System.Runtime.InteropServices;
using KeyPeck.Core;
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
    private const uint CmdAbout = 7;

    private readonly IntPtr _owner;
    private IntPtr _iconLarge;
    private IntPtr _iconSmall;
    private IntPtr _pausedIcon;
    private string _triggerSummary = string.Empty;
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

    public event Action? AboutRequested;

    public event Action? QuitRequested;

    public bool IsAdded => _added;

    public void HandleCallback(IntPtr lParam)
    {
        var message = lParam.ToInt32();
        if (message == (int)NativeMethods.WM_RBUTTONUP || message == (int)NativeMethods.WM_CONTEXTMENU)
        {
            ShowMenu();
        }
        else if (message == (int)NativeMethods.WM_LBUTTONDBLCLK || message == NativeMethods.NIN_BALLOONUSERCLICK)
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
        if (_paused)
        {
            EnsurePausedIcon();
        }

        UpdateTip();
    }

    public void SetTriggerSummary(string summary)
    {
        _triggerSummary = summary ?? string.Empty;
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

        if (_pausedIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_pausedIcon);
            _pausedIcon = IntPtr.Zero;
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

    private void EnsurePausedIcon()
    {
        if (_pausedIcon != IntPtr.Zero)
        {
            return;
        }

        var source = _iconSmall != IntPtr.Zero ? _iconSmall : _iconLarge;
        if (source == IntPtr.Zero)
        {
            return;
        }

        _pausedIcon = CreatePausedIcon(source, out var error);
        if (_pausedIcon == IntPtr.Zero)
        {
            DebugLog.Write($"Paused tray icon creation failed; using normal icon error={error}");
        }
    }

    // Pure GDI: render the normal icon into a 32bpp DIB, dim it, draw a red slash, then wrap it as an HICON.
    private static IntPtr CreatePausedIcon(IntPtr source, out int error)
    {
        error = 0;
        var cx = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
        var cy = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSMICON);
        var width = cx > 0 ? Math.Clamp(cx, 16, 64) : 16;
        var height = cy > 0 ? Math.Clamp(cy, 16, 64) : width;
        var hdc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return IntPtr.Zero;
        }

        IntPtr dib = IntPtr.Zero;
        IntPtr maskDib = IntPtr.Zero;
        IntPtr mask = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;
        try
        {
            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                },
            };
            dib = NativeMethods.CreateDIBSection(hdc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                return IntPtr.Zero;
            }

            previous = NativeMethods.SelectObject(hdc, dib);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1))
            {
                error = Marshal.GetLastWin32Error();
                previous = IntPtr.Zero;
                return IntPtr.Zero;
            }

            if (!NativeMethods.DrawIconEx(hdc, 0, 0, source, width, height, 0, IntPtr.Zero, NativeMethods.DI_NORMAL))
            {
                error = Marshal.GetLastWin32Error();
                return IntPtr.Zero;
            }

            var pixels = new byte[width * height * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            if (!HasAnyAlpha(pixels))
            {
                // Legacy mask-based icon: derive per-pixel transparency from the AND mask.
                NativeMethods.SelectObject(hdc, previous);
                previous = IntPtr.Zero;
                maskDib = NativeMethods.CreateDIBSection(hdc, ref bmi, 0, out var maskBits, IntPtr.Zero, 0);
                if (maskDib == IntPtr.Zero || maskBits == IntPtr.Zero)
                {
                    error = Marshal.GetLastWin32Error();
                    return IntPtr.Zero;
                }

                previous = NativeMethods.SelectObject(hdc, maskDib);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1))
                {
                    error = Marshal.GetLastWin32Error();
                    previous = IntPtr.Zero;
                    return IntPtr.Zero;
                }

                if (!NativeMethods.DrawIconEx(hdc, 0, 0, source, width, height, 0, IntPtr.Zero, NativeMethods.DI_MASK))
                {
                    error = Marshal.GetLastWin32Error();
                    return IntPtr.Zero;
                }

                var maskPixels = new byte[pixels.Length];
                Marshal.Copy(maskBits, maskPixels, 0, maskPixels.Length);
                ApplyMaskAlpha(pixels, maskPixels);
                NativeMethods.SelectObject(hdc, previous);
                previous = IntPtr.Zero;
                NativeMethods.DeleteObject(maskDib);
                maskDib = IntPtr.Zero;
            }

            ApplyPausedOverlay(pixels, width, height);
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            if (previous != IntPtr.Zero)
            {
                NativeMethods.SelectObject(hdc, previous);
                previous = IntPtr.Zero;
            }

            mask = NativeMethods.CreateBitmap(width, height, 1, 1, new byte[((width + 15) / 16) * 2 * height]);
            if (mask == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                return IntPtr.Zero;
            }

            var info = new NativeMethods.ICONINFO
            {
                fIcon = true,
                hbmMask = mask,
                hbmColor = dib,
            };
            var icon = NativeMethods.CreateIconIndirect(ref info);
            if (icon == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
            }

            return icon;
        }
        finally
        {
            if (previous != IntPtr.Zero)
            {
                NativeMethods.SelectObject(hdc, previous);
            }

            if (maskDib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(maskDib);
            }

            if (mask != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(mask);
            }

            if (dib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(dib);
            }

            NativeMethods.DeleteDC(hdc);
        }
    }

    private static bool HasAnyAlpha(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void ApplyMaskAlpha(byte[] pixels, byte[] maskPixels)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var transparent = maskPixels[i] > 127 || maskPixels[i + 1] > 127 || maskPixels[i + 2] > 127;
            if (transparent)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                pixels[i + 3] = 0;
            }
            else
            {
                pixels[i + 3] = 255;
            }
        }
    }

    private static void ApplyPausedOverlay(byte[] pixels, int width, int height)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] != 0)
            {
                pixels[i + 3] = (byte)(pixels[i + 3] * 3 / 5);
            }
        }

        var x0 = width * 0.2;
        var y0 = height * 0.2;
        var x1 = width * 0.8;
        var y1 = height * 0.8;
        var half = Math.Max(1.0, Math.Min(width, height) / 12.0);
        var outline = half + 1.0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var distance = DistanceToSegment(x + 0.5, y + 0.5, x0, y0, x1, y1);
                if (distance > outline)
                {
                    continue;
                }

                var index = ((y * width) + x) * 4;
                if (distance <= half)
                {
                    pixels[index] = 0x30;
                    pixels[index + 1] = 0x30;
                    pixels[index + 2] = 0xE8;
                }
                else
                {
                    pixels[index] = 0x10;
                    pixels[index + 1] = 0x10;
                    pixels[index + 2] = 0x10;
                }

                pixels[index + 3] = 0xFF;
            }
        }
    }

    private static double DistanceToSegment(double px, double py, double x0, double y0, double x1, double y1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var lengthSquared = (dx * dx) + (dy * dy);
        var t = lengthSquared <= 0 ? 0 : (((px - x0) * dx) + ((py - y0) * dy)) / lengthSquared;
        t = Math.Clamp(t, 0, 1);
        var ox = px - (x0 + (t * dx));
        var oy = py - (y0 + (t * dy));
        return Math.Sqrt((ox * ox) + (oy * oy));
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

        var data = CreateData(NativeMethods.NIF_TIP | NativeMethods.NIF_ICON);
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    private NativeMethods.NOTIFYICONDATAW CreateData(uint flags)
    {
        var normalIcon = _iconSmall != IntPtr.Zero ? _iconSmall : _iconLarge;
        var icon = _paused && _pausedIcon != IntPtr.Zero ? _pausedIcon : normalIcon;
        return new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _owner,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = WmTrayIcon,
            hIcon = icon,
            szTip = Truncate(TrayPresentation.BuildTip(_paused, _triggerSummary), 127),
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
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CmdAbout), "About KeyPeck...");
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
            case CmdAbout:
                AboutRequested?.Invoke();
                break;
            case CmdQuit:
                QuitRequested?.Invoke();
                break;
        }
    }
}
