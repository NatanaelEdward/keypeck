namespace KeyPeck.Core;

public static class ContextDetectors
{
    private static readonly string[] TerminalProcessNames =
    {
        "windowsterminal", "conhost", "cmd", "powershell", "pwsh", "wt", "mintty", "putty",
        "wezterm", "alacritty", "kitty", "conemu", "conemu64", "hyper", "tabby", "wsl", "wslhost",
    };

    private static readonly string[] TerminalWindowClassNames =
    {
        "CASCADIA_HOSTING_WINDOW_CLASS", "ConsoleWindowClass", "mintty", "PuTTY",
        "org.wezfurlong.wezterm", "Alacritty", "Kitty",
    };

    private static readonly string[] RemoteOrVmProcessNames =
    {
        "mstsc", "vmconnect", "vmware", "vmplayer", "vmware-vmx", "virtualbox", "virtualboxvm",
        "vboxheadless", "qemu-system-x86_64", "vncviewer", "tightvnc", "teamviewer", "anydesk",
        "parsec", "moonlight",
    };

    private static readonly string[] ScreenReaderProcessNames =
    {
        "nvda", "narrator", "jfw", "jaws", "fusion", "zoomtext", "dolphin", "supernova",
    };

    private static readonly HashSet<string> TerminalProcessSet = new(TerminalProcessNames, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> TerminalWindowClassSet = new(TerminalWindowClassNames, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> RemoteOrVmProcessSet = new(RemoteOrVmProcessNames, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ScreenReaderProcessSet = new(ScreenReaderProcessNames, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> TerminalProcesses { get; } = Array.AsReadOnly(TerminalProcessNames);

    public static IReadOnlyCollection<string> TerminalWindowClasses { get; } = Array.AsReadOnly(TerminalWindowClassNames);

    public static IReadOnlyCollection<string> RemoteOrVmProcesses { get; } = Array.AsReadOnly(RemoteOrVmProcessNames);

    public static IReadOnlyCollection<string> ScreenReaderProcesses { get; } = Array.AsReadOnly(ScreenReaderProcessNames);

    public static bool IsTerminal(string? processName, string? windowClass) =>
        TerminalProcessSet.Contains(AppSettings.NormalizeProcessName(processName))
        || TerminalWindowClassSet.Contains(NormalizeWindowClass(windowClass));

    public static bool IsRemoteOrVm(string? processName) =>
        RemoteOrVmProcessSet.Contains(AppSettings.NormalizeProcessName(processName));

    public static bool IsScreenReader(string? processName) =>
        ScreenReaderProcessSet.Contains(AppSettings.NormalizeProcessName(processName));

    private static string NormalizeWindowClass(string? windowClass) =>
        string.IsNullOrWhiteSpace(windowClass) ? string.Empty : windowClass.Trim();
}
