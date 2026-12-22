using System.Windows;
using VimiumDesktop.Core;

namespace VimiumDesktop;

public partial class SettingsWindow : Window
{
    private readonly Action<AppSettings> _onSave;

    public SettingsWindow(AppSettings current, Action<AppSettings> onSave)
    {
        InitializeComponent();
        _onSave = onSave;
        ShiftFCheck.IsChecked = current.UseShiftF;
        AltSemicolonCheck.IsChecked = current.UseAltSemicolon;
        SkipBrowsersCheck.IsChecked = current.SkipBrowsers;
        ExtraSkipBox.Text = string.Join(Environment.NewLine, current.ExtraSkippedProcesses);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ShiftFCheck.IsChecked != true && AltSemicolonCheck.IsChecked != true)
        {
            ValidationText.Text = "Enable at least one trigger (Shift+F or Alt+;).";
            return;
        }

        var lines = ExtraSkipBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        var updated = new AppSettings
        {
            UseShiftF = ShiftFCheck.IsChecked == true,
            UseAltSemicolon = AltSemicolonCheck.IsChecked == true,
            SkipBrowsers = SkipBrowsersCheck.IsChecked == true,
            ExtraSkippedProcesses = AppSettings.NormalizeProcesses(lines),
        };

        _onSave(updated);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
