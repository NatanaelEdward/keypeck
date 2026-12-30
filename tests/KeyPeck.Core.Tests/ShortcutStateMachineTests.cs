using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ShortcutStateMachineTests
{
    private const int VkA = 0x41;
    private const int VkC = 0x43;
    private const int VkD = 0x44;
    private const int VkM = 0x4D;
    private const int VkN = 0x4E;
    private const int VkS = 0x53;
    private const int VkX = 0x58;
    private const int VkGermanSemicolon = 0xBC;
    private const long Fg = 0x1234;
    private const int PendingGTimeoutMs = 600;

    private static readonly Keymap GermanKeymap =
        new(new AppSettings(), TestLayouts.German);

    private static readonly Keymap RussianFallbackKeymap =
        new(new AppSettings(), TestLayouts.Russian, TestLayouts.Us);

    private static readonly Func<bool> ThrowBool =
        static () => throw new InvalidOperationException("delegate should not be invoked");

    private static ShortcutContext Ctx(
        bool paused = false,
        OverlayMode overlay = OverlayMode.None,
        long foreground = Fg,
        bool hintsEnabled = true,
        bool altEnabled = true,
        Func<bool>? typingGuard = null,
        Func<bool>? unconditional = null,
        Keymap? keymap = null,
        ContextDecision? decision = null,
        bool scrollEnabled = true,
        bool centerEnabled = true,
        bool navEnabled = true,
        bool focusEnabled = true) =>
        new()
        {
            Paused = paused,
            OverlayMode = overlay,
            ForegroundId = foreground,
            HintsEnabled = hintsEnabled,
            AltTriggerEnabled = altEnabled,
            TypingGuardPass = typingGuard ?? (static () => false),
            UnconditionalPass = unconditional ?? (static () => false),
            Keymap = keymap ?? Keymap.UsDefault,
            ContextDecision = decision ?? new(ContextAction.AllowAll, ContextReason.None, true),
            ScrollKeysEnabled = scrollEnabled,
            CenterScrollEnabled = centerEnabled,
            NavigationKeysEnabled = navEnabled,
            FocusInputEnabled = focusEnabled,
        };

    private static Keymap CustomKeymap(params TriggerBinding[] bindings) =>
        new(
            new AppSettings
            {
                UseShiftF = false,
                UseAltSemicolon = false,
                CustomTriggers = new List<TriggerBinding>(bindings),
            },
            TestLayouts.Us);

    private static Keymap RemappedFocusKeymap()
    {
        var layout = new FakeLayout(
            producesLatinLetters: true,
            new Dictionary<char, (int Vk, bool Shift)>
            {
                ['g'] = (0x55, false),
                ['i'] = (VirtualKeys.I, false),
                ['j'] = (VirtualKeys.J, false),
                [';'] = (VirtualKeys.SemicolonUs, false),
            },
            new Dictionary<int, char>
            {
                [0x55] = 'g',
                [VirtualKeys.I] = 'i',
                [VirtualKeys.J] = 'j',
            });
        return new Keymap(
            new AppSettings { UseShiftF = false, UseAltSemicolon = false },
            layout);
    }

    private static ShortcutDecision KeyDown(
        ShortcutStateMachine machine,
        int virtualKey,
        ShortcutContext context,
        bool repeat = false,
        bool ownInjected = false) =>
        machine.ProcessKey(virtualKey, isDown: true, repeat, ownInjected, context);

    private static ShortcutDecision KeyUp(
        ShortcutStateMachine machine,
        int virtualKey,
        ShortcutContext context,
        bool ownInjected = false) =>
        machine.ProcessKey(virtualKey, isDown: false, isRepeat: false, ownInjected, context);

    private static void Press(ShortcutStateMachine machine, int virtualKey, ShortcutContext context)
    {
        var decision = KeyDown(machine, virtualKey, context);
        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
    }

    [Fact]
    public void OwnInjectedKey_AlwaysPassesThroughWithoutChangingState()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints, typingGuard: ThrowBool, unconditional: ThrowBool);

        var routed = KeyDown(machine, VirtualKeys.J, hints, ownInjected: true);
        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), routed);

        var pause = KeyDown(machine, VirtualKeys.F12, hints, ownInjected: true);
        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), pause);

        var shift = KeyDown(machine, VirtualKeys.LShift, hints, ownInjected: true);
        Assert.Equal(HookDisposition.PassThrough, shift.Disposition);
        Assert.Equal(ModifierKeys.None, machine.Modifiers);

        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.J, hints, ownInjected: true).Disposition);
    }

    [Fact]
    public void ModifierTracking_FeedsModifiersAndResetClearsThem()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx();

        Assert.Equal(ModifierKeys.None, machine.Modifiers);

        Press(machine, VirtualKeys.LShift, ctx);
        Assert.Equal(ModifierKeys.Shift, machine.Modifiers);

        Press(machine, VirtualKeys.RCtrl, ctx);
        Assert.Equal(ModifierKeys.Shift | ModifierKeys.Ctrl, machine.Modifiers);

        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.LShift, ctx).Disposition);
        Assert.Equal(ModifierKeys.Ctrl, machine.Modifiers);

        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.RCtrl, ctx).Disposition);
        Assert.Equal(ModifierKeys.None, machine.Modifiers);

        Press(machine, VirtualKeys.LShift, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);
        Assert.Equal(ModifierKeys.Shift | ModifierKeys.Alt, machine.Modifiers);

        machine.Reset();

        Assert.Equal(ModifierKeys.None, machine.Modifiers);
    }

    [Fact]
    public void Reset_ClearsSuppressedAndPassedKeyState()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints);
        var none = Ctx();

        KeyDown(machine, VirtualKeys.J, hints);
        KeyDown(machine, VkA, none);
        Assert.True(machine.IsSuppressedKeyUp(VirtualKeys.J));

        machine.Reset();

        Assert.False(machine.IsSuppressedKeyUp(VirtualKeys.J));
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.J, none).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkA, none).Disposition);
    }

    [Fact]
    public void Hints_CtrlC_CancelsAndPasses()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints);

        Press(machine, VirtualKeys.LCtrl, hints);
        Assert.Equal(ModifierKeys.Ctrl, machine.Modifiers);

        var decision = KeyDown(machine, VkC, hints);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.True(decision.CancelOverlay);
        Assert.Null(decision.ReplayKeys);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkC, hints).Disposition);
    }

    [Fact]
    public void Hints_ShiftJ_RoutesAsOverlayKeyWithShift()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints, typingGuard: ThrowBool, unconditional: ThrowBool);

        Press(machine, VirtualKeys.LShift, hints);
        var decision = KeyDown(machine, VirtualKeys.J, hints);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(VirtualKeys.J, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Shift, decision.OverlayModifiers);
        Assert.False(decision.CancelOverlay);
    }

    [Fact]
    public void Hints_AltJ_RoutesAsOverlayKeyWithAlt()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints, typingGuard: ThrowBool, unconditional: ThrowBool);

        Press(machine, VirtualKeys.LAlt, hints);
        var decision = KeyDown(machine, VirtualKeys.J, hints);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(VirtualKeys.J, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Alt, decision.OverlayModifiers);
    }

    [Fact]
    public void Hints_RoutedKeyRepeats_SuppressWithoutSecondOverlayKey()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints);

        var initial = KeyDown(machine, VirtualKeys.J, hints);
        Assert.Equal(ShortcutAction.OverlayKey, initial.Action);

        var repeat = KeyDown(machine, VirtualKeys.J, hints, repeat: true);
        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);
        Assert.Equal(0, repeat.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.None, repeat.OverlayModifiers);

        var repeatWithoutFlag = KeyDown(machine, VirtualKeys.J, hints);
        Assert.Equal(HookDisposition.Suppress, repeatWithoutFlag.Disposition);
        Assert.Equal(ShortcutAction.None, repeatWithoutFlag.Action);
    }

    [Fact]
    public void Hints_SuppressedKeyUp_SuppressesOnceThenClears()
    {
        var machine = new ShortcutStateMachine();
        var hints = Ctx(overlay: OverlayMode.Hints);

        KeyDown(machine, VirtualKeys.J, hints);
        Assert.True(machine.IsSuppressedKeyUp(VirtualKeys.J));

        var up = KeyUp(machine, VirtualKeys.J, hints);
        Assert.Equal(HookDisposition.Suppress, up.Disposition);
        Assert.Equal(ShortcutAction.None, up.Action);
        Assert.False(machine.IsSuppressedKeyUp(VirtualKeys.J));

        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.J, hints).Disposition);
    }

    [Fact]
    public void HeldKey_RepeatedWhileOverlayOpens_SuppressesButKeyUpPasses()
    {
        var machine = new ShortcutStateMachine();
        var none = Ctx();
        var hints = Ctx(overlay: OverlayMode.Hints);

        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VkA, none).Disposition);
        Assert.False(machine.IsSuppressedKeyUp(VkA));

        var repeat = KeyDown(machine, VkA, hints, repeat: true);
        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);
        Assert.False(machine.IsSuppressedKeyUp(VkA));

        var keydownWhileHeld = KeyDown(machine, VkA, hints);
        Assert.Equal(HookDisposition.Suppress, keydownWhileHeld.Disposition);
        Assert.Equal(ShortcutAction.None, keydownWhileHeld.Action);

        var up = KeyUp(machine, VkA, hints);
        Assert.Equal(HookDisposition.PassThrough, up.Disposition);
        Assert.False(machine.IsSuppressedKeyUp(VkA));
    }

    [Fact]
    public void Scanning_PlainKey_CancelsAndPasses()
    {
        var machine = new ShortcutStateMachine();
        var scanning = Ctx(overlay: OverlayMode.Scanning);

        var decision = KeyDown(machine, VkA, scanning);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.True(decision.CancelOverlay);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkA, scanning).Disposition);
    }

    [Fact]
    public void Scanning_EscapeAndSemicolon_RouteOverlayKeys()
    {
        var machine = new ShortcutStateMachine();
        var scanning = Ctx(overlay: OverlayMode.Scanning);

        var escape = KeyDown(machine, VirtualKeys.Escape, scanning);
        Assert.Equal(HookDisposition.Suppress, escape.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, escape.Action);
        Assert.Equal(VirtualKeys.Escape, escape.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.None, escape.OverlayModifiers);
        Assert.False(escape.CancelOverlay);

        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.Escape, scanning).Disposition);

        var semicolon = KeyDown(machine, VirtualKeys.SemicolonUs, scanning);
        Assert.Equal(HookDisposition.Suppress, semicolon.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, semicolon.Action);
        Assert.Equal(VirtualKeys.SemicolonUs, semicolon.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.None, semicolon.OverlayModifiers);
    }

    [Fact]
    public void PendingG_StartsPendingAndFlushesBeforeNextKey()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);

        var g = KeyDown(machine, VirtualKeys.G, ctx);
        Assert.Equal(HookDisposition.Suppress, g.Disposition);
        Assert.Equal(ShortcutAction.None, g.Action);
        Assert.True(machine.HasPendingG);

        var x = KeyDown(machine, VkX, ctx);
        Assert.Equal(HookDisposition.Suppress, x.Disposition);
        Assert.Equal(ShortcutAction.None, x.Action);
        Assert.Equal(new[] { VirtualKeys.G, VkX }, x.ReplayKeys);
        Assert.False(machine.HasPendingG);

        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VkX, ctx).Disposition);
        Assert.False(machine.IsSuppressedKeyUp(VkX));
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkX, ctx).Disposition);
    }

    [Fact]
    public void PendingG_SurvivesGKeyUpAndStillReplays()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);

        KeyDown(machine, VirtualKeys.G, ctx);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
        Assert.True(machine.HasPendingG);

        var x = KeyDown(machine, VkX, ctx);
        Assert.Equal(HookDisposition.Suppress, x.Disposition);
        Assert.Equal(new[] { VirtualKeys.G, VkX }, x.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_CtrlC_PassesWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);
        Assert.True(machine.HasPendingG);

        Press(machine, VirtualKeys.LCtrl, ctx);
        Assert.False(machine.HasPendingG);
        var c = KeyDown(machine, VkC, ctx);

        Assert.Null(c.ReplayKeys);
        Assert.Equal(HookDisposition.PassThrough, c.Disposition);
        Assert.Equal(ShortcutAction.None, c.Action);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkC, ctx).Disposition);

        var timeout = machine.ProcessPendingGTimeout(ctx, long.MaxValue);
        Assert.Equal(HookDisposition.PassThrough, timeout.Disposition);
        Assert.Null(timeout.ReplayKeys);
    }

    [Theory]
    [InlineData(VirtualKeys.LCtrl, VkC)]
    [InlineData(VirtualKeys.LCtrl, 0x56)]
    [InlineData(VirtualKeys.LWin, 0x45)]
    [InlineData(VirtualKeys.LAlt, VkM)]
    [InlineData(VirtualKeys.LShift, VkA)]
    public void PendingG_ModifierThenChord_PassesWithoutReplay(int modifier, int key)
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);

        Press(machine, modifier, ctx);
        Assert.False(machine.HasPendingG);
        var decision = KeyDown(machine, key, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, key, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, modifier, ctx).Disposition);

        var timeout = machine.ProcessPendingGTimeout(ctx, long.MaxValue);
        Assert.Equal(HookDisposition.PassThrough, timeout.Disposition);
        Assert.Null(timeout.ReplayKeys);
    }

    [Fact]
    public void PendingG_AltGrChord_PassesWithoutReplayOrSynthesizedRelease()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);

        Press(machine, VirtualKeys.LCtrl, ctx);
        Press(machine, VirtualKeys.RAlt, ctx);
        Assert.Equal(ModifierKeys.AltGr, machine.Modifiers);
        Assert.False(machine.HasPendingG);
        var decision = KeyDown(machine, VkA, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.Equal(ModifierKeys.AltGr, machine.Modifiers);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkA, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.RAlt, ctx).Disposition);
        Assert.Equal(ModifierKeys.Ctrl, machine.Modifiers);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.LCtrl, ctx).Disposition);
        Assert.Equal(ModifierKeys.None, machine.Modifiers);
    }

    [Fact]
    public void PendingG_BareModifierHeldPastTimeout_SendsNothing()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LCtrl, ctx);

        var timeout = machine.ProcessPendingGTimeout(ctx, long.MaxValue);

        Assert.Equal(HookDisposition.PassThrough, timeout.Disposition);
        Assert.Equal(ShortcutAction.None, timeout.Action);
        Assert.Null(timeout.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ModifierReleasedBeforeTimeout_SendsNothing()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.LShift, ctx).Disposition);

        var timeout = machine.ProcessPendingGTimeout(ctx, long.MaxValue);

        Assert.Null(timeout.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_Gg_ReplaysFirstGAndKeepsSecondPending()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false, unconditional: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        KeyUp(machine, VirtualKeys.G, ctx);

        var second = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.Suppress, second.Disposition);
        Assert.Equal(new[] { VirtualKeys.G }, second.ReplayKeys);
        Assert.True(machine.HasPendingG);
        var timeout = machine.ProcessPendingGTimeout(ctx, long.MaxValue);
        Assert.Equal(new[] { VirtualKeys.G }, timeout.ReplayKeys);
    }

    [Fact]
    public void PendingG_FlushWhenTypingGuardPasses_DropsPrefixAndPassesKey()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);

        var ctx = Ctx(typingGuard: static () => true, unconditional: static () => false);
        var x = KeyDown(machine, VkX, ctx);

        Assert.Equal(HookDisposition.PassThrough, x.Disposition);
        Assert.Equal(ShortcutAction.None, x.Action);
        Assert.Null(x.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkX, ctx).Disposition);
    }

    [Fact]
    public void PendingG_FlushDropsWhenForegroundChanged()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);

        var ctx = Ctx(foreground: Fg + 1, typingGuard: ThrowBool);
        var x = KeyDown(machine, VkX, ctx);

        Assert.Equal(HookDisposition.PassThrough, x.Disposition);
        Assert.Equal(ShortcutAction.None, x.Action);
        Assert.Null(x.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkX, ctx).Disposition);
    }

    [Fact]
    public void PendingG_FlushDropsWhenPaused()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);

        var ctx = Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool);
        var x = KeyDown(machine, VkX, ctx);

        Assert.Equal(HookDisposition.PassThrough, x.Disposition);
        Assert.Equal(ShortcutAction.None, x.Action);
        Assert.Null(x.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkX, ctx).Disposition);
    }

    [Fact]
    public void PendingG_Gi_FocusesInputWhenTypingGuardBlocks()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            typingGuard: static () => false,
            unconditional: static () => false);

        KeyDown(machine, VirtualKeys.G, ctx);
        var i = KeyDown(machine, VirtualKeys.I, ctx);

        Assert.Equal(HookDisposition.Suppress, i.Disposition);
        Assert.Equal(ShortcutAction.FocusInput, i.Action);
        Assert.Null(i.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.I, ctx).Disposition);
    }

    [Fact]
    public void PendingG_Gi_WhenTypingGuardPasses_PassesIWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var ctx = Ctx(typingGuard: static () => true);
        var i = KeyDown(machine, VirtualKeys.I, ctx);

        Assert.Equal(HookDisposition.PassThrough, i.Disposition);
        Assert.Equal(ShortcutAction.None, i.Action);
        Assert.Null(i.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.I, ctx).Disposition);
    }

    [Fact]
    public void PendingG_Gi_WhenUnconditionalPassIsTrue_PassesIWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var ctx = Ctx(
            typingGuard: static () => false,
            unconditional: static () => true);
        var i = KeyDown(machine, VirtualKeys.I, ctx);

        Assert.Equal(HookDisposition.PassThrough, i.Disposition);
        Assert.Equal(ShortcutAction.None, i.Action);
        Assert.Null(i.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_Gi_RepeatAfterFocusInput_IsSuppressedWithoutAction()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Assert.Equal(ShortcutAction.FocusInput, KeyDown(machine, VirtualKeys.I, ctx).Action);

        var repeatCtx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        var repeat = KeyDown(machine, VirtualKeys.I, repeatCtx, repeat: true);

        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);
        Assert.Null(repeat.ReplayKeys);
    }

    [Fact]
    public void PendingG_TimeoutBeforeDeadlineReturnsEmptyThenReplaysAtDeadline()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);

        var before = Environment.TickCount64;
        KeyDown(machine, VirtualKeys.G, ctx);
        var after = Environment.TickCount64;

        var early = machine.ProcessPendingGTimeout(ctx, before + PendingGTimeoutMs - 1);
        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), early);
        Assert.True(machine.HasPendingG);

        var late = machine.ProcessPendingGTimeout(ctx, after + PendingGTimeoutMs);
        Assert.Equal(HookDisposition.PassThrough, late.Disposition);
        Assert.Equal(ShortcutAction.None, late.Action);
        Assert.Equal(new[] { VirtualKeys.G }, late.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_TimeoutDropsWhenPaused()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var paused = Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = machine.ProcessPendingGTimeout(paused, long.MaxValue);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_TimeoutDropsWhenForegroundChanged()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var changed = Ctx(foreground: Fg + 1, typingGuard: ThrowBool);
        var decision = machine.ProcessPendingGTimeout(changed, long.MaxValue);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_TimeoutDropsWhenTypingGuardPasses()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var decision = machine.ProcessPendingGTimeout(Ctx(typingGuard: static () => true), long.MaxValue);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_TimeoutDropsWhenFocusOrContextPermissionIsLost()
    {
        var start = Ctx(typingGuard: static () => false);
        var focusDisabled = Ctx(focusEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);
        var safe = Ctx(
            decision: new(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var unconditional = Ctx(typingGuard: static () => false, unconditional: static () => true);

        foreach (var context in new[] { focusDisabled, safe, unconditional })
        {
            var machine = new ShortcutStateMachine();
            KeyDown(machine, VirtualKeys.G, start);
            var decision = machine.ProcessPendingGTimeout(context, long.MaxValue);
            Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
            Assert.Null(decision.ReplayKeys);
            Assert.False(machine.HasPendingG);
        }
    }

    [Fact]
    public void PendingG_TimeoutWithNoPending_ReturnsEmptyWithoutDelegates()
    {
        var machine = new ShortcutStateMachine();

        var decision = machine.ProcessPendingGTimeout(
            Ctx(typingGuard: ThrowBool, unconditional: ThrowBool),
            long.MaxValue);

        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), decision);
    }

    [Fact]
    public void PendingG_ResetClearsPending()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Assert.True(machine.HasPendingG);

        machine.Reset();

        Assert.False(machine.HasPendingG);
        var decision = machine.ProcessPendingGTimeout(ctx, long.MaxValue);
        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), decision);
    }

    [Fact]
    public void PendingG_ClearPendingGKeepsModifiersAndSuppressedKeyUp()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);

        machine.ClearPendingG();

        Assert.False(machine.HasPendingG);
        Assert.Equal(ModifierKeys.Shift, machine.Modifiers);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
        var next = KeyDown(machine, VkX, ctx);
        Assert.Equal(HookDisposition.PassThrough, next.Disposition);
        Assert.Null(next.ReplayKeys);
        Assert.Equal(new ShortcutDecision(HookDisposition.PassThrough), machine.ProcessPendingGTimeout(ctx, long.MaxValue));
    }

    [Fact]
    public void PendingG_PauseHotkeyDropsPendingAndTogglesPause()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);

        Press(machine, VirtualKeys.LCtrl, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);
        var pause = KeyDown(machine, VirtualKeys.F12, ctx);

        Assert.Equal(HookDisposition.Suppress, pause.Disposition);
        Assert.Equal(ShortcutAction.PauseToggle, pause.Action);
        Assert.Null(pause.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_RepeatOfHeldScrollKey_DoesNotReplayLiterally()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);

        Assert.Equal(ShortcutAction.ScrollDown, KeyDown(machine, VirtualKeys.J, ctx).Action);
        Assert.Equal(HookDisposition.Suppress, KeyDown(machine, VirtualKeys.G, ctx).Disposition);
        Assert.True(machine.HasPendingG);

        var repeat = KeyDown(machine, VirtualKeys.J, ctx, repeat: true);

        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, repeat.Action);
        Assert.Null(repeat.ReplayKeys);
        Assert.True(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_RepeatOfKeyPassedBeforeG_ReplaysAndKeyUpPasses()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);

        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VkA, ctx).Disposition);
        Assert.Equal(HookDisposition.Suppress, KeyDown(machine, VirtualKeys.G, ctx).Disposition);
        Assert.True(machine.HasPendingG);

        var repeat = KeyDown(machine, VkA, ctx, repeat: true);

        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);
        Assert.Equal(new[] { VirtualKeys.G, VkA }, repeat.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.False(machine.IsSuppressedKeyUp(VkA));

        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkA, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ModifiedG_PassesWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.G, start).Disposition);
        Assert.True(machine.HasPendingG);
        Press(machine, VirtualKeys.LCtrl, start);
        Assert.False(machine.HasPendingG);

        var ctx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ModifiedGWhileGStillHeld_StaysSuppressedWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        Press(machine, VirtualKeys.LCtrl, start);

        var ctx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ModifiedGWithDifferentForeground_DropsPendingAndPasses()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        KeyUp(machine, VirtualKeys.G, start);
        Press(machine, VirtualKeys.LCtrl, start);

        var ctx = Ctx(foreground: Fg + 1, typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
    }

    [Fact]
    public void Trigger_ShiftF_ShowsHintsOnlyWhenGuardBlocks()
    {
        var blocked = new ShortcutStateMachine();
        var shift = Ctx(typingGuard: static () => false);
        Press(blocked, VirtualKeys.LShift, shift);
        var hints = KeyDown(blocked, VirtualKeys.F, shift);
        Assert.Equal(HookDisposition.Suppress, hints.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, hints.Action);
        Assert.Equal(TriggerKind.ShiftF, hints.TriggerKind);
        Assert.False(hints.CancelOverlay);

        var passed = new ShortcutStateMachine();
        var guardCalls = 0;
        var passCtx = Ctx(typingGuard: () =>
        {
            guardCalls++;
            return true;
        });
        Press(passed, VirtualKeys.LShift, passCtx);
        var pass = KeyDown(passed, VirtualKeys.F, passCtx);
        Assert.Equal(HookDisposition.PassThrough, pass.Disposition);
        Assert.Equal(ShortcutAction.None, pass.Action);
        Assert.Equal(1, guardCalls);
    }

    [Fact]
    public void Trigger_ShiftF_DisabledOrPausedPassesWithoutTypingGuard()
    {
        var disabledMachine = new ShortcutStateMachine();
        var disabledCtx = Ctx(hintsEnabled: false, typingGuard: ThrowBool);
        Press(disabledMachine, VirtualKeys.LShift, disabledCtx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(disabledMachine, VirtualKeys.F, disabledCtx).Disposition);

        var pausedMachine = new ShortcutStateMachine();
        var pausedCtx = Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(pausedMachine, VirtualKeys.LShift, pausedCtx);
        var paused = KeyDown(pausedMachine, VirtualKeys.F, pausedCtx);
        Assert.Equal(HookDisposition.PassThrough, paused.Disposition);
        Assert.Equal(ShortcutAction.None, paused.Action);
    }

    [Fact]
    public void Trigger_AltSemicolon_ShowsHintsWithoutTypingGuard()
    {
        var machine = new ShortcutStateMachine();
        var alt = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LAlt, alt);

        var decision = KeyDown(machine, VirtualKeys.SemicolonUs, alt);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Equal(TriggerKind.AltSemicolon, decision.TriggerKind);
        Assert.False(decision.CancelOverlay);
    }

    [Fact]
    public void Trigger_AltSemicolon_DisabledPassesWithoutTypingGuard()
    {
        var machine = new ShortcutStateMachine();
        var alt = Ctx(altEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LAlt, alt);

        var decision = KeyDown(machine, VirtualKeys.SemicolonUs, alt);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
    }

    [Theory]
    [InlineData(false, OverlayMode.None)]
    [InlineData(true, OverlayMode.None)]
    [InlineData(false, OverlayMode.Hints)]
    [InlineData(true, OverlayMode.Hints)]
    public void PauseF12_TogglesEvenWhenPausedOrOverlayActive(bool paused, OverlayMode overlay)
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(paused: paused, overlay: overlay, typingGuard: ThrowBool, unconditional: ThrowBool);

        Press(machine, VirtualKeys.LCtrl, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);
        var pause = KeyDown(machine, VirtualKeys.F12, ctx);

        Assert.Equal(HookDisposition.Suppress, pause.Disposition);
        Assert.Equal(ShortcutAction.PauseToggle, pause.Action);
        Assert.Null(pause.ReplayKeys);

        var repeat = KeyDown(machine, VirtualKeys.F12, ctx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);

        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.F12, ctx).Disposition);
    }

    [Fact]
    public void Paused_DropsOtherShortcutsWithoutInvokingDelegates()
    {
        var pausedCtx = Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool);

        AssertPausedPasses(VirtualKeys.J, pausedCtx);
        AssertPausedPasses(VirtualKeys.K, pausedCtx);
        AssertPausedPasses(VirtualKeys.G, pausedCtx);
        AssertPausedPasses(VirtualKeys.I, pausedCtx);
        AssertPausedPasses(VkA, pausedCtx);
        AssertPausedPasses(VirtualKeys.F, pausedCtx, VirtualKeys.LShift);
        AssertPausedPasses(VirtualKeys.H, pausedCtx, VirtualKeys.LShift);
        AssertPausedPasses(VirtualKeys.L, pausedCtx, VirtualKeys.LShift);
        AssertPausedPasses(VirtualKeys.J, pausedCtx, VirtualKeys.LAlt);
        AssertPausedPasses(VirtualKeys.K, pausedCtx, VirtualKeys.LAlt);
        AssertPausedPasses(VirtualKeys.SemicolonUs, pausedCtx, VirtualKeys.LAlt);
    }

    private static void AssertPausedPasses(int virtualKey, ShortcutContext context, params int[] modifiers)
    {
        var machine = new ShortcutStateMachine();
        foreach (var modifier in modifiers)
        {
            Press(machine, modifier, context);
        }

        var decision = KeyDown(machine, virtualKey, context);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(decision.CancelOverlay);
        Assert.False(machine.HasPendingG);
    }

    [Theory]
    [InlineData(VirtualKeys.J, false, ShortcutAction.ScrollDown)]
    [InlineData(VirtualKeys.K, false, ShortcutAction.ScrollUp)]
    [InlineData(VirtualKeys.J, true, ShortcutAction.ScrollCenteredDown)]
    [InlineData(VirtualKeys.K, true, ShortcutAction.ScrollCenteredUp)]
    public void HeldScroll_ContextChanged_StopsUntilKeyUp(int virtualKey, bool centered, ShortcutAction action)
    {
        var machine = new ShortcutStateMachine();
        var valid = Ctx(typingGuard: static () => false, unconditional: static () => false);
        if (centered)
        {
            Press(machine, VirtualKeys.LAlt, valid);
        }

        var first = KeyDown(machine, virtualKey, valid);
        Assert.Equal(HookDisposition.Suppress, first.Disposition);
        Assert.Equal(action, first.Action);

        var fullscreen = Ctx(
            decision: new(ContextAction.AutoPaused, ContextReason.Fullscreen, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var blocked = KeyDown(machine, virtualKey, fullscreen, repeat: true);
        Assert.Equal(HookDisposition.Suppress, blocked.Disposition);
        Assert.Equal(ShortcutAction.None, blocked.Action);

        var restored = KeyDown(machine, virtualKey, valid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, restored.Disposition);
        Assert.Equal(ShortcutAction.None, restored.Action);

        Assert.True(machine.IsSuppressedKeyUp(virtualKey));
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, virtualKey, valid).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, virtualKey, valid).Disposition);

        var fresh = KeyDown(machine, virtualKey, valid);
        Assert.Equal(HookDisposition.Suppress, fresh.Disposition);
        Assert.Equal(action, fresh.Action);
    }

    [Fact]
    public void HeldPlainScroll_InvalidStates_StopUntilKeyUp()
    {
        var valid = Ctx(typingGuard: static () => false, unconditional: static () => false);
        var cases = new Func<ShortcutContext>[]
        {
            () => Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false), typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(decision: new(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true), typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(decision: new(ContextAction.PassPlainKeys, ContextReason.PerAppHintsOnly, true), typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(foreground: Fg + 1, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(scrollEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(typingGuard: static () => true, unconditional: ThrowBool),
            () => Ctx(keymap: JRemappedKeymap(), typingGuard: ThrowBool, unconditional: ThrowBool),
        };

        foreach (var makeInvalid in cases)
        {
            AssertHeldScrollStops(VirtualKeys.J, false, ShortcutAction.ScrollDown, valid, makeInvalid());
        }
    }

    [Fact]
    public void HeldCenteredScroll_InvalidStates_StopUntilKeyUp()
    {
        var valid = Ctx(typingGuard: static () => false, unconditional: static () => false);
        var cases = new Func<ShortcutContext>[]
        {
            () => Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false), typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(foreground: Fg + 1, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(centerEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool),
            () => Ctx(unconditional: static () => true, typingGuard: ThrowBool),
            () => Ctx(keymap: JRemappedKeymap(), typingGuard: ThrowBool, unconditional: ThrowBool),
        };

        foreach (var makeInvalid in cases)
        {
            AssertHeldScrollStops(VirtualKeys.J, true, ShortcutAction.ScrollCenteredDown, valid, makeInvalid());
        }
    }

    [Fact]
    public void HeldScroll_ChangedModifiers_StopUntilKeyUp()
    {
        var valid = Ctx(typingGuard: static () => false, unconditional: static () => false);
        var plainMachine = new ShortcutStateMachine();
        Assert.Equal(ShortcutAction.ScrollDown, KeyDown(plainMachine, VirtualKeys.J, valid).Action);
        Press(plainMachine, VirtualKeys.LAlt, valid);
        var blockedPlain = KeyDown(plainMachine, VirtualKeys.J, valid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, blockedPlain.Disposition);
        Assert.Equal(ShortcutAction.None, blockedPlain.Action);
        Assert.Equal(HookDisposition.Suppress, KeyUp(plainMachine, VirtualKeys.J, valid).Disposition);

        var centeredMachine = new ShortcutStateMachine();
        Press(centeredMachine, VirtualKeys.LAlt, valid);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, KeyDown(centeredMachine, VirtualKeys.J, valid).Action);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(centeredMachine, VirtualKeys.LAlt, valid).Disposition);
        var blockedCentered = KeyDown(centeredMachine, VirtualKeys.J, valid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, blockedCentered.Disposition);
        Assert.Equal(ShortcutAction.None, blockedCentered.Action);
        Assert.Equal(HookDisposition.Suppress, KeyUp(centeredMachine, VirtualKeys.J, valid).Disposition);
        Press(centeredMachine, VirtualKeys.LAlt, valid);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, KeyDown(centeredMachine, VirtualKeys.J, valid).Action);
    }

    [Fact]
    public void HeldScroll_ResetAndResyncHeldKey_DoesNotRestartUntilKeyUp()
    {
        var machine = new ShortcutStateMachine();
        var valid = Ctx(typingGuard: static () => false, unconditional: static () => false);
        Assert.Equal(ShortcutAction.ScrollDown, KeyDown(machine, VirtualKeys.J, valid).Action);

        machine.Reset();
        machine.ResyncHeldKey(VirtualKeys.J);

        var repeat = KeyDown(machine, VirtualKeys.J, valid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.None, repeat.Action);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.J, valid).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.J, valid).Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, KeyDown(machine, VirtualKeys.J, valid).Action);
    }

    private static void AssertHeldScrollStops(
        int virtualKey,
        bool centered,
        ShortcutAction action,
        ShortcutContext valid,
        ShortcutContext invalid)
    {
        var machine = new ShortcutStateMachine();
        if (centered)
        {
            Press(machine, VirtualKeys.LAlt, valid);
        }

        Assert.Equal(action, KeyDown(machine, virtualKey, valid).Action);

        var blocked = KeyDown(machine, virtualKey, invalid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, blocked.Disposition);
        Assert.Equal(ShortcutAction.None, blocked.Action);

        var restored = KeyDown(machine, virtualKey, valid, repeat: true);
        Assert.Equal(HookDisposition.Suppress, restored.Disposition);
        Assert.Equal(ShortcutAction.None, restored.Action);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, virtualKey, valid).Disposition);
        Assert.Equal(action, KeyDown(machine, virtualKey, valid).Action);
    }

    private static Keymap JRemappedKeymap()
    {
        var layout = new FakeLayout(
            producesLatinLetters: true,
            new Dictionary<char, (int Vk, bool Shift)>
            {
                ['j'] = (VkA, false),
                ['k'] = (VirtualKeys.K, false),
            },
            new Dictionary<int, char>
            {
                [VkA] = 'j',
                [VirtualKeys.K] = 'k',
            });
        return new Keymap(new AppSettings { UseShiftF = false, UseAltSemicolon = false }, layout);
    }

    [Fact]
    public void Shortcut_JK_RespectTypingGuardAndRepeats()
    {
        var machine = new ShortcutStateMachine();
        var guardCalls = 0;
        var blocked = Ctx(typingGuard: () =>
        {
            guardCalls++;
            return false;
        });

        var j = KeyDown(machine, VirtualKeys.J, blocked);
        Assert.Equal(HookDisposition.Suppress, j.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, j.Action);

        var jRepeat = KeyDown(machine, VirtualKeys.J, blocked, repeat: true);
        Assert.Equal(HookDisposition.Suppress, jRepeat.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, jRepeat.Action);
        Assert.Equal(2, guardCalls);

        var k = KeyDown(machine, VirtualKeys.K, blocked);
        Assert.Equal(ShortcutAction.ScrollUp, k.Action);
        var kRepeat = KeyDown(machine, VirtualKeys.K, blocked, repeat: true);
        Assert.Equal(ShortcutAction.ScrollUp, kRepeat.Action);
        Assert.Equal(4, guardCalls);

        var passed = new ShortcutStateMachine();
        var passCalls = 0;
        var allowed = Ctx(typingGuard: () =>
        {
            passCalls++;
            return true;
        });
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.J, allowed).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.J, allowed, repeat: true).Disposition);
        Assert.Equal(1, passCalls);
    }

    [Fact]
    public void Shortcut_HL_RespectTypingGuardAndRepeats()
    {
        var machine = new ShortcutStateMachine();
        var guardCalls = 0;
        var ctx = Ctx(typingGuard: () =>
        {
            guardCalls++;
            return false;
        });
        Press(machine, VirtualKeys.LShift, ctx);

        var h = KeyDown(machine, VirtualKeys.H, ctx);
        Assert.Equal(HookDisposition.Suppress, h.Disposition);
        Assert.Equal(ShortcutAction.GoBack, h.Action);

        var hRepeat = KeyDown(machine, VirtualKeys.H, ctx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, hRepeat.Disposition);
        Assert.Equal(ShortcutAction.None, hRepeat.Action);
        Assert.Equal(1, guardCalls);

        var l = KeyDown(machine, VirtualKeys.L, ctx);
        Assert.Equal(ShortcutAction.GoForward, l.Action);
        var lRepeat = KeyDown(machine, VirtualKeys.L, ctx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, lRepeat.Disposition);
        Assert.Equal(ShortcutAction.None, lRepeat.Action);
        Assert.Equal(2, guardCalls);

        var passed = new ShortcutStateMachine();
        var passCtx = Ctx(typingGuard: static () => true);
        Press(passed, VirtualKeys.LShift, passCtx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.H, passCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.H, passCtx, repeat: true).Disposition);
    }

    [Fact]
    public void Shortcut_AltJK_RespectUnconditionalPassAndRepeats()
    {
        var machine = new ShortcutStateMachine();
        var passCalls = 0;
        var blocked = Ctx(
            typingGuard: ThrowBool,
            unconditional: () =>
            {
                passCalls++;
                return false;
            });
        Press(machine, VirtualKeys.LAlt, blocked);

        var j = KeyDown(machine, VirtualKeys.J, blocked);
        Assert.Equal(HookDisposition.Suppress, j.Disposition);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, j.Action);

        var jRepeat = KeyDown(machine, VirtualKeys.J, blocked, repeat: true);
        Assert.Equal(HookDisposition.Suppress, jRepeat.Disposition);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, jRepeat.Action);
        Assert.Equal(2, passCalls);

        var k = KeyDown(machine, VirtualKeys.K, blocked);
        Assert.Equal(ShortcutAction.ScrollCenteredUp, k.Action);
        var kRepeat = KeyDown(machine, VirtualKeys.K, blocked, repeat: true);
        Assert.Equal(ShortcutAction.ScrollCenteredUp, kRepeat.Action);
        Assert.Equal(4, passCalls);

        var passed = new ShortcutStateMachine();
        var passCtx = Ctx(
            typingGuard: ThrowBool,
            unconditional: static () => true);
        Press(passed, VirtualKeys.LAlt, passCtx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.J, passCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(passed, VirtualKeys.J, passCtx, repeat: true).Disposition);
    }

    [Fact]
    public void Shortcut_ShiftF_AltSemicolon_G_RepeatsSuppressWithoutAction()
    {
        var shiftMachine = new ShortcutStateMachine();
        var guardCalls = 0;
        var shiftCtx = Ctx(typingGuard: () =>
        {
            guardCalls++;
            return false;
        });
        Press(shiftMachine, VirtualKeys.LShift, shiftCtx);
        Assert.Equal(ShortcutAction.ShowHints, KeyDown(shiftMachine, VirtualKeys.F, shiftCtx).Action);
        var shiftRepeat = KeyDown(shiftMachine, VirtualKeys.F, shiftCtx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, shiftRepeat.Disposition);
        Assert.Equal(ShortcutAction.None, shiftRepeat.Action);
        Assert.Equal(1, guardCalls);

        var altMachine = new ShortcutStateMachine();
        var altCtx = Ctx();
        Press(altMachine, VirtualKeys.LAlt, altCtx);
        Assert.Equal(ShortcutAction.ShowHints, KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx).Action);
        var altRepeat = KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, altRepeat.Disposition);
        Assert.Equal(ShortcutAction.None, altRepeat.Action);

        var gMachine = new ShortcutStateMachine();
        var gCtx = Ctx(typingGuard: static () => false);
        Assert.Equal(HookDisposition.Suppress, KeyDown(gMachine, VirtualKeys.G, gCtx).Disposition);
        var gRepeat = KeyDown(gMachine, VirtualKeys.G, gCtx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, gRepeat.Disposition);
        Assert.Equal(ShortcutAction.None, gRepeat.Action);
        Assert.True(gMachine.HasPendingG);
    }

    [Fact]
    public void TypingGuard_NotInvokedForUnguardedKeysPauseOrOverlay()
    {
        var throwCtx = Ctx(typingGuard: ThrowBool, unconditional: static () => false);
        var hints = Ctx(overlay: OverlayMode.Hints, typingGuard: ThrowBool, unconditional: static () => false);
        var scanning = Ctx(overlay: OverlayMode.Scanning, typingGuard: ThrowBool, unconditional: static () => false);

        var plainMachine = new ShortcutStateMachine();
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VkA, throwCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VirtualKeys.I, throwCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VirtualKeys.SemicolonUs, throwCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VirtualKeys.F12, throwCtx).Disposition);

        var altMachine = new ShortcutStateMachine();
        Press(altMachine, VirtualKeys.LAlt, throwCtx);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, KeyDown(altMachine, VirtualKeys.J, throwCtx).Action);
        Assert.Equal(ShortcutAction.ShowHints, KeyDown(altMachine, VirtualKeys.SemicolonUs, throwCtx).Action);

        var pauseMachine = new ShortcutStateMachine();
        Press(pauseMachine, VirtualKeys.LCtrl, throwCtx);
        Press(pauseMachine, VirtualKeys.LAlt, throwCtx);
        Assert.Equal(ShortcutAction.PauseToggle, KeyDown(pauseMachine, VirtualKeys.F12, throwCtx).Action);

        var hintMachine = new ShortcutStateMachine();
        Press(hintMachine, VirtualKeys.LShift, hints);
        Assert.Equal(ShortcutAction.OverlayKey, KeyDown(hintMachine, VirtualKeys.J, hints).Action);
        Press(hintMachine, VirtualKeys.LCtrl, hints);
        var ctrlC = KeyDown(hintMachine, VkC, hints);
        Assert.Equal(HookDisposition.PassThrough, ctrlC.Disposition);
        Assert.True(ctrlC.CancelOverlay);

        var scanMachine = new ShortcutStateMachine();
        var scanA = KeyDown(scanMachine, VkA, scanning);
        Assert.Equal(HookDisposition.PassThrough, scanA.Disposition);
        Assert.True(scanA.CancelOverlay);
    }

    [Fact]
    public void UnconditionalPass_NotInvokedForTypingGuardedKeysWhenPaused()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);

        var pausedCtx = Ctx(paused: true, typingGuard: ThrowBool, unconditional: ThrowBool);
        var i = KeyDown(machine, VirtualKeys.I, pausedCtx);

        Assert.Equal(HookDisposition.PassThrough, i.Disposition);
        Assert.Equal(ShortcutAction.None, i.Action);
        Assert.Null(i.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ThenShiftF_ShowsHintsWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var blocked = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, blocked);
        Assert.True(machine.HasPendingG);
        Press(machine, VirtualKeys.LShift, blocked);

        var decision = KeyDown(machine, VirtualKeys.F, blocked);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.F, blocked).Disposition);
    }

    [Fact]
    public void PendingG_ThenShiftF_WhenDisabled_PassesWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(hintsEnabled: false, typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);
        Assert.False(machine.HasPendingG);

        var decision = KeyDown(machine, VirtualKeys.F, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.F, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ThenAltSemicolon_ShowsHintsWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        var altCtx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LAlt, altCtx);

        var decision = KeyDown(machine, VirtualKeys.SemicolonUs, altCtx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.SemicolonUs, altCtx).Disposition);
    }

    [Fact]
    public void PendingG_ThenAltSemicolon_WhenDisabled_PassesWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(altEnabled: false, typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);
        Assert.False(machine.HasPendingG);

        var decision = KeyDown(machine, VirtualKeys.SemicolonUs, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.SemicolonUs, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ThenJ_ScrollsWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);

        var decision = KeyDown(machine, VirtualKeys.J, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.J, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ThenShiftH_GoesBackWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VirtualKeys.H, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.GoBack, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ThenAltJ_CenteredScrollWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        var altCtx = Ctx(typingGuard: ThrowBool, unconditional: static () => false);
        Press(machine, VirtualKeys.LAlt, altCtx);

        var decision = KeyDown(machine, VirtualKeys.J, altCtx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ThenShiftA_PassesWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);
        Assert.False(machine.HasPendingG);

        var decision = KeyDown(machine, VkA, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkA, ctx).Disposition);
    }

    [Fact]
    public void CustomTrigger_Unguarded_ShowsHintsEvenWhenBuiltInTogglesDisabled()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Shift+F", Guarded = false });
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VirtualKeys.F, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Equal(TriggerKind.Custom, decision.TriggerKind);
        Assert.Null(decision.ReplayKeys);
        Assert.False(decision.CancelOverlay);
    }

    [Fact]
    public void CustomTrigger_Unguarded_IgnoresTypingGuard()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Ctrl+J", Guarded = false });
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LCtrl, ctx);

        var decision = KeyDown(machine, VirtualKeys.J, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Equal(TriggerKind.Custom, decision.TriggerKind);
        Assert.Null(decision.ReplayKeys);
    }

    [Fact]
    public void CustomTrigger_Guarded_RespectsTypingGuard()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Ctrl+J", Guarded = true });

        var blocked = new ShortcutStateMachine();
        var guardCalls = 0;
        var blockedCtx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            typingGuard: () =>
            {
                guardCalls++;
                return false;
            });
        Press(blocked, VirtualKeys.LCtrl, blockedCtx);
        var hints = KeyDown(blocked, VirtualKeys.J, blockedCtx);
        Assert.Equal(HookDisposition.Suppress, hints.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, hints.Action);
        Assert.Equal(1, guardCalls);

        var passed = new ShortcutStateMachine();
        var passCalls = 0;
        var passedCtx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            typingGuard: () =>
            {
                passCalls++;
                return true;
            });
        Press(passed, VirtualKeys.LCtrl, passedCtx);
        var pass = KeyDown(passed, VirtualKeys.J, passedCtx);
        Assert.Equal(HookDisposition.PassThrough, pass.Disposition);
        Assert.Equal(ShortcutAction.None, pass.Action);
        Assert.Equal(1, passCalls);
    }

    [Fact]
    public void GermanKeymap_AltSemicolonTriggerRequiresShift()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(keymap: GermanKeymap, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LAlt, ctx);
        Press(machine, VirtualKeys.LShift, ctx);

        var routed = KeyDown(machine, VkGermanSemicolon, ctx);
        Assert.Equal(HookDisposition.Suppress, routed.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, routed.Action);

        var withoutShift = new ShortcutStateMachine();
        var plain = Ctx(keymap: GermanKeymap, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(withoutShift, VirtualKeys.LAlt, plain);

        var passed = KeyDown(withoutShift, VkGermanSemicolon, plain);
        Assert.Equal(HookDisposition.PassThrough, passed.Disposition);
        Assert.Equal(ShortcutAction.None, passed.Action);
    }

    [Fact]
    public void RussianFallbackKeymap_TriggersAndGlobalKeysUseUsPhysicalPositions()
    {
        var triggerCtx = Ctx(keymap: RussianFallbackKeymap, typingGuard: static () => false);
        var triggerMachine = new ShortcutStateMachine();
        Press(triggerMachine, VirtualKeys.LShift, triggerCtx);
        var hints = KeyDown(triggerMachine, VirtualKeys.F, triggerCtx);
        Assert.Equal(HookDisposition.Suppress, hints.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, hints.Action);

        var scrollCtx = Ctx(keymap: RussianFallbackKeymap, typingGuard: static () => false);
        var scrollMachine = new ShortcutStateMachine();
        var scroll = KeyDown(scrollMachine, VirtualKeys.J, scrollCtx);
        Assert.Equal(HookDisposition.Suppress, scroll.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, scroll.Action);

        var focusCtx = Ctx(keymap: RussianFallbackKeymap, typingGuard: static () => false);
        var focusMachine = new ShortcutStateMachine();
        KeyDown(focusMachine, VirtualKeys.G, focusCtx);
        Assert.True(focusMachine.HasPendingG);
        var focus = KeyDown(focusMachine, VirtualKeys.I, focusCtx);
        Assert.Equal(HookDisposition.Suppress, focus.Disposition);
        Assert.Equal(ShortcutAction.FocusInput, focus.Action);
    }

    [Fact]
    public void Skip_GuardedTrigger_PassesBothEdges()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LShift, ctx);

        var down = KeyDown(machine, VirtualKeys.F, ctx);

        Assert.Equal(HookDisposition.PassThrough, down.Disposition);
        Assert.Equal(ShortcutAction.None, down.Action);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.F, ctx).Disposition);
    }

    [Fact]
    public void Skip_GuardedTrigger_RepeatsPassAndKeyUpPasses()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LShift, ctx);

        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VirtualKeys.F, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VirtualKeys.F, ctx, repeat: true).Disposition);
        Assert.False(machine.IsSuppressedKeyUp(VirtualKeys.F));
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.F, ctx).Disposition);
    }

    [Fact]
    public void Skip_GuardedCustomTrigger_PassesBothEdges()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Ctrl+J", Guarded = true });
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            decision: new(ContextAction.AutoPaused, ContextReason.PerAppSkip, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LCtrl, ctx);

        var down = KeyDown(machine, VirtualKeys.J, ctx);

        Assert.Equal(HookDisposition.PassThrough, down.Disposition);
        Assert.Equal(ShortcutAction.None, down.Action);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VirtualKeys.J, ctx, repeat: true).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.J, ctx).Disposition);
    }

    [Fact]
    public void Skip_UnguardedTriggers_SuppressWithBlockedReasonAndPausePasses()
    {
        var skipDecision = new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false);

        var altMachine = new ShortcutStateMachine();
        var altCtx = Ctx(
            decision: skipDecision,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(altMachine, VirtualKeys.LAlt, altCtx);
        var alt = KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx);
        Assert.Equal(HookDisposition.Suppress, alt.Disposition);
        Assert.Equal(ShortcutAction.ContextBlocked, alt.Action);
        Assert.Equal(ContextReason.PerAppSkip, alt.BlockedReason);
        Assert.Null(alt.ReplayKeys);
        Assert.False(alt.CancelOverlay);
        Assert.Equal(HookDisposition.Suppress, KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx, repeat: true).Disposition);
        Assert.Equal(HookDisposition.Suppress, KeyUp(altMachine, VirtualKeys.SemicolonUs, altCtx).Disposition);

        var pausedCtx = Ctx(
            paused: true,
            decision: skipDecision,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var resumedMachine = new ShortcutStateMachine();
        Press(resumedMachine, VirtualKeys.LAlt, pausedCtx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(resumedMachine, VirtualKeys.SemicolonUs, pausedCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(resumedMachine, VirtualKeys.SemicolonUs, pausedCtx).Disposition);
        var resumed = KeyDown(resumedMachine, VirtualKeys.SemicolonUs, altCtx);
        Assert.Equal(HookDisposition.Suppress, resumed.Disposition);
        Assert.Equal(ShortcutAction.ContextBlocked, resumed.Action);

        var keymap = CustomKeymap(new TriggerBinding { Chord = "Ctrl+J", Guarded = false });
        var customMachine = new ShortcutStateMachine();
        var customCtx = Ctx(
            keymap: keymap,
            hintsEnabled: false,
            altEnabled: false,
            decision: skipDecision,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(customMachine, VirtualKeys.LCtrl, customCtx);
        var custom = KeyDown(customMachine, VirtualKeys.J, customCtx);
        Assert.Equal(HookDisposition.Suppress, custom.Disposition);
        Assert.Equal(ShortcutAction.ContextBlocked, custom.Action);
        Assert.Equal(ContextReason.PerAppSkip, custom.BlockedReason);
        Assert.Equal(HookDisposition.Suppress, KeyUp(customMachine, VirtualKeys.J, customCtx).Disposition);
    }

    [Theory]
    [InlineData(ContextReason.Elevated)]
    [InlineData(ContextReason.Fullscreen)]
    [InlineData(ContextReason.ScreenReader)]
    public void Trigger_AutoPausedHardContext_PassesThroughWithBlockedReason(ContextReason reason)
    {
        var shiftMachine = new ShortcutStateMachine();
        var shiftCtx = Ctx(
            decision: new(ContextAction.AutoPaused, reason, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(shiftMachine, VirtualKeys.LShift, shiftCtx);

        var shiftDecision = KeyDown(shiftMachine, VirtualKeys.F, shiftCtx);

        Assert.Equal(HookDisposition.PassThrough, shiftDecision.Disposition);
        Assert.Equal(ShortcutAction.ContextBlocked, shiftDecision.Action);
        Assert.Equal(reason, shiftDecision.BlockedReason);
        Assert.Null(shiftDecision.ReplayKeys);
        Assert.False(shiftDecision.CancelOverlay);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(shiftMachine, VirtualKeys.F, shiftCtx).Disposition);

        var altMachine = new ShortcutStateMachine();
        var altCtx = Ctx(
            decision: new(ContextAction.AutoPaused, reason, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(altMachine, VirtualKeys.LAlt, altCtx);

        var altDecision = KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx);

        Assert.Equal(HookDisposition.PassThrough, altDecision.Disposition);
        Assert.Equal(ShortcutAction.ContextBlocked, altDecision.Action);
        Assert.Equal(reason, altDecision.BlockedReason);
    }

    [Fact]
    public void Trigger_AutoPausedGlobalPauseReason_PassesThroughWithoutBlockedAction()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            decision: new(ContextAction.AutoPaused, ContextReason.GlobalPause, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VirtualKeys.F, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(ContextReason.None, decision.BlockedReason);
    }

    [Fact]
    public void UnknownContext_ExplicitTrigger_PassesWithoutOpening()
    {
        var decision = new ContextDecision(ContextAction.PassPlainKeys, ContextReason.None, false);
        var shiftMachine = new ShortcutStateMachine();
        var shiftCtx = Ctx(decision: decision, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(shiftMachine, VirtualKeys.LShift, shiftCtx);

        var shift = KeyDown(shiftMachine, VirtualKeys.F, shiftCtx);
        Assert.Equal(HookDisposition.PassThrough, shift.Disposition);
        Assert.Equal(ShortcutAction.None, shift.Action);
        Assert.Equal(ContextReason.None, shift.BlockedReason);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(shiftMachine, VirtualKeys.F, shiftCtx).Disposition);

        var altMachine = new ShortcutStateMachine();
        var altCtx = Ctx(decision: decision, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(altMachine, VirtualKeys.LAlt, altCtx);
        var alt = KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx);
        Assert.Equal(HookDisposition.PassThrough, alt.Disposition);
        Assert.Equal(ShortcutAction.None, alt.Action);
        Assert.Equal(ContextReason.None, alt.BlockedReason);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(altMachine, VirtualKeys.SemicolonUs, altCtx).Disposition);

        var resolvedCtx = Ctx(decision: new(ContextAction.AllowAll, ContextReason.None, true), typingGuard: static () => false);
        Press(shiftMachine, VirtualKeys.LShift, resolvedCtx);
        var resolved = KeyDown(shiftMachine, VirtualKeys.F, resolvedCtx);
        Assert.Equal(HookDisposition.Suppress, resolved.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, resolved.Action);
    }

    [Fact]
    public void UnknownContext_PauseHotkeyStillWorks()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(
            decision: new(ContextAction.PassPlainKeys, ContextReason.None, false),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        Press(machine, VirtualKeys.LCtrl, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);

        var pause = KeyDown(machine, VirtualKeys.F12, ctx);

        Assert.Equal(HookDisposition.Suppress, pause.Disposition);
        Assert.Equal(ShortcutAction.PauseToggle, pause.Action);
    }

    [Fact]
    public void PassPlainKeys_AllowsTriggersButPassesGlobalKeys()
    {
        var decision = new ContextDecision(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true);

        var triggerMachine = new ShortcutStateMachine();
        var guardCtx = Ctx(decision: decision, typingGuard: static () => false);
        Press(triggerMachine, VirtualKeys.LShift, guardCtx);
        var hints = KeyDown(triggerMachine, VirtualKeys.F, guardCtx);
        Assert.Equal(HookDisposition.Suppress, hints.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, hints.Action);

        var altMachine = new ShortcutStateMachine();
        var altCtx = Ctx(decision: decision, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(altMachine, VirtualKeys.LAlt, altCtx);
        var altHints = KeyDown(altMachine, VirtualKeys.SemicolonUs, altCtx);
        Assert.Equal(HookDisposition.Suppress, altHints.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, altHints.Action);

        AssertGlobalsPassThrough(decision);
    }

    [Fact]
    public void AutoPausedContext_PassesAllGlobalKeysThrough()
    {
        AssertGlobalsPassThrough(new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false));
        AssertGlobalsPassThrough(new ContextDecision(ContextAction.AutoPaused, ContextReason.Elevated, false));
        AssertGlobalsPassThrough(new ContextDecision(ContextAction.AutoPaused, ContextReason.GlobalPause, false));
    }

    [Fact]
    public void AllowAllDecision_OverridesSoftContext_AllowsGlobalActions()
    {
        var decision = new ContextDecision(ContextAction.AllowAll, ContextReason.Terminal, true);
        var ctx = Ctx(decision: decision, typingGuard: static () => false);
        var machine = new ShortcutStateMachine();

        var j = KeyDown(machine, VirtualKeys.J, ctx);
        Assert.Equal(HookDisposition.Suppress, j.Disposition);
        Assert.Equal(ShortcutAction.ScrollDown, j.Action);

        var focusMachine = new ShortcutStateMachine();
        KeyDown(focusMachine, VirtualKeys.G, ctx);
        Assert.True(focusMachine.HasPendingG);
    }

    [Fact]
    public void ScrollKeysToggleDisabled_PassesPlainScrollButKeepsCenteredScroll()
    {
        var ctx = Ctx(scrollEnabled: false, typingGuard: ThrowBool, unconditional: static () => false);
        var plainMachine = new ShortcutStateMachine();
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VirtualKeys.J, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(plainMachine, VirtualKeys.K, ctx).Disposition);

        var centerCtx = Ctx(scrollEnabled: false, typingGuard: ThrowBool, unconditional: static () => false);
        var centerMachine = new ShortcutStateMachine();
        Press(centerMachine, VirtualKeys.LAlt, centerCtx);
        var centered = KeyDown(centerMachine, VirtualKeys.J, centerCtx);
        Assert.Equal(HookDisposition.Suppress, centered.Disposition);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, centered.Action);
        var repeat = KeyDown(centerMachine, VirtualKeys.J, centerCtx, repeat: true);
        Assert.Equal(HookDisposition.Suppress, repeat.Disposition);
        Assert.Equal(ShortcutAction.ScrollCenteredDown, repeat.Action);
    }

    [Fact]
    public void CenterScrollToggleDisabled_PassesAltJKWithoutUnconditionalPass()
    {
        var ctx = Ctx(centerEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);

        var jMachine = new ShortcutStateMachine();
        Press(jMachine, VirtualKeys.LAlt, ctx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(jMachine, VirtualKeys.J, ctx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(jMachine, VirtualKeys.J, ctx, repeat: true).Disposition);

        var kMachine = new ShortcutStateMachine();
        Press(kMachine, VirtualKeys.LAlt, ctx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(kMachine, VirtualKeys.K, ctx).Disposition);
    }

    [Fact]
    public void NavigationKeysToggleDisabled_PassesShiftHL()
    {
        var ctx = Ctx(navEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);

        var hMachine = new ShortcutStateMachine();
        Press(hMachine, VirtualKeys.LShift, ctx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(hMachine, VirtualKeys.H, ctx).Disposition);

        var lMachine = new ShortcutStateMachine();
        Press(lMachine, VirtualKeys.LShift, ctx);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(lMachine, VirtualKeys.L, ctx).Disposition);
    }

    [Fact]
    public void FocusInputToggleDisabled_PassesGAndIWithoutStartingPendingG()
    {
        var ctx = Ctx(focusEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();

        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VirtualKeys.G, ctx).Disposition);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyDown(machine, VirtualKeys.I, ctx).Disposition);
    }

    [Fact]
    public void PendingG_WhenFocusInputDisabled_PassesKeyWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));
        Assert.True(machine.HasPendingG);

        var disabled = Ctx(focusEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.I, disabled);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.I, disabled).Disposition);
    }

    [Fact]
    public void PendingG_WhenFocusInputDisabled_DuplicateGPassesWithoutReplay()
    {
        var start = Ctx(typingGuard: static () => false);
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, start);
        KeyUp(machine, VirtualKeys.G, start);
        Assert.True(machine.HasPendingG);

        var disabled = Ctx(focusEnabled: false, typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, disabled);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, disabled).Disposition);
    }

    [Fact]
    public void Paused_WithBlockedContext_PassesTriggersAndGlobalsWithoutBlockedAction()
    {
        var decision = new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false);
        var ctx = Ctx(
            paused: true,
            decision: decision,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);

        var triggerMachine = new ShortcutStateMachine();
        Press(triggerMachine, VirtualKeys.LShift, ctx);
        var trigger = KeyDown(triggerMachine, VirtualKeys.F, ctx);
        Assert.Equal(HookDisposition.PassThrough, trigger.Disposition);
        Assert.Equal(ShortcutAction.None, trigger.Action);
        Assert.Equal(ContextReason.None, trigger.BlockedReason);

        AssertPausedPasses(VirtualKeys.J, ctx);
        AssertPausedPasses(VirtualKeys.J, ctx, VirtualKeys.LAlt);
        AssertPausedPasses(VirtualKeys.H, ctx, VirtualKeys.LShift);
        AssertPausedPasses(VirtualKeys.G, ctx);
        AssertPausedPasses(VirtualKeys.I, ctx);
    }

    [Fact]
    public void PendingG_WhenContextStopsAllowing_PassesKeyWithoutReplay()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));
        Assert.True(machine.HasPendingG);

        var safe = Ctx(
            decision: new(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true),
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.I, safe);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.I, safe).Disposition);
    }

    [Fact]
    public void PendingG_ThenCustomTrigger_ShowsHintsWithoutReplay()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Ctrl+J", Guarded = false });
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(keymap: keymap, typingGuard: static () => false));
        Assert.True(machine.HasPendingG);

        var triggerCtx = Ctx(keymap: keymap, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LCtrl, triggerCtx);
        var decision = KeyDown(machine, VirtualKeys.J, triggerCtx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ThenCustomModifierTriggerOnFocusKey_FiresTrigger()
    {
        var keymap = CustomKeymap(new TriggerBinding { Chord = "Alt+G", Guarded = false });
        var machine = new ShortcutStateMachine();
        var startCtx = Ctx(keymap: keymap, typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, startCtx);
        KeyUp(machine, VirtualKeys.G, startCtx);
        Assert.True(machine.HasPendingG);

        var triggerCtx = Ctx(keymap: keymap, typingGuard: ThrowBool, unconditional: ThrowBool);
        Press(machine, VirtualKeys.LAlt, triggerCtx);
        var decision = KeyDown(machine, VirtualKeys.G, triggerCtx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.ShowHints, decision.Action);
        Assert.Null(decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PendingG_ThenScrollKey_WhenToggleDisabled_ReplaysAsPlainText()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));
        Assert.True(machine.HasPendingG);

        var disabled = Ctx(scrollEnabled: false, typingGuard: static () => false, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.J, disabled);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G, VirtualKeys.J }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void RemappedFocusStartKey_PendingGFlushesOrderedReplayFromCache()
    {
        const int remappedG = 0x55;
        var keymap = RemappedFocusKeymap();
        var startCtx = Ctx(keymap: keymap, typingGuard: static () => false);
        var machine = new ShortcutStateMachine();
        var g = KeyDown(machine, remappedG, startCtx);
        Assert.Equal(HookDisposition.Suppress, g.Disposition);
        Assert.True(machine.HasPendingG);

        var flushCtx = Ctx(keymap: keymap, typingGuard: static () => false);
        var flush = KeyDown(machine, VkX, flushCtx);

        Assert.Equal(HookDisposition.Suppress, flush.Disposition);
        Assert.Equal(ShortcutAction.None, flush.Action);
        Assert.Equal(new[] { remappedG, VkX }, flush.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.True(machine.IsSuppressedKeyUp(remappedG));
        Assert.True(machine.IsSuppressedKeyUp(VkX));
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VkX, flushCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VkX, flushCtx).Disposition);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, remappedG, flushCtx).Disposition);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, remappedG, flushCtx).Disposition);

        var secondMachine = new ShortcutStateMachine();
        KeyDown(secondMachine, remappedG, startCtx);
        var secondFlush = KeyDown(secondMachine, VkX, flushCtx);
        Assert.Same(flush, secondFlush);
        Assert.Same(flush.ReplayKeys, secondFlush.ReplayKeys);
    }

    [Fact]
    public void RemappedFocusStartKey_KeymapConstructionPrecomputesReplayTable()
    {
        const int remappedG = 0x55;
        _ = RemappedFocusKeymap();

        var field = typeof(ShortcutStateMachine).GetField(
            "ReplayTwoSuppressByStart",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(field);
        var tables = (ShortcutDecision[]?[]?)field!.GetValue(null);
        Assert.NotNull(tables);
        Assert.NotNull(tables![remappedG]);
    }

    [Fact]
    public void RemappedFocusStartKey_Gi_UsesKeymapFocusEndAndPassesWhenGuardChanges()
    {
        const int remappedG = 0x55;
        var keymap = RemappedFocusKeymap();
        var focusCtx = Ctx(keymap: keymap, typingGuard: static () => false, unconditional: static () => false);

        var focusMachine = new ShortcutStateMachine();
        KeyDown(focusMachine, remappedG, focusCtx);
        Assert.True(focusMachine.HasPendingG);
        var focus = KeyDown(focusMachine, VirtualKeys.I, focusCtx);
        Assert.Equal(HookDisposition.Suppress, focus.Disposition);
        Assert.Equal(ShortcutAction.FocusInput, focus.Action);
        Assert.Null(focus.ReplayKeys);
        Assert.False(focusMachine.HasPendingG);

        var replayMachine = new ShortcutStateMachine();
        KeyDown(replayMachine, remappedG, focusCtx);
        var passGuard = Ctx(keymap: keymap, typingGuard: static () => true, unconditional: static () => false);
        var replay = KeyDown(replayMachine, VirtualKeys.I, passGuard);
        Assert.Equal(HookDisposition.PassThrough, replay.Disposition);
        Assert.Equal(ShortcutAction.None, replay.Action);
        Assert.Null(replay.ReplayKeys);
        Assert.False(replayMachine.HasPendingG);
    }

    [Fact]
    public void RemappedFocusStartKey_TimeoutReplaysRemappedKey()
    {
        const int remappedG = 0x55;
        var keymap = RemappedFocusKeymap();
        var ctx = Ctx(keymap: keymap, typingGuard: static () => false, unconditional: static () => false);
        var machine = new ShortcutStateMachine();
        Assert.Equal(HookDisposition.Suppress, KeyDown(machine, remappedG, ctx).Disposition);
        Assert.True(machine.HasPendingG);

        var decision = machine.ProcessPendingGTimeout(ctx, long.MaxValue);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(new[] { remappedG }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }

    [Fact]
    public void PauseHotkey_WorksWhenContextBlockedOrProfileSafe()
    {
        foreach (var decision in new[]
        {
            new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false),
            new ContextDecision(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true),
        })
        {
            var machine = new ShortcutStateMachine();
            var ctx = Ctx(decision: decision, typingGuard: ThrowBool, unconditional: ThrowBool);
            Press(machine, VirtualKeys.LCtrl, ctx);
            Press(machine, VirtualKeys.LAlt, ctx);

            var pause = KeyDown(machine, VirtualKeys.F12, ctx);

            Assert.Equal(HookDisposition.Suppress, pause.Disposition);
            Assert.Equal(ShortcutAction.PauseToggle, pause.Action);
            Assert.Null(pause.ReplayKeys);
        }
    }

    [Fact]
    public void OverlayScanning_WithGermanKeymap_RoutesGridKeyOnlyWithShift()
    {
        var ctx = Ctx(
            overlay: OverlayMode.Scanning,
            keymap: GermanKeymap,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();
        Press(machine, VirtualKeys.LShift, ctx);

        var routed = KeyDown(machine, VkGermanSemicolon, ctx);
        Assert.Equal(HookDisposition.Suppress, routed.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, routed.Action);
        Assert.Equal(VkGermanSemicolon, routed.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Shift, routed.OverlayModifiers);
        Assert.False(routed.CancelOverlay);

        var plainCtx = Ctx(
            overlay: OverlayMode.Scanning,
            keymap: GermanKeymap,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var plainMachine = new ShortcutStateMachine();
        var cancelled = KeyDown(plainMachine, VkGermanSemicolon, plainCtx);
        Assert.Equal(HookDisposition.PassThrough, cancelled.Disposition);
        Assert.True(cancelled.CancelOverlay);
        Assert.Equal(ShortcutAction.None, cancelled.Action);
    }

    [Fact]
    public void OverlayHints_WithRussianKeymap_RoutesFallbackLabelKey()
    {
        var ctx = Ctx(
            overlay: OverlayMode.Hints,
            keymap: RussianFallbackKeymap,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VirtualKeys.H, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(VirtualKeys.H, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Shift, decision.OverlayModifiers);
    }

    [Fact]
    public void Overlay_ExtraModifiersOnGridKey_CancelAndPassThrough()
    {
        var usCtx = Ctx(
            overlay: OverlayMode.Hints,
            keymap: Keymap.UsDefault,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var usMachine = new ShortcutStateMachine();
        Press(usMachine, VirtualKeys.LShift, usCtx);

        var usDecision = KeyDown(usMachine, VirtualKeys.SemicolonUs, usCtx);

        Assert.Equal(HookDisposition.PassThrough, usDecision.Disposition);
        Assert.Equal(ShortcutAction.None, usDecision.Action);
        Assert.True(usDecision.CancelOverlay);

        var germanCtx = Ctx(
            overlay: OverlayMode.Scanning,
            keymap: GermanKeymap,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var germanMachine = new ShortcutStateMachine();
        Press(germanMachine, VirtualKeys.LShift, germanCtx);
        Press(germanMachine, VirtualKeys.LAlt, germanCtx);

        var germanDecision = KeyDown(germanMachine, VkGermanSemicolon, germanCtx);

        Assert.Equal(HookDisposition.PassThrough, germanDecision.Disposition);
        Assert.Equal(ShortcutAction.None, germanDecision.Action);
        Assert.True(germanDecision.CancelOverlay);
    }

    [Fact]
    public void OverlayHints_WithGermanKeymap_RoutesGridKeyOnlyWithRequiredShift()
    {
        var ctx = Ctx(
            overlay: OverlayMode.Hints,
            keymap: GermanKeymap,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var shiftedMachine = new ShortcutStateMachine();
        Press(shiftedMachine, VirtualKeys.LShift, ctx);

        var routed = KeyDown(shiftedMachine, VkGermanSemicolon, ctx);

        Assert.Equal(HookDisposition.Suppress, routed.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, routed.Action);
        Assert.Equal(VkGermanSemicolon, routed.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Shift, routed.OverlayModifiers);
        Assert.False(routed.CancelOverlay);

        var plainMachine = new ShortcutStateMachine();
        var plain = KeyDown(plainMachine, VkGermanSemicolon, ctx);
        Assert.Equal(HookDisposition.PassThrough, plain.Disposition);
        Assert.True(plain.CancelOverlay);
    }

    [Theory]
    [InlineData(VkS)]
    [InlineData(VkA)]
    [InlineData(VkD)]
    [InlineData(VkM)]
    [InlineData(VkN)]
    public void OverlayNudge_WithKeymap_RoutesSubgridLabelsAndCycleKeysAsOverlayKey(int vk)
    {
        var ctx = Ctx(
            overlay: OverlayMode.Nudge,
            keymap: Keymap.UsDefault,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();

        var decision = KeyDown(machine, vk, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(vk, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.None, decision.OverlayModifiers);
        Assert.False(decision.CancelOverlay);
    }

    [Fact]
    public void OverlayNudge_WithKeymap_ShiftedLabelRoutesWithShiftModifier()
    {
        var ctx = Ctx(
            overlay: OverlayMode.Nudge,
            keymap: Keymap.UsDefault,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VkD, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(VkD, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.Shift, decision.OverlayModifiers);
        Assert.False(decision.CancelOverlay);
    }

    [Fact]
    public void OverlayNudge_WithKeymap_CtrlLabelCancelsAndPassesThrough()
    {
        var ctx = Ctx(
            overlay: OverlayMode.Nudge,
            keymap: Keymap.UsDefault,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();
        Press(machine, VirtualKeys.LCtrl, ctx);

        var decision = KeyDown(machine, VkD, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.True(decision.CancelOverlay);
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
    public void OverlayNudge_WithKeymap_FixedNudgeKeysRouteAsOverlayKey(int vk)
    {
        var ctx = Ctx(
            overlay: OverlayMode.Nudge,
            keymap: Keymap.UsDefault,
            typingGuard: ThrowBool,
            unconditional: ThrowBool);
        var machine = new ShortcutStateMachine();

        var decision = KeyDown(machine, vk, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.OverlayKey, decision.Action);
        Assert.Equal(vk, decision.OverlayVirtualKey);
        Assert.Equal(ModifierKeys.None, decision.OverlayModifiers);
        Assert.False(decision.CancelOverlay);
    }

    private static void AssertGlobalsPassThrough(ContextDecision decision)
    {
        AssertGlobalPassesThrough(decision, VirtualKeys.J);
        AssertGlobalPassesThrough(decision, VirtualKeys.K);
        AssertGlobalPassesThrough(decision, VirtualKeys.J, VirtualKeys.LAlt);
        AssertGlobalPassesThrough(decision, VirtualKeys.K, VirtualKeys.LAlt);
        AssertGlobalPassesThrough(decision, VirtualKeys.H, VirtualKeys.LShift);
        AssertGlobalPassesThrough(decision, VirtualKeys.L, VirtualKeys.LShift);
        AssertGlobalPassesThrough(decision, VirtualKeys.G);
        AssertGlobalPassesThrough(decision, VirtualKeys.I);
    }

    private static void AssertGlobalPassesThrough(
        ContextDecision decision,
        int virtualKey,
        params int[] modifiers)
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(decision: decision, typingGuard: ThrowBool, unconditional: ThrowBool);
        foreach (var modifier in modifiers)
        {
            Press(machine, modifier, ctx);
        }

        var key = KeyDown(machine, virtualKey, ctx);

        Assert.Equal(HookDisposition.PassThrough, key.Disposition);
        Assert.Equal(ShortcutAction.None, key.Action);
        Assert.Equal(ContextReason.None, key.BlockedReason);
        Assert.Null(key.ReplayKeys);
        Assert.False(key.CancelOverlay);
        Assert.False(machine.HasPendingG);
    }
}
