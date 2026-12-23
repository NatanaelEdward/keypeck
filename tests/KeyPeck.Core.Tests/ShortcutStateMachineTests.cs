using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ShortcutStateMachineTests
{
    private const int VkA = 0x41;
    private const int VkC = 0x43;
    private const int VkX = 0x58;
    private const long Fg = 0x1234;
    private const int PendingGTimeoutMs = 600;

    private static readonly Func<bool> ThrowBool =
        static () => throw new InvalidOperationException("delegate should not be invoked");

    private static ShortcutContext Ctx(
        bool paused = false,
        OverlayMode overlay = OverlayMode.None,
        long foreground = Fg,
        bool hintsEnabled = true,
        bool altEnabled = true,
        Func<bool>? typingGuard = null,
        Func<bool>? unconditional = null) =>
        new()
        {
            Paused = paused,
            OverlayMode = overlay,
            ForegroundId = foreground,
            HintsEnabled = hintsEnabled,
            AltTriggerEnabled = altEnabled,
            TypingGuardPass = typingGuard ?? (static () => false),
            UnconditionalPass = unconditional ?? (static () => false),
        };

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
    public void PendingG_FlushReplaysEvenWhenTypingGuardPasses()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);

        var x = KeyDown(machine, VkX, Ctx(typingGuard: static () => true));

        Assert.Equal(HookDisposition.Suppress, x.Disposition);
        Assert.Equal(ShortcutAction.None, x.Action);
        Assert.Equal(new[] { VirtualKeys.G, VkX }, x.ReplayKeys);
        Assert.False(machine.HasPendingG);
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
    public void PendingG_Gi_ReplaysWhenTypingGuardPasses()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var ctx = Ctx(typingGuard: static () => true);
        var i = KeyDown(machine, VirtualKeys.I, ctx);

        Assert.Equal(HookDisposition.Suppress, i.Disposition);
        Assert.Equal(ShortcutAction.None, i.Action);
        Assert.Equal(new[] { VirtualKeys.G, VirtualKeys.I }, i.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.I, ctx).Disposition);
        Assert.False(machine.IsSuppressedKeyUp(VirtualKeys.I));
    }

    [Fact]
    public void PendingG_Gi_ReplaysWhenUnconditionalPassIsTrue()
    {
        var machine = new ShortcutStateMachine();
        KeyDown(machine, VirtualKeys.G, Ctx(typingGuard: static () => false));

        var ctx = Ctx(
            typingGuard: static () => false,
            unconditional: static () => true);
        var i = KeyDown(machine, VirtualKeys.I, ctx);

        Assert.Equal(HookDisposition.Suppress, i.Disposition);
        Assert.Equal(ShortcutAction.None, i.Action);
        Assert.Equal(new[] { VirtualKeys.G, VirtualKeys.I }, i.ReplayKeys);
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
    public void PendingG_ModifiedG_FlushesWithoutTypingGuard()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        Assert.Equal(HookDisposition.Suppress, KeyUp(machine, VirtualKeys.G, start).Disposition);
        Assert.True(machine.HasPendingG);
        Press(machine, VirtualKeys.LCtrl, start);

        var ctx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ModifiedGWhileGStillHeld_FlushesWithoutTypingGuard()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
        Press(machine, VirtualKeys.LCtrl, start);

        var ctx = Ctx(typingGuard: ThrowBool, unconditional: ThrowBool);
        var decision = KeyDown(machine, VirtualKeys.G, ctx);

        Assert.Equal(HookDisposition.PassThrough, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
        Assert.Equal(HookDisposition.PassThrough, KeyUp(machine, VirtualKeys.G, ctx).Disposition);
    }

    [Fact]
    public void PendingG_ModifiedGWithDifferentForeground_DropsPendingAndPasses()
    {
        var machine = new ShortcutStateMachine();
        var start = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, start);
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
        Assert.Equal(1, guardCalls);

        var k = KeyDown(machine, VirtualKeys.K, blocked);
        Assert.Equal(ShortcutAction.ScrollUp, k.Action);
        var kRepeat = KeyDown(machine, VirtualKeys.K, blocked, repeat: true);
        Assert.Equal(ShortcutAction.ScrollUp, kRepeat.Action);
        Assert.Equal(2, guardCalls);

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
        Assert.Equal(1, passCalls);

        var k = KeyDown(machine, VirtualKeys.K, blocked);
        Assert.Equal(ShortcutAction.ScrollCenteredUp, k.Action);
        var kRepeat = KeyDown(machine, VirtualKeys.K, blocked, repeat: true);
        Assert.Equal(ShortcutAction.ScrollCenteredUp, kRepeat.Action);
        Assert.Equal(2, passCalls);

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
    public void PendingG_ThenShiftF_WhenDisabled_FlushesOrdinaryReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(hintsEnabled: false, typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VirtualKeys.F, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G, VirtualKeys.F }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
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
    public void PendingG_ThenAltSemicolon_WhenDisabled_FlushesOrdinaryReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(altEnabled: false, typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LAlt, ctx);

        var decision = KeyDown(machine, VirtualKeys.SemicolonUs, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G, VirtualKeys.SemicolonUs }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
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
    public void PendingG_ThenShiftA_FlushesOrdinaryReplay()
    {
        var machine = new ShortcutStateMachine();
        var ctx = Ctx(typingGuard: static () => false);
        KeyDown(machine, VirtualKeys.G, ctx);
        Press(machine, VirtualKeys.LShift, ctx);

        var decision = KeyDown(machine, VkA, ctx);

        Assert.Equal(HookDisposition.Suppress, decision.Disposition);
        Assert.Equal(ShortcutAction.None, decision.Action);
        Assert.Equal(new[] { VirtualKeys.G, VkA }, decision.ReplayKeys);
        Assert.False(machine.HasPendingG);
    }
}
