using System.Windows;
using VimiumDesktop.Core;

namespace VimiumDesktop;

public partial class App : Application
{
    private const string MutexName = "Local\\VimiumDesktop.SingleInstance";
    private Mutex? _mutex;
    private SettingsStore _settingsStore = null!;
    private AppSettings _settings = new();
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private KeyboardHook? _hook;
    private HintController? _controller;
    private OverlayManager? _overlays;
    private MouseHook? _mouseHook;
    private bool _paused;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "Vimium Desktop is already running. Look for the yellow \"f\" in the notification area.",
                "Vimium Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settingsStore = new SettingsStore(SettingsStore.GetDefaultPath());
        _settings = _settingsStore.Load();

        var typingGuard = new TypingGuard(() => _settings);
        var scanner = new UiaScanner(() => _settings);
        var executor = new ActionExecutor();
        _overlays = new OverlayManager();
        _mouseHook = new MouseHook();
        _controller = new HintController(Dispatcher, () => _settings, scanner, executor, _overlays, _mouseHook);

        _hook = new KeyboardHook
        {
            IsPaused = () => _controller?.IsPaused ?? true,
            IsOverlayActive = () => _controller?.IsActive ?? false,
            ShouldPassShiftF = typingGuard.ShouldPassShiftF,
            ShiftFEnabled = () => _settings.UseShiftF,
            AltSemicolonEnabled = () => _settings.UseAltSemicolon,
        };
        _hook.ShiftFTriggered += () => _controller?.RequestHintMode();
        _hook.AltSemicolonTriggered += () => _controller?.RequestHintMode();
        _hook.PauseHotkeyTriggered += () => Dispatcher.BeginInvoke(TogglePause);
        _hook.OverlayKeyDown += vk => _controller?.HandleHookKey(vk);
        _hook.Start();

        _tray = new TrayIcon();
        _tray.SetSkipBrowsers(_settings.SkipBrowsers);
        _tray.PauseToggled += TogglePause;
        _tray.SkipBrowsersToggled += OnSkipBrowsersToggled;
        _tray.SettingsRequested += OpenSettings;
        _tray.HelpRequested += ShowHelp;
        _tray.QuitRequested += () => Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _settingsWindow?.Close();
        _hook?.Dispose();
        _hook = null;
        _controller?.Dispose();
        _controller = null;
        _overlays?.Dispose();
        _overlays = null;
        _mouseHook?.Dispose();
        _mouseHook = null;
        _tray?.Dispose();
        _tray = null;
        _mutex?.Dispose();
        _mutex = null;
        base.OnExit(e);
    }

    private void TogglePause()
    {
        if (_controller == null)
        {
            return;
        }

        _controller.TogglePause();
        _paused = _controller.IsPaused;
        _tray?.SetPaused(_paused);
    }

    private void OnSkipBrowsersToggled(bool skipBrowsers)
    {
        _settings.SkipBrowsers = skipBrowsers;
        SaveSettings();
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, updated =>
        {
            _settings = updated;
            SaveSettings();
            _tray?.SetSkipBrowsers(updated.SkipBrowsers);
        });
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                "Could not save settings: " + ex.Message,
                "Vimium Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ShowHelp()
    {
        System.Windows.MessageBox.Show(
            "Shift+F (when not typing in a text field) or Alt+; shows hint labels on clickable things.\n\n" +
            "Type a label to click it. Esc cancels. Backspace removes a typed character.\n\n" +
            "Press ; while hints are up, or when nothing is found, to switch to grid mode. " +
            "Type the cell label, nudge with arrow keys or h/j/k/l (Shift = 50 px, Alt = 1 px), " +
            "then Enter or Space to click. Backspace returns to the grid.\n\n" +
            "Ctrl+Alt+F12 pauses or resumes hints. The tray menu also has Pause, Skip browsers, Settings, and Quit.\n\n" +
            "Web browsers are skipped by default so your Vimium extension keeps handling web pages. " +
            "Uncheck \"Skip web browsers\" in Settings to label browser controls with this app too.\n\n" +
            "If Shift+F misfires in an app, add its process name to the skip list in Settings, " +
            "or turn off Shift+F and use Alt+; instead.",
            "Vimium Desktop - How to use",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
