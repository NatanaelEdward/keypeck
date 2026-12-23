using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class KeymapTests
{
    private const int VkA = 0x41;
    private const int VkF = 0x46;
    private const int VkG = 0x47;
    private const int VkH = 0x48;
    private const int VkI = 0x49;
    private const int VkJ = 0x4A;
    private const int VkK = 0x4B;
    private const int VkL = 0x4C;
    private const int VkSemicolon = 0xBA;
    private const int VkGermanSemicolon = 0xBC;
    private const int VkF12 = 0x7B;

    private static Keymap Map(IKeyboardLayout layout, IKeyboardLayout? fallback = null, AppSettings? settings = null) =>
        new(settings ?? new AppSettings(), layout, fallback);

    [Fact]
    public void UsDefault_ExposesUsLayoutAndResolvesFixedChords()
    {
        var keymap = Keymap.UsDefault;
        Assert.True(keymap.ProducesLatinLetters);
        Assert.Same(UsKeyboardLayout.Instance, keymap.Layout);

        Assert.True(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out var kind, out var guarded));
        Assert.Equal(TriggerKind.ShiftF, kind);
        Assert.True(guarded);
        Assert.False(keymap.TryMatchTrigger(VkF, ModifierKeys.None, out kind, out guarded));
        Assert.Equal(TriggerKind.None, kind);
        Assert.False(guarded);

        Assert.True(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out kind, out guarded));
        Assert.Equal(TriggerKind.AltSemicolon, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.AltGr, out _, out _));
        Assert.False(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Ctrl | ModifierKeys.Alt, out _, out _));

        Assert.True(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.None));
        Assert.False(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.Shift));

        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollDown, VkJ, ModifierKeys.None));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.ScrollDown, VkJ, ModifierKeys.Shift));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollUp, VkK, ModifierKeys.None));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredDown, VkJ, ModifierKeys.Alt));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredDown, VkJ, ModifierKeys.None));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredUp, VkK, ModifierKeys.Alt));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredUp, VkK, ModifierKeys.AltGr));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.GoBack, VkH, ModifierKeys.Shift));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.GoBack, VkH, ModifierKeys.None));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.GoForward, VkL, ModifierKeys.Shift));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.Pause, VkF12, ModifierKeys.Ctrl | ModifierKeys.Alt));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.Pause, VkF12, ModifierKeys.AltGr));
        Assert.False(keymap.MatchesGlobalAction(GlobalAction.FocusInput, VkG, ModifierKeys.None));

        Assert.True(keymap.MatchesFocusStart(VkG, ModifierKeys.None));
        Assert.False(keymap.MatchesFocusStart(VkG, ModifierKeys.Shift));
        Assert.True(keymap.MatchesFocusEnd(VkI, ModifierKeys.None));
        Assert.False(keymap.MatchesFocusEnd(VkI, ModifierKeys.Alt));

        Assert.True(keymap.TryGetLabelCharacter(VkJ, out var label));
        Assert.Equal('j', label);
        Assert.False(keymap.TryGetLabelCharacter(0x31, out _));
    }

    [Fact]
    public void GermanLayout_GridKeyAndAltSemicolonTriggerRequireShift()
    {
        var keymap = Map(TestLayouts.German);
        Assert.True(keymap.ProducesLatinLetters);

        Assert.True(keymap.MatchesGridKey(VkGermanSemicolon, ModifierKeys.Shift));
        Assert.False(keymap.MatchesGridKey(VkGermanSemicolon, ModifierKeys.None));
        Assert.False(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.None));

        Assert.True(keymap.TryMatchTrigger(
            VkGermanSemicolon,
            ModifierKeys.Alt | ModifierKeys.Shift,
            out var kind,
            out var guarded));
        Assert.Equal(TriggerKind.AltSemicolon, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(VkGermanSemicolon, ModifierKeys.Alt, out _, out _));
        Assert.True(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out kind, out _));
        Assert.Equal(TriggerKind.ShiftF, kind);

        Assert.True(keymap.TryGetLabelCharacter(0x59, out var label));
        Assert.Equal('z', label);
        Assert.True(keymap.TryGetLabelCharacter(0x5A, out label));
        Assert.Equal('y', label);
    }

    [Fact]
    public void AzertyLayout_LabelsMapToTypedCharacters()
    {
        var keymap = Map(TestLayouts.Azerty);
        Assert.True(keymap.TryGetLabelCharacter(0x51, out var label));
        Assert.Equal('a', label);
        Assert.True(keymap.TryGetLabelCharacter(VkA, out label));
        Assert.Equal('q', label);
        Assert.True(keymap.TryGetLabelCharacter(VkH, out label));
        Assert.Equal('h', label);
    }

    [Fact]
    public void RussianLayout_FallsBackToUsForTriggersGridLabelsAndActions()
    {
        var keymap = Map(TestLayouts.Russian, TestLayouts.Us);
        Assert.False(keymap.ProducesLatinLetters);
        Assert.Same(TestLayouts.Russian, keymap.Layout);

        Assert.True(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out var kind, out var guarded));
        Assert.Equal(TriggerKind.ShiftF, kind);
        Assert.True(guarded);
        Assert.True(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out kind, out guarded));
        Assert.Equal(TriggerKind.AltSemicolon, kind);
        Assert.False(guarded);
        Assert.True(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.None));

        Assert.True(keymap.TryGetLabelCharacter(VkJ, out var label));
        Assert.Equal('j', label);
        Assert.True(keymap.MatchesNudgeKey(VkJ, ModifierKeys.None, out var direction));
        Assert.Equal(NudgeDirection.Down, direction);
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollDown, VkJ, ModifierKeys.None));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredUp, VkK, ModifierKeys.Alt));
        Assert.True(keymap.MatchesGlobalAction(GlobalAction.Pause, VkF12, ModifierKeys.Ctrl | ModifierKeys.Alt));
        Assert.True(keymap.MatchesFocusStart(VkG, ModifierKeys.None));
        Assert.True(keymap.MatchesFocusEnd(VkI, ModifierKeys.None));
    }

    [Fact]
    public void RussianShiftedSemicolonFallback_GridTriggerLabelsAndNudgeUseUsPhysicalKeys()
    {
        var keymap = Map(TestLayouts.RussianShiftedSemicolon, TestLayouts.Us);
        Assert.False(keymap.ProducesLatinLetters);
        Assert.True(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.None));
        Assert.False(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.Shift));
        Assert.False(keymap.MatchesGridKey(0x34, ModifierKeys.Shift));
        Assert.True(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out var kind, out var guarded));
        Assert.Equal(TriggerKind.AltSemicolon, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(0x34, ModifierKeys.Alt | ModifierKeys.Shift, out _, out _));
        Assert.False(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt | ModifierKeys.Shift, out kind, out _));
        Assert.Equal(TriggerKind.None, kind);
        Assert.True(keymap.TryGetLabelCharacter(VkJ, out var label));
        Assert.Equal('j', label);
        Assert.True(keymap.MatchesNudgeKey(VkJ, ModifierKeys.None, out var direction));
        Assert.Equal(NudgeDirection.Down, direction);
    }

    [Fact]
    public void RussianLayout_WithoutFallback_LabelsStillUseUsPhysicalPositions()
    {
        var keymap = Map(TestLayouts.Russian);
        Assert.True(keymap.TryGetLabelCharacter(VkH, out var label));
        Assert.Equal('h', label);
        Assert.False(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out _, out _));
        Assert.False(keymap.MatchesGridKey(VkSemicolon, ModifierKeys.None));
    }

    [Fact]
    public void CustomTriggers_ResolveAndReportGuardedFlag()
    {
        var settings = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = false,
            CustomTriggers = new List<TriggerBinding>
            {
                new() { Chord = "Ctrl+J", Guarded = true },
                new() { Chord = "Alt+K", Guarded = false },
                new() { Chord = "g i", Guarded = true },
                new() { Chord = "Nope+X", Guarded = true },
            },
        };
        var keymap = Map(TestLayouts.Us, settings: settings);

        Assert.True(keymap.TryMatchTrigger(VkJ, ModifierKeys.Ctrl, out var kind, out var guarded));
        Assert.Equal(TriggerKind.Custom, kind);
        Assert.True(guarded);
        Assert.True(keymap.TryMatchTrigger(VkK, ModifierKeys.Alt, out kind, out guarded));
        Assert.Equal(TriggerKind.Custom, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(VkJ, ModifierKeys.Ctrl | ModifierKeys.Shift, out _, out _));
        Assert.False(keymap.TryMatchTrigger(VkJ, ModifierKeys.AltGr, out _, out _));
        Assert.False(keymap.TryMatchTrigger(VkJ, ModifierKeys.Alt, out _, out _));
        Assert.False(keymap.TryMatchTrigger(VkL, ModifierKeys.Alt, out _, out _));

        Assert.False(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out kind, out guarded));
        Assert.Equal(TriggerKind.None, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out _, out _));
    }

    [Fact]
    public void BuiltInTriggers_PrecedeCustomDuplicates_AndFirstCustomWins()
    {
        var settings = new AppSettings
        {
            UseShiftF = true,
            UseAltSemicolon = true,
            CustomTriggers = new List<TriggerBinding>
            {
                new() { Chord = "Shift+F", Guarded = false },
                new() { Chord = "Ctrl+J", Guarded = true },
            },
        };
        settings.CustomTriggers.Add(new TriggerBinding { Chord = "Ctrl+J", Guarded = false });
        settings.CustomTriggers.Add(new TriggerBinding { Chord = "ctrl+j", Guarded = false });

        var keymap = Map(TestLayouts.Us, settings: settings);

        Assert.True(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out var kind, out var guarded));
        Assert.Equal(TriggerKind.ShiftF, kind);
        Assert.True(guarded);

        Assert.True(keymap.TryMatchTrigger(VkJ, ModifierKeys.Ctrl, out kind, out guarded));
        Assert.Equal(TriggerKind.Custom, kind);
        Assert.True(guarded);

        Assert.True(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out kind, out guarded));
        Assert.Equal(TriggerKind.AltSemicolon, kind);
        Assert.False(guarded);
    }

    [Fact]
    public void CustomShiftF_WhenBuiltInDisabled_IsCustomKind()
    {
        var settings = new AppSettings
        {
            UseShiftF = false,
            UseAltSemicolon = false,
            CustomTriggers = new List<TriggerBinding> { new() { Chord = "Shift+F", Guarded = false } },
        };
        var keymap = Map(TestLayouts.Us, settings: settings);
        Assert.True(keymap.TryMatchTrigger(VkF, ModifierKeys.Shift, out var kind, out var guarded));
        Assert.Equal(TriggerKind.Custom, kind);
        Assert.False(guarded);
        Assert.False(keymap.TryMatchTrigger(VkSemicolon, ModifierKeys.Alt, out _, out _));
    }

    [Fact]
    public void MatchesNudgeKey_ArrowsAlwaysAndHjklByLabel()
    {
        var keymap = Map(TestLayouts.German);
        Assert.True(keymap.MatchesNudgeKey(0x25, ModifierKeys.None, out var direction));
        Assert.Equal(NudgeDirection.Left, direction);
        Assert.True(keymap.MatchesNudgeKey(0x27, ModifierKeys.Shift, out direction));
        Assert.Equal(NudgeDirection.Right, direction);
        Assert.True(keymap.MatchesNudgeKey(0x26, ModifierKeys.Alt, out direction));
        Assert.Equal(NudgeDirection.Up, direction);
        Assert.True(keymap.MatchesNudgeKey(0x28, ModifierKeys.Shift | ModifierKeys.Alt, out direction));
        Assert.Equal(NudgeDirection.Down, direction);

        Assert.True(keymap.MatchesNudgeKey(VkH, ModifierKeys.None, out direction));
        Assert.Equal(NudgeDirection.Left, direction);
        Assert.True(keymap.MatchesNudgeKey(VkJ, ModifierKeys.Shift, out direction));
        Assert.Equal(NudgeDirection.Down, direction);
        Assert.True(keymap.MatchesNudgeKey(VkK, ModifierKeys.Alt, out direction));
        Assert.Equal(NudgeDirection.Up, direction);
        Assert.True(keymap.MatchesNudgeKey(VkL, ModifierKeys.None, out direction));
        Assert.Equal(NudgeDirection.Right, direction);
    }

    [Theory]
    [InlineData(ModifierKeys.Ctrl)]
    [InlineData(ModifierKeys.Win)]
    [InlineData(ModifierKeys.AltGr)]
    [InlineData(ModifierKeys.Ctrl | ModifierKeys.Shift)]
    [InlineData(ModifierKeys.Win | ModifierKeys.Alt)]
    public void MatchesNudgeKey_RejectsCtrlWinAltGr(ModifierKeys modifiers)
    {
        var keymap = Keymap.UsDefault;
        Assert.False(keymap.MatchesNudgeKey(0x25, modifiers, out _));
        Assert.False(keymap.MatchesNudgeKey(VkH, modifiers, out _));
        Assert.False(keymap.MatchesNudgeKey(VkJ, modifiers | ModifierKeys.Alt, out _));
    }

    [Fact]
    public void MatchesNudgeKey_NonNudgeKey_ReturnsFalse()
    {
        Assert.False(Keymap.UsDefault.MatchesNudgeKey(VkA, ModifierKeys.None, out _));
    }

    [Fact]
    public void MatchesNudgeKey_UsesLabelMatching_NotHardcodedVirtualKeys()
    {
        var layout = new FakeLayout(
            producesLatinLetters: true,
            new Dictionary<char, (int Vk, bool Shift)>
            {
                ['h'] = (0x58, false),
                ['i'] = (0x49, false),
                ['j'] = (0x59, false),
                ['k'] = (0x5A, false),
                ['l'] = (0x41, false),
                ['x'] = (0x48, false),
            },
            new Dictionary<int, char>
            {
                [0x58] = 'h',
                [0x49] = 'i',
                [0x59] = 'j',
                [0x5A] = 'k',
                [0x41] = 'l',
                [0x48] = 'x',
            });
        var keymap = Map(layout);

        Assert.True(keymap.MatchesNudgeKey(0x58, ModifierKeys.None, out var direction));
        Assert.Equal(NudgeDirection.Left, direction);
        Assert.False(keymap.MatchesNudgeKey(VkH, ModifierKeys.None, out _));
        Assert.True(keymap.MatchesNudgeKey(0x59, ModifierKeys.None, out direction));
        Assert.Equal(NudgeDirection.Down, direction);
        Assert.True(keymap.MatchesNudgeKey(0x5A, ModifierKeys.None, out direction));
        Assert.Equal(NudgeDirection.Up, direction);
        Assert.True(keymap.MatchesNudgeKey(VkA, ModifierKeys.None, out direction));
        Assert.Equal(NudgeDirection.Right, direction);
        Assert.False(keymap.MatchesNudgeKey(VkI, ModifierKeys.None, out _));
    }
}
