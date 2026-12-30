using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;

namespace KeyPeck.Windows.Tests;

[Collection("Desktop")]
public sealed class SettingsWindowTests
{
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_CLOSE = 0x0010;
    private const uint BM_GETCHECK = 0x00F0;
    private const uint BM_SETCHECK = 0x00F1;
    private const uint LB_SETCURSEL = 0x0186;
    private const uint LB_GETCURSEL = 0x0188;
    private const uint LB_GETCOUNT = 0x018B;
    private const uint BST_CHECKED = 1;
    private const uint BST_UNCHECKED = 0;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint IdSafe = 101;
    private const uint IdFull = 102;
    private const uint IdBadgeScale = 136;
    private const uint IdAppList = 143;
    private const uint IdSave = 160;

    private static T GetField<T>(string name)
    {
        var field = typeof(SettingsWindow).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing field " + name);
        return (T)field.GetValue(null)!;
    }

    private static void SetField(string name, object value)
    {
        var field = typeof(SettingsWindow).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing field " + name);
        field.SetValue(null, value);
    }

    private static void InvokeDpiChanged(int dpi, int left, int top, int right, int bottom)
    {
        var method = typeof(SettingsWindow).GetMethod("HandleDpiChanged", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing HandleDpiChanged");
        var rect = new WindowFixture.RECT { Left = left, Top = top, Right = right, Bottom = bottom };
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<WindowFixture.RECT>());
        try
        {
            Marshal.StructureToPtr(rect, pointer, false);
            var wParam = new IntPtr(((long)dpi << 16) | (uint)dpi);
            method.Invoke(null, new object[] { wParam, pointer });
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static IntPtr FindChildById(IntPtr parent, uint id)
    {
        var found = IntPtr.Zero;
        EnumChildWindows(
            parent,
            (hwnd, _) =>
            {
                if ((uint)GetDlgCtrlID(hwnd) == id)
                {
                    found = hwnd;
                    return false;
                }

                return true;
            },
            IntPtr.Zero);
        return found;
    }

    private static string ReadControlText(IntPtr hwnd)
    {
        var length = (int)SendMessageW(hwnd, 0x000E, IntPtr.Zero, IntPtr.Zero).ToInt64();
        if (length <= 0)
        {
            return string.Empty;
        }

        var buffer = new StringBuilder(length + 1);
        SendMessageText(hwnd, 0x000D, new IntPtr(length + 1), buffer);
        return buffer.ToString();
    }

    private static void AssertAllControlsFitClientWidth(IntPtr main)
    {
        GetClientRect(main, out var client);
        Assert.True(client.Right > 0);
        var checkedControls = 0;
        EnumChildWindows(
            main,
            (hwnd, _) =>
            {
                GetWindowRect(hwnd, out var rect);
                var topLeft = new NativePoint { X = rect.Left, Y = rect.Top };
                var bottomRight = new NativePoint { X = rect.Right, Y = rect.Bottom };
                MapWindowPoints(IntPtr.Zero, main, ref topLeft, 1);
                MapWindowPoints(IntPtr.Zero, main, ref bottomRight, 1);
                Assert.True(topLeft.X >= 0, $"Control 0x{hwnd.ToInt64():X} starts left of client ({topLeft.X}).");
                Assert.True(
                    bottomRight.X <= client.Right,
                    $"Control 0x{hwnd.ToInt64():X} right edge {bottomRight.X} exceeds client width {client.Right}.");
                checkedControls++;
                return true;
            },
            IntPtr.Zero);
        Assert.True(checkedControls > 10);
    }

    [Fact]
    public void SettingsWindow_ResponsiveLayout_PreservesDraftSelectionFocusAndFitsAtDpis()
    {
        var savedForeground = WindowFixture.GetForeground();
        using var owner = new WindowFixture();
        var closed = false;
        var saveCalls = 0;
        try
        {
            var settings = new AppSettings
            {
                Profile = UserProfile.Safe,
                UseShiftF = true,
                UseAltSemicolon = true,
                PerAppModes = new Dictionary<string, AppMode>
                {
                    ["averyveryverylongprocessname_for_settings_layout_testing"] = AppMode.Skip,
                },
                CustomTriggers = new List<TriggerBinding>
                {
                    new() { Chord = "Ctrl+Shift+F", Guarded = true },
                },
            };
            SettingsWindow.Show(
                owner.Handle,
                settings,
                _ =>
                {
                    saveCalls++;
                    return true;
                },
                () => closed = true);
            var main = SettingsWindow.Handle;
            Assert.NotEqual(IntPtr.Zero, main);

            var badge = FindChildById(main, IdBadgeScale);
            var full = FindChildById(main, IdFull);
            var safe = FindChildById(main, IdSafe);
            var list = FindChildById(main, IdAppList);
            Assert.NotEqual(IntPtr.Zero, badge);
            Assert.NotEqual(IntPtr.Zero, full);
            Assert.NotEqual(IntPtr.Zero, safe);
            Assert.NotEqual(IntPtr.Zero, list);

            SendMessageW(list, LB_GETCOUNT, IntPtr.Zero, IntPtr.Zero);
            Assert.True(SendMessageW(list, LB_GETCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt64() >= 1);
            SendMessageW(list, LB_SETCURSEL, new IntPtr(0), IntPtr.Zero);
            SendMessageW(full, BM_SETCHECK, new IntPtr(BST_CHECKED), IntPtr.Zero);
            SendMessageW(safe, BM_SETCHECK, new IntPtr(BST_UNCHECKED), IntPtr.Zero);
            SetWindowTextW(badge, "9.9");
            SendMessageW(main, WM_COMMAND, new IntPtr(IdSave), IntPtr.Zero);
            Assert.Equal(0, saveCalls);
            var draft = GetField<object>("_draft");
            var validation = draft.GetType().GetField("ValidationText")!.GetValue(draft) as string;
            Assert.False(string.IsNullOrEmpty(validation));
            SetWindowTextW(badge, "1.75");
            SetField("_focusedId", IdAppList);

            InvokeDpiChanged(192, 0, 0, 1024, 768);
            SetWindowPos(main, IntPtr.Zero, 0, 0, 1024, 768, SWP_NOZORDER | SWP_NOACTIVATE);
            Assert.True(GetField<bool>("_layoutStacked"));
            AssertAllControlsFitClientWidth(main);

            var badgeAfter = FindChildById(main, IdBadgeScale);
            var fullAfter = FindChildById(main, IdFull);
            var safeAfter = FindChildById(main, IdSafe);
            var listAfter = FindChildById(main, IdAppList);
            Assert.Equal("1.75", ReadControlText(badgeAfter));
            Assert.Equal((long)BST_CHECKED, SendMessageW(fullAfter, BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64());
            Assert.Equal((long)BST_UNCHECKED, SendMessageW(safeAfter, BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt64());
            Assert.Equal(0, SendMessageW(listAfter, LB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt64());
            Assert.Equal(IdAppList, GetField<uint>("_focusedId"));
            var draftAfter = GetField<object>("_draft");
            var entries = (List<KeyValuePair<string, AppMode>>)draftAfter.GetType().GetField("Entries")!.GetValue(draftAfter)!;
            Assert.Contains(entries, entry => entry.Key == "averyveryverylongprocessname_for_settings_layout_testing");

            InvokeDpiChanged(120, 0, 0, 1024, 768);
            SetWindowPos(main, IntPtr.Zero, 0, 0, 1024, 768, SWP_NOZORDER | SWP_NOACTIVATE);
            Assert.False(GetField<bool>("_layoutStacked"));
            AssertAllControlsFitClientWidth(main);
            Assert.Equal("1.75", ReadControlText(FindChildById(main, IdBadgeScale)));

            SendMessageW(main, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Assert.True(closed);
            Assert.Equal(IntPtr.Zero, SettingsWindow.Handle);
        }
        finally
        {
            if (SettingsWindow.Handle != IntPtr.Zero)
            {
                DestroyWindow(SettingsWindow.Handle);
            }

            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hwndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern int MapWindowPoints(IntPtr hwndFrom, IntPtr hwndTo, ref NativePoint points, uint count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(IntPtr hwnd, string text);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageText(IntPtr hwnd, uint msg, IntPtr wParam, StringBuilder lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);
}
