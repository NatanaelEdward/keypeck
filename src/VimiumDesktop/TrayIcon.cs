using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VimiumDesktop;

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _skipBrowsersItem;
    private readonly Icon _icon;
    private readonly IntPtr _iconHandle;
    private bool _paused;
    private bool _skipBrowsers = true;

    public TrayIcon()
    {
        _icon = CreateIcon(out _iconHandle);
        _menu = new ContextMenuStrip();

        _pauseItem = new ToolStripMenuItem("Pause hints");
        _pauseItem.Click += (_, _) => PauseToggled?.Invoke();

        _skipBrowsersItem = new ToolStripMenuItem("Skip web browsers") { Checked = true };
        _skipBrowsersItem.Click += (_, _) =>
        {
            var newValue = !_skipBrowsersItem.Checked;
            SetSkipBrowsers(newValue);
            SkipBrowsersToggled?.Invoke(newValue);
        };

        var settingsItem = new ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke();

        var helpItem = new ToolStripMenuItem("How to use");
        helpItem.Click += (_, _) => HelpRequested?.Invoke();

        var quitItem = new ToolStripMenuItem("Quit");
        quitItem.Click += (_, _) => QuitRequested?.Invoke();

        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_skipBrowsersItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(helpItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(quitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            ContextMenuStrip = _menu,
            Visible = true,
            Text = "Vimium Desktop - Shift+F hints",
        };
        _notifyIcon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public event Action? PauseToggled;

    public event Action<bool>? SkipBrowsersToggled;

    public event Action? SettingsRequested;

    public event Action? HelpRequested;

    public event Action? QuitRequested;

    public bool IsPaused => _paused;

    public void SetPaused(bool paused)
    {
        _paused = paused;
        _pauseItem.Checked = paused;
        _pauseItem.Text = paused ? "Resume hints" : "Pause hints";
        _notifyIcon.Text = paused
            ? "Vimium Desktop - paused (Ctrl+Alt+F12)"
            : "Vimium Desktop - Shift+F hints";
    }

    public void SetSkipBrowsers(bool skip)
    {
        _skipBrowsers = skip;
        _skipBrowsersItem.Checked = skip;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
        DestroyIcon(_iconHandle);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Icon CreateIcon(out IntPtr handle)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            using var path = new GraphicsPath();
            const int inset = 2;
            const int size = 28;
            const int radius = 6;
            path.AddArc(inset, inset, radius * 2, radius * 2, 180, 90);
            path.AddArc(inset + size - radius * 2, inset, radius * 2, radius * 2, 270, 90);
            path.AddArc(inset + size - radius * 2, inset + size - radius * 2, radius * 2, radius * 2, 0, 90);
            path.AddArc(inset, inset + size - radius * 2, radius * 2, radius * 2, 90, 90);
            path.CloseFigure();

            using var fill = new SolidBrush(Color.FromArgb(255, 247, 133));
            using var border = new Pen(Color.FromArgb(227, 190, 35), 2f);
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);

            using var font = new Font("Segoe UI", 18, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.FromArgb(17, 17, 17));
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            graphics.DrawString("f", font, textBrush, new RectangleF(0, 1, 32, 32), format);
        }

        handle = bitmap.GetHicon();
        return Icon.FromHandle(handle);
    }
}
