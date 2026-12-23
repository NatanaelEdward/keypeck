using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class OverlayCapturePolicyTests
{
    private const int VkA = 0x41;
    private const int VkB = 0x42;
    private const int VkC = 0x43;
    private const int VkE = 0x45;
    private const int VkM = 0x4D;
    private const int VkZ = 0x5A;

    private static OverlayKeyRoute Route(
        int vk,
        OverlayMode mode,
        ModifierKeys modifiers = ModifierKeys.None,
        bool isRepeat = false,
        bool isPauseHotkey = false) =>
        OverlayCapturePolicy.Route(vk, modifiers, isRepeat, isPauseHotkey, mode);

    [Theory]
    [InlineData(VkC, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.Tab, ModifierKeys.Win)]
    [InlineData(VirtualKeys.Tab, ModifierKeys.Alt)]
    [InlineData(VkE, ModifierKeys.AltGr)]
    public void Hints_ChordModifiers_CancelAndPassThrough(int vk, ModifierKeys modifiers)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Hints, modifiers));
    }

    [Theory]
    [InlineData(VirtualKeys.J, ModifierKeys.Shift)]
    [InlineData(VirtualKeys.J, ModifierKeys.Alt)]
    public void Hints_ShiftOrAltWithLabelKey_Routes(int vk, ModifierKeys modifiers)
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Hints, modifiers));
    }

    [Theory]
    [InlineData(VirtualKeys.J)]
    [InlineData(VirtualKeys.Back)]
    [InlineData(VirtualKeys.Escape)]
    [InlineData(VirtualKeys.SemicolonUs)]
    [InlineData(VkA)]
    [InlineData(VkZ)]
    public void Hints_PlainLabelKeys_Route(int vk)
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Hints));
    }

    [Theory]
    [InlineData(VirtualKeys.Tab)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Space)]
    public void Hints_PlainNonLabelKeys_CancelAndPassThrough(int vk)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Hints));
    }

    [Fact]
    public void RepeatOfRoutedKey_StillRoutes()
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.J, OverlayMode.Hints, isRepeat: true));
    }

    [Theory]
    [InlineData(VirtualKeys.LShift, ModifierKeys.Shift)]
    [InlineData(VirtualKeys.RShift, ModifierKeys.Shift)]
    [InlineData(VirtualKeys.Shift, ModifierKeys.Shift)]
    [InlineData(VirtualKeys.LCtrl, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.RCtrl, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.Ctrl, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.LAlt, ModifierKeys.Alt)]
    [InlineData(VirtualKeys.RAlt, ModifierKeys.AltGr)]
    [InlineData(VirtualKeys.Alt, ModifierKeys.Alt)]
    [InlineData(VirtualKeys.LWin, ModifierKeys.Win)]
    [InlineData(VirtualKeys.RWin, ModifierKeys.Win)]
    public void ModifierKeysAlone_PassThroughInAllModes(int vk, ModifierKeys modifiers)
    {
        foreach (var mode in new[] { OverlayMode.None, OverlayMode.Scanning, OverlayMode.Hints, OverlayMode.Grid, OverlayMode.Nudge })
        {
            Assert.Equal(OverlayKeyRoute.PassThrough, Route(vk, mode, modifiers));
        }
    }

    [Theory]
    [InlineData(OverlayMode.None)]
    [InlineData(OverlayMode.Scanning)]
    [InlineData(OverlayMode.Hints)]
    [InlineData(OverlayMode.Grid)]
    [InlineData(OverlayMode.Nudge)]
    public void PauseHotkey_AlwaysRoutes(OverlayMode mode)
    {
        var modifiers = ModifierKeys.Ctrl | ModifierKeys.Alt;
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.F12, mode, modifiers, isPauseHotkey: true));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.F12, mode, modifiers, isRepeat: true, isPauseHotkey: true));
    }

    [Theory]
    [InlineData(VirtualKeys.Escape)]
    [InlineData(VirtualKeys.SemicolonUs)]
    public void Scanning_EscapeAndSemicolon_Route(int vk)
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Scanning));
    }

    [Theory]
    [InlineData(VkA)]
    [InlineData(VkZ)]
    [InlineData(VirtualKeys.Tab)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Space)]
    [InlineData(VirtualKeys.Back)]
    public void Scanning_OtherKeys_CancelAndPassThrough(int vk)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Scanning));
    }

    [Fact]
    public void Scanning_CtrlKey_CancelsAndPassesThrough()
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VkA, OverlayMode.Scanning, ModifierKeys.Ctrl));
    }

    [Fact]
    public void Grid_LettersBackspaceEscape_Route()
    {
        for (var vk = 0x41; vk <= 0x5A; vk++)
        {
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Grid));
        }

        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Back, OverlayMode.Grid));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Escape, OverlayMode.Grid));
    }

    [Theory]
    [InlineData(VkA)]
    [InlineData(VkZ)]
    public void Grid_CtrlLetter_CancelsAndPassesThrough(int vk)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Grid, ModifierKeys.Ctrl));
    }

    [Fact]
    public void Grid_Tab_CancelsAndPassesThrough()
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Grid));
    }

    [Theory]
    [InlineData(VirtualKeys.Left)]
    [InlineData(VirtualKeys.Up)]
    [InlineData(VirtualKeys.Right)]
    [InlineData(VirtualKeys.Down)]
    [InlineData(VirtualKeys.H)]
    [InlineData(VirtualKeys.J)]
    [InlineData(VirtualKeys.K)]
    [InlineData(VirtualKeys.L)]
    [InlineData(VirtualKeys.R)]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.Space)]
    [InlineData(VirtualKeys.Back)]
    [InlineData(VirtualKeys.Escape)]
    public void Nudge_KeysWithOptionalShiftOrAlt_Route(int vk)
    {
        foreach (var modifiers in new[]
        {
            ModifierKeys.None,
            ModifierKeys.Shift,
            ModifierKeys.Alt,
            ModifierKeys.Shift | ModifierKeys.Alt,
        })
        {
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Nudge, modifiers));
        }
    }

    [Theory]
    [InlineData(VirtualKeys.Left, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.J, ModifierKeys.Ctrl)]
    [InlineData(VirtualKeys.Left, ModifierKeys.Win)]
    [InlineData(VirtualKeys.J, ModifierKeys.Win)]
    [InlineData(VirtualKeys.Left, ModifierKeys.AltGr)]
    [InlineData(VirtualKeys.J, ModifierKeys.AltGr)]
    public void Nudge_CtrlWinAltGr_CancelsAndPassesThrough(int vk, ModifierKeys modifiers)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Nudge, modifiers));
    }

    [Theory]
    [InlineData(VkA)]
    [InlineData(VkB)]
    [InlineData(VkM)]
    [InlineData(VirtualKeys.F)]
    [InlineData(VirtualKeys.G)]
    [InlineData(VirtualKeys.I)]
    public void Nudge_PlainLettersOutsideHjkl_CancelAndPassThrough(int vk)
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Nudge));
    }
}
