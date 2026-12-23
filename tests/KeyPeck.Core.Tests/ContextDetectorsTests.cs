using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ContextDetectorsTests
{
    [Theory]
    [InlineData("windowsterminal")]
    [InlineData("conhost")]
    [InlineData("cmd")]
    [InlineData("powershell")]
    [InlineData("pwsh")]
    [InlineData("wt")]
    [InlineData("mintty")]
    [InlineData("putty")]
    [InlineData("wezterm")]
    [InlineData("alacritty")]
    [InlineData("kitty")]
    [InlineData("conemu")]
    [InlineData("conemu64")]
    [InlineData("hyper")]
    [InlineData("tabby")]
    [InlineData("wsl")]
    [InlineData("wslhost")]
    public void IsTerminal_ListedProcess_IsTrue(string processName)
    {
        Assert.True(ContextDetectors.IsTerminal(processName, null));
    }

    [Theory]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("ConsoleWindowClass")]
    [InlineData("mintty")]
    [InlineData("PuTTY")]
    [InlineData("org.wezfurlong.wezterm")]
    [InlineData("Alacritty")]
    [InlineData("Kitty")]
    public void IsTerminal_ListedWindowClass_IsTrue(string windowClass)
    {
        Assert.True(ContextDetectors.IsTerminal(null, windowClass));
    }

    [Theory]
    [InlineData("CMD.EXE")]
    [InlineData("  WindowsTerminal.EXE  ")]
    [InlineData("PowerShell.exe")]
    [InlineData("ConHost.exe")]
    [InlineData("pwsh.EXE")]
    public void IsTerminal_ProcessNormalization_TrimsCaseAndExeSuffix(string processName)
    {
        Assert.True(ContextDetectors.IsTerminal(processName, null));
    }

    [Theory]
    [InlineData("  ConsoleWindowClass  ")]
    [InlineData("consolewindowclass")]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("cascadia_hosting_window_class")]
    [InlineData(" putty ")]
    public void IsTerminal_WindowClassNormalization_TrimsAndIgnoresCase(string windowClass)
    {
        Assert.True(ContextDetectors.IsTerminal(null, windowClass));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "   ")]
    [InlineData("chrome", null)]
    [InlineData("notepad", "Notepad")]
    [InlineData("explorer", "CabinetWClass")]
    [InlineData(null, "Chrome_WidgetWin_1")]
    [InlineData("CODE.EXE", "Chrome_WidgetWin_1")]
    public void IsTerminal_UnknownInputs_IsFalse(string? processName, string? windowClass)
    {
        Assert.False(ContextDetectors.IsTerminal(processName, windowClass));
    }

    [Fact]
    public void IsTerminal_ProcessOrClassMatch_IsTrue()
    {
        Assert.True(ContextDetectors.IsTerminal("notepad", "ConsoleWindowClass"));
        Assert.True(ContextDetectors.IsTerminal("cmd.exe", "Chrome_WidgetWin_1"));
    }

    [Theory]
    [InlineData("mstsc")]
    [InlineData("vmconnect")]
    [InlineData("vmware")]
    [InlineData("vmplayer")]
    [InlineData("vmware-vmx")]
    [InlineData("virtualbox")]
    [InlineData("virtualboxvm")]
    [InlineData("vboxheadless")]
    [InlineData("qemu-system-x86_64")]
    [InlineData("vncviewer")]
    [InlineData("tightvnc")]
    [InlineData("teamviewer")]
    [InlineData("anydesk")]
    [InlineData("parsec")]
    [InlineData("moonlight")]
    public void IsRemoteOrVm_ListedProcess_IsTrue(string processName)
    {
        Assert.True(ContextDetectors.IsRemoteOrVm(processName));
    }

    [Theory]
    [InlineData("MSTSC.EXE")]
    [InlineData("  VMware.exe  ")]
    [InlineData("TeamViewer.EXE")]
    [InlineData("QEMU-SYSTEM-X86_64.EXE")]
    public void IsRemoteOrVm_ProcessNormalization_TrimsCaseAndExeSuffix(string processName)
    {
        Assert.True(ContextDetectors.IsRemoteOrVm(processName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("chrome")]
    [InlineData("notepad")]
    [InlineData("cmd")]
    [InlineData("nvda")]
    [InlineData("mstsc2")]
    [InlineData("mstsc.exe.bak")]
    public void IsRemoteOrVm_UnknownInputs_IsFalse(string? processName)
    {
        Assert.False(ContextDetectors.IsRemoteOrVm(processName));
    }

    [Theory]
    [InlineData("nvda")]
    [InlineData("narrator")]
    [InlineData("jfw")]
    [InlineData("jaws")]
    [InlineData("fusion")]
    [InlineData("zoomtext")]
    [InlineData("dolphin")]
    [InlineData("supernova")]
    public void IsScreenReader_ListedProcess_IsTrue(string processName)
    {
        Assert.True(ContextDetectors.IsScreenReader(processName));
    }

    [Theory]
    [InlineData("NVDA.EXE")]
    [InlineData("  Narrator.exe  ")]
    [InlineData("JFW.EXE")]
    [InlineData("ZoomText.Exe")]
    public void IsScreenReader_ProcessNormalization_TrimsCaseAndExeSuffix(string processName)
    {
        Assert.True(ContextDetectors.IsScreenReader(processName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("chrome")]
    [InlineData("notepad")]
    [InlineData("cmd")]
    [InlineData("mstsc")]
    [InlineData("nvda2")]
    [InlineData("nvda.exe.bak")]
    public void IsScreenReader_UnknownInputs_IsFalse(string? processName)
    {
        Assert.False(ContextDetectors.IsScreenReader(processName));
    }

    [Fact]
    public void ExposedLists_ContainEveryListedEntry()
    {
        var terminals = new[]
        {
            "windowsterminal", "conhost", "cmd", "powershell", "pwsh", "wt", "mintty", "putty",
            "wezterm", "alacritty", "kitty", "conemu", "conemu64", "hyper", "tabby", "wsl", "wslhost",
        };
        var classes = new[]
        {
            "CASCADIA_HOSTING_WINDOW_CLASS", "ConsoleWindowClass", "mintty", "PuTTY",
            "org.wezfurlong.wezterm", "Alacritty", "Kitty",
        };
        var remote = new[]
        {
            "mstsc", "vmconnect", "vmware", "vmplayer", "vmware-vmx", "virtualbox", "virtualboxvm",
            "vboxheadless", "qemu-system-x86_64", "vncviewer", "tightvnc", "teamviewer", "anydesk",
            "parsec", "moonlight",
        };
        var readers = new[]
        {
            "nvda", "narrator", "jfw", "jaws", "fusion", "zoomtext", "dolphin", "supernova",
        };

        AssertContainsAll(ContextDetectors.TerminalProcesses, terminals);
        AssertContainsAll(ContextDetectors.TerminalWindowClasses, classes);
        AssertContainsAll(ContextDetectors.RemoteOrVmProcesses, remote);
        AssertContainsAll(ContextDetectors.ScreenReaderProcesses, readers);

        Assert.Equal(terminals.Length, ContextDetectors.TerminalProcesses.Count);
        Assert.Equal(classes.Length, ContextDetectors.TerminalWindowClasses.Count);
        Assert.Equal(remote.Length, ContextDetectors.RemoteOrVmProcesses.Count);
        Assert.Equal(readers.Length, ContextDetectors.ScreenReaderProcesses.Count);
    }

    [Fact]
    public void ExposedLists_AreReadOnly()
    {
        AssertReadOnly(ContextDetectors.TerminalProcesses);
        AssertReadOnly(ContextDetectors.TerminalWindowClasses);
        AssertReadOnly(ContextDetectors.RemoteOrVmProcesses);
        AssertReadOnly(ContextDetectors.ScreenReaderProcesses);
    }

    private static void AssertContainsAll(IReadOnlyCollection<string> actual, string[] expected)
    {
        foreach (var entry in expected)
        {
            Assert.Contains(entry, actual, StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void AssertReadOnly(IReadOnlyCollection<string> collection)
    {
        if (collection is ICollection<string> mutable)
        {
            Assert.True(mutable.IsReadOnly);
        }
    }
}
