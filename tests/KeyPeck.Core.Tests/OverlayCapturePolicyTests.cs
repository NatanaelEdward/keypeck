using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class OverlayCapturePolicyTests
{
    private const int VkA = 0x41;
    private const int VkB = 0x42;
    private const int VkC = 0x43;
    private const int VkD = 0x44;
    private const int VkE = 0x45;
    private const int VkF = 0x46;
    private const int VkG = 0x47;
    private const int VkH = 0x48;
    private const int VkM = 0x4D;
    private const int VkN = 0x4E;
    private const int VkP = 0x50;
    private const int VkS = 0x53;
    private const int VkW = 0x57;
    private const int VkY = 0x59;
    private const int VkZ = 0x5A;
    private const int VkGermanSemicolon = 0xBC;

    private static readonly Keymap GermanKeymap =
        new(new AppSettings(), TestLayouts.German);

    private static readonly Keymap RussianKeymap =
        new(new AppSettings(), TestLayouts.Russian, TestLayouts.Us);

    private static OverlayKeyRoute Route(
        int vk,
        OverlayMode mode,
        ModifierKeys modifiers = ModifierKeys.None,
        bool isRepeat = false,
        bool isPauseHotkey = false,
        Keymap? keymap = null) =>
        OverlayCapturePolicy.Route(vk, modifiers, isRepeat, isPauseHotkey, mode, keymap);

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
    public void Nudge_PlainLettersOutsideHjkl_KeymapRoutes_LegacyNullCancels(int vk)
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(vk, OverlayMode.Nudge, keymap: Keymap.UsDefault));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(vk, OverlayMode.Nudge));
    }

    [Theory]
    [InlineData(VkS)]
    [InlineData(VkA)]
    [InlineData(VkD)]
    [InlineData(VkF)]
    [InlineData(VkE)]
    [InlineData(VkW)]
    [InlineData(VkC)]
    [InlineData(VkP)]
    [InlineData(VkG)]
    [InlineData(VkN)]
    [InlineData(VkM)]
    public void Nudge_SubgridLabelsAndCycleKeys_RouteWithKeymap(int vk)
    {
        foreach (var modifiers in new[]
        {
            ModifierKeys.None,
            ModifierKeys.Shift,
            ModifierKeys.Alt,
            ModifierKeys.Shift | ModifierKeys.Alt,
        })
        {
            Assert.Equal(
                OverlayKeyRoute.SuppressAndRoute,
                Route(vk, OverlayMode.Nudge, modifiers, keymap: Keymap.UsDefault));
        }
    }

    [Theory]
    [InlineData(VkS)]
    [InlineData(VkD)]
    [InlineData(VkN)]
    [InlineData(VkM)]
    public void Nudge_KeymapCtrlWinAltGrLetter_CancelsAndPassesThrough(int vk)
    {
        foreach (var modifiers in new[] { ModifierKeys.Ctrl, ModifierKeys.Win, ModifierKeys.AltGr })
        {
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(vk, OverlayMode.Nudge, modifiers, keymap: Keymap.UsDefault));
        }
    }

    [Theory]
    [InlineData(VirtualKeys.Tab)]
    [InlineData(VkGermanSemicolon)]
    public void Nudge_KeymapNonLetterKeys_CancelAndPassThrough(int vk)
    {
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(vk, OverlayMode.Nudge, keymap: Keymap.UsDefault));
    }

    [Fact]
    public void NullKeymap_PreservesPhase0UsOnlyPolicy()
    {
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VkGermanSemicolon, OverlayMode.Scanning));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning));
    }

    [Fact]
    public void GermanKeymap_Scanning_GridKeyRequiresShift()
    {
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Scanning, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Scanning, ModifierKeys.Alt, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VkGermanSemicolon, OverlayMode.Scanning, ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Scanning, ModifierKeys.Shift | ModifierKeys.Alt, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.Escape, OverlayMode.Scanning, keymap: GermanKeymap));
    }

    [Fact]
    public void GermanKeymap_Grid_LabelsRouteAndNonLabelsCancel()
    {
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkY, OverlayMode.Grid, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkZ, OverlayMode.Grid, ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkA, OverlayMode.Grid, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Back, OverlayMode.Grid, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Escape, OverlayMode.Grid, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Grid, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Grid, ModifierKeys.Shift, keymap: GermanKeymap));
    }

    [Fact]
    public void GermanKeymap_Hints_LabelsRouteAndExtraGridModifiersCancel()
    {
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Hints, ModifierKeys.Alt | ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VkGermanSemicolon, OverlayMode.Hints, ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VkY, OverlayMode.Hints, ModifierKeys.Alt, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VkZ, OverlayMode.Hints, ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Back, OverlayMode.Hints, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Escape, OverlayMode.Hints, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Hints, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Return, OverlayMode.Hints, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Space, OverlayMode.Hints, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VkGermanSemicolon, OverlayMode.Hints, ModifierKeys.Alt, keymap: GermanKeymap));
    }

    [Fact]
    public void UsKeymap_ExtraModifiersOnGridKey_CancelAndPassThrough()
    {
        var us = Keymap.UsDefault;
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, keymap: us));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Hints, keymap: us));
        foreach (var modifiers in new[] { ModifierKeys.Shift, ModifierKeys.Alt, ModifierKeys.Shift | ModifierKeys.Alt })
        {
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, modifiers, keymap: us));
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(VirtualKeys.SemicolonUs, OverlayMode.Hints, modifiers, keymap: us));
        }
    }

    [Fact]
    public void GermanKeymap_Nudge_UsesLabelMatchingAndFixedKeys()
    {
        foreach (var modifiers in new[]
        {
            ModifierKeys.None,
            ModifierKeys.Shift,
            ModifierKeys.Alt,
            ModifierKeys.Shift | ModifierKeys.Alt,
        })
        {
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.H, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.J, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.K, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.L, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.R, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Return, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Space, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
            Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Left, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
        }

        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkA, OverlayMode.Nudge, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkY, OverlayMode.Nudge, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Nudge, keymap: GermanKeymap));
    }

    [Fact]
    public void GermanKeymap_CancelModifiersAndModifierKeysStillWin()
    {
        foreach (var modifiers in new[] { ModifierKeys.Ctrl, ModifierKeys.Win, ModifierKeys.AltGr })
        {
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(VkY, OverlayMode.Grid, modifiers, keymap: GermanKeymap));
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(VkY, OverlayMode.Hints, modifiers, keymap: GermanKeymap));
            Assert.Equal(
                OverlayKeyRoute.PassThroughAndCancel,
                Route(VirtualKeys.Left, OverlayMode.Nudge, modifiers, keymap: GermanKeymap));
        }

        Assert.Equal(
            OverlayKeyRoute.PassThrough,
            Route(VirtualKeys.LShift, OverlayMode.Grid, ModifierKeys.Shift, keymap: GermanKeymap));
        Assert.Equal(OverlayKeyRoute.PassThrough, Route(VkY, OverlayMode.None, keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(
                VirtualKeys.F12,
                OverlayMode.Grid,
                ModifierKeys.Ctrl | ModifierKeys.Alt,
                isPauseHotkey: true,
                keymap: GermanKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(
                VirtualKeys.F12,
                OverlayMode.Hints,
                ModifierKeys.Ctrl | ModifierKeys.Alt,
                isRepeat: true,
                isPauseHotkey: true,
                keymap: GermanKeymap));
    }

    [Fact]
    public void RussianFallbackKeymap_UsesPhysicalFallbackForGridLabelsAndNudge()
    {
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkH, OverlayMode.Grid, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkH, OverlayMode.Hints, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.H, OverlayMode.Nudge, keymap: RussianKeymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.J, OverlayMode.Nudge, ModifierKeys.Alt, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VirtualKeys.Left, OverlayMode.Nudge, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkA, OverlayMode.Nudge, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Nudge, keymap: RussianKeymap));
        Assert.Equal(OverlayKeyRoute.PassThroughAndCancel, Route(VirtualKeys.Tab, OverlayMode.Hints, keymap: RussianKeymap));
    }

    [Fact]
    public void RussianShiftedSemicolonFallbackKeymap_UsesUsPhysicalGridKey()
    {
        var keymap = new Keymap(new AppSettings(), TestLayouts.RussianShiftedSemicolon, TestLayouts.Us);
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, keymap: keymap));
        Assert.Equal(
            OverlayKeyRoute.SuppressAndRoute,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Hints, keymap: keymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(0x34, OverlayMode.Scanning, ModifierKeys.Shift, keymap: keymap));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(0x34, OverlayMode.Hints, ModifierKeys.Alt | ModifierKeys.Shift, keymap: keymap));
    }

    [Fact]
    public void RussianKeymapWithoutFallback_LabelsStillFallBackToPhysicalPositions()
    {
        var noFallback = new Keymap(new AppSettings(), TestLayouts.Russian);
        Assert.Equal(OverlayKeyRoute.SuppressAndRoute, Route(VkH, OverlayMode.Hints, keymap: noFallback));
        Assert.Equal(
            OverlayKeyRoute.PassThroughAndCancel,
            Route(VirtualKeys.SemicolonUs, OverlayMode.Scanning, keymap: noFallback));
    }
}
