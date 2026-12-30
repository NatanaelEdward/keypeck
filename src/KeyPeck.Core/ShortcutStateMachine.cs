namespace KeyPeck.Core;

public enum ShortcutAction
{
    None,
    ShowHints,
    PauseToggle,
    ScrollDown,
    ScrollUp,
    ScrollCenteredDown,
    ScrollCenteredUp,
    FocusInput,
    GoBack,
    GoForward,
    OverlayKey,
    ContextBlocked,
}

public enum HookDisposition
{
    PassThrough,
    Suppress,
}

public sealed record ShortcutDecision(
    HookDisposition Disposition,
    ShortcutAction Action = ShortcutAction.None,
    int OverlayVirtualKey = 0,
    ModifierKeys OverlayModifiers = ModifierKeys.None,
    IReadOnlyList<int>? ReplayKeys = null,
    bool CancelOverlay = false,
    ContextReason BlockedReason = ContextReason.None,
    TriggerKind TriggerKind = TriggerKind.None);

public sealed class ShortcutContext
{
    public bool Paused { get; set; }
    public OverlayMode OverlayMode { get; set; }
    public long ForegroundId { get; set; }
    public bool HintsEnabled { get; set; } = true;
    public bool AltTriggerEnabled { get; set; } = true;
    public Func<bool> TypingGuardPass { get; set; } = static () => true;
    public Func<bool> UnconditionalPass { get; set; } = static () => true;
    public Keymap Keymap { get; set; } = Keymap.UsDefault;
    public ContextDecision ContextDecision { get; set; } = new(ContextAction.AllowAll, ContextReason.None, true);
    public bool ScrollKeysEnabled { get; set; } = true;
    public bool CenterScrollEnabled { get; set; } = true;
    public bool NavigationKeysEnabled { get; set; } = true;
    public bool FocusInputEnabled { get; set; } = true;
}

public sealed class ShortcutStateMachine
{
    private const int KeyCount = 256;
    private const int PendingGTimeoutMs = 600;

    private static readonly ShortcutDecision PassDecision = new(HookDisposition.PassThrough);
    private static readonly ShortcutDecision SuppressDecision = new(HookDisposition.Suppress);
    private static readonly ShortcutDecision CancelOverlayDecision =
        new(HookDisposition.PassThrough, CancelOverlay: true);
    private static readonly ShortcutDecision ShowHintsDecision =
        new(HookDisposition.Suppress, ShortcutAction.ShowHints, TriggerKind: TriggerKind.ShiftF);
    private static readonly ShortcutDecision ShowHintsAltSemicolonDecision =
        new(HookDisposition.Suppress, ShortcutAction.ShowHints, TriggerKind: TriggerKind.AltSemicolon);
    private static readonly ShortcutDecision ShowHintsCustomDecision =
        new(HookDisposition.Suppress, ShortcutAction.ShowHints, TriggerKind: TriggerKind.Custom);
    private static readonly ShortcutDecision PauseDecision =
        new(HookDisposition.Suppress, ShortcutAction.PauseToggle);
    private static readonly ShortcutDecision FocusInputDecision =
        new(HookDisposition.Suppress, ShortcutAction.FocusInput);
    private static readonly ShortcutDecision ScrollDownDecision =
        new(HookDisposition.Suppress, ShortcutAction.ScrollDown);
    private static readonly ShortcutDecision ScrollUpDecision =
        new(HookDisposition.Suppress, ShortcutAction.ScrollUp);
    private static readonly ShortcutDecision ScrollCenteredDownDecision =
        new(HookDisposition.Suppress, ShortcutAction.ScrollCenteredDown);
    private static readonly ShortcutDecision ScrollCenteredUpDecision =
        new(HookDisposition.Suppress, ShortcutAction.ScrollCenteredUp);
    private static readonly ShortcutDecision GoBackDecision =
        new(HookDisposition.Suppress, ShortcutAction.GoBack);
    private static readonly ShortcutDecision GoForwardDecision =
        new(HookDisposition.Suppress, ShortcutAction.GoForward);
    private static readonly ShortcutDecision BlockedSkipDecision = new(
        HookDisposition.Suppress,
        ShortcutAction.ContextBlocked,
        BlockedReason: ContextReason.PerAppSkip);
    private static readonly ShortcutDecision BlockedElevatedDecision = new(
        HookDisposition.PassThrough,
        ShortcutAction.ContextBlocked,
        BlockedReason: ContextReason.Elevated);
    private static readonly ShortcutDecision BlockedFullscreenDecision = new(
        HookDisposition.PassThrough,
        ShortcutAction.ContextBlocked,
        BlockedReason: ContextReason.Fullscreen);
    private static readonly ShortcutDecision BlockedScreenReaderDecision = new(
        HookDisposition.PassThrough,
        ShortcutAction.ContextBlocked,
        BlockedReason: ContextReason.ScreenReader);

    private static readonly int[][] ReplaySingle = CreateReplaySingle();
    private static readonly ShortcutDecision[] ReplaySinglePassDecisions =
        CreateReplaySingleDecisions(HookDisposition.PassThrough, ReplaySingle);
    private static readonly ShortcutDecision[] ReplaySingleSuppressDecisions =
        CreateReplaySingleDecisions(HookDisposition.Suppress, ReplaySingle);
    private static readonly int[][] ReplayGWithKey = CreateReplayWithStart(VirtualKeys.G);
    private static readonly ShortcutDecision[] ReplayGWithKeySuppressDecisions =
        CreateReplayTwoSuppressDecisions(ReplayGWithKey);
    private static readonly ShortcutDecision[]?[] ReplayTwoSuppressByStart = new ShortcutDecision[]?[KeyCount];

    private readonly ModifierTracker _modifiers = new();
    private readonly bool[] _pressed = new bool[KeyCount];
    private readonly bool[] _suppressed = new bool[KeyCount];
    private readonly bool[] _passedDown = new bool[KeyCount];
    private readonly bool[] _scrollRepeat = new bool[KeyCount];
    private readonly ShortcutAction[] _scrollActions = new ShortcutAction[KeyCount];
    private readonly long[] _scrollForegrounds = new long[KeyCount];
    private int _latchedVk;
    private int _pendingGStartVk;
    private bool _pendingG;
    private long _pendingGForeground;
    private long _pendingGDeadline;

    public ShortcutStateMachine()
    {
    }

    public ModifierKeys Modifiers => _modifiers.Current;

    public bool HasPendingG => _pendingG;

    public ShortcutDecision ProcessKey(
        int virtualKey,
        bool isDown,
        bool isRepeat,
        bool ownInjected,
        ShortcutContext context)
    {
        if (ownInjected)
        {
            return PassDecision;
        }

        if (IsModifierKey(virtualKey))
        {
            _modifiers.OnKey(virtualKey, isDown);
            if (isDown)
            {
                ClearPendingG();
            }

            return PassDecision;
        }

        if (!IsTracked(virtualKey))
        {
            return PassDecision;
        }

        if (!isDown)
        {
            return HandleKeyUp(virtualKey);
        }

        var repeat = isRepeat || _pressed[virtualKey];
        if (repeat)
        {
            _pressed[virtualKey] = true;
        }
        else
        {
            _pressed[virtualKey] = true;
            _suppressed[virtualKey] = false;
            _passedDown[virtualKey] = false;
            _scrollRepeat[virtualKey] = false;
            _scrollActions[virtualKey] = ShortcutAction.None;
            _scrollForegrounds[virtualKey] = 0;
        }

        var modifiers = _modifiers.Current;
        var keymap = context.Keymap ?? Keymap.UsDefault;

        if (!repeat && keymap.MatchesGlobalAction(GlobalAction.Pause, virtualKey, modifiers))
        {
            ClearPendingG();
            MarkSuppressed(virtualKey);
            _latchedVk = virtualKey;
            return PauseDecision;
        }

        if (_pendingG
            && TryHandlePendingG(virtualKey, repeat, modifiers, context, keymap, out var pendingDecision))
        {
            return pendingDecision;
        }

        if (context.OverlayMode != OverlayMode.None)
        {
            var route = OverlayCapturePolicy.Route(
                virtualKey,
                modifiers,
                repeat,
                isPauseHotkey: false,
                context.OverlayMode,
                keymap);

            if (route == OverlayKeyRoute.SuppressAndRoute)
            {
                if (repeat)
                {
                    return SuppressDecision;
                }

                MarkSuppressed(virtualKey);
                return new ShortcutDecision(
                    HookDisposition.Suppress,
                    ShortcutAction.OverlayKey,
                    virtualKey,
                    modifiers);
            }

            if (repeat && _suppressed[virtualKey])
            {
                return SuppressDecision;
            }

            if (!_suppressed[virtualKey])
            {
                _passedDown[virtualKey] = true;
            }

            return CancelOverlayDecision;
        }

        if (repeat)
        {
            if (_scrollRepeat[virtualKey])
            {
                var action = _scrollActions[virtualKey];
                if (!IsScrollRepeatValid(virtualKey, action, modifiers, context, keymap))
                {
                    _scrollRepeat[virtualKey] = false;
                    _scrollActions[virtualKey] = ShortcutAction.None;
                    _scrollForegrounds[virtualKey] = 0;
                    return SuppressDecision;
                }

                return SuppressForAction(action);
            }

            if (_suppressed[virtualKey] || virtualKey == _latchedVk)
            {
                return SuppressDecision;
            }

            return PassDecision;
        }

        if (context.Paused)
        {
            MarkPassed(virtualKey);
            return PassDecision;
        }

        var decision = context.ContextDecision;
        if (keymap.TryMatchTrigger(virtualKey, modifiers, out var triggerKind, out var guarded)
            && IsTriggerEnabled(triggerKind, context))
        {
            if (decision.Action == ContextAction.AutoPaused || !decision.AllowExplicitTrigger)
            {
                // Skip snapshots cannot tell whether focus is editable, so guarded triggers type normally.
                if (guarded && decision.Reason == ContextReason.PerAppSkip)
                {
                    MarkPassed(virtualKey);
                    return PassDecision;
                }

                return BlockTrigger(virtualKey, decision.Reason);
            }

            if (guarded && context.TypingGuardPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            MarkSuppressed(virtualKey);
            _latchedVk = virtualKey;
            return ShowHintsFor(triggerKind);
        }

        var allowAll = decision.Action == ContextAction.AllowAll;
        if (allowAll && context.ScrollKeysEnabled)
        {
            if (keymap.MatchesGlobalAction(GlobalAction.ScrollDown, virtualKey, modifiers))
            {
                return StartScroll(virtualKey, ShortcutAction.ScrollDown, context);
            }

            if (keymap.MatchesGlobalAction(GlobalAction.ScrollUp, virtualKey, modifiers))
            {
                return StartScroll(virtualKey, ShortcutAction.ScrollUp, context);
            }
        }

        if (allowAll && context.FocusInputEnabled && keymap.MatchesFocusStart(virtualKey, modifiers))
        {
            if (context.TypingGuardPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            MarkSuppressed(virtualKey);
            StartPendingG(context, virtualKey);
            return SuppressDecision;
        }

        if (allowAll && context.NavigationKeysEnabled)
        {
            if (keymap.MatchesGlobalAction(GlobalAction.GoBack, virtualKey, modifiers))
            {
                return StartNavigation(virtualKey, ShortcutAction.GoBack, context);
            }

            if (keymap.MatchesGlobalAction(GlobalAction.GoForward, virtualKey, modifiers))
            {
                return StartNavigation(virtualKey, ShortcutAction.GoForward, context);
            }
        }

        if (allowAll && context.CenterScrollEnabled)
        {
            if (keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredDown, virtualKey, modifiers))
            {
                return StartCenteredScroll(virtualKey, ShortcutAction.ScrollCenteredDown, context);
            }

            if (keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredUp, virtualKey, modifiers))
            {
                return StartCenteredScroll(virtualKey, ShortcutAction.ScrollCenteredUp, context);
            }
        }

        MarkPassed(virtualKey);
        return PassDecision;
    }

    public ShortcutDecision ProcessPendingGTimeout(ShortcutContext context, long nowMs)
    {
        if (!_pendingG || nowMs < _pendingGDeadline)
        {
            return PassDecision;
        }

        var sameForeground = _pendingGForeground == context.ForegroundId;
        var paused = context.Paused;
        var startVk = _pendingGStartVk;
        ClearPendingG();

        if (!sameForeground
            || paused
            || !context.FocusInputEnabled
            || context.ContextDecision.Action != ContextAction.AllowAll
            || context.TypingGuardPass()
            || context.UnconditionalPass())
        {
            return PassDecision;
        }

        return ReplaySinglePass(startVk);
    }

    public bool IsSuppressedKeyUp(int virtualKey) =>
        IsTracked(virtualKey) && _suppressed[virtualKey];

    public void Reset()
    {
        _modifiers.Reset();
        Array.Clear(_pressed, 0, KeyCount);
        Array.Clear(_suppressed, 0, KeyCount);
        Array.Clear(_passedDown, 0, KeyCount);
        Array.Clear(_scrollRepeat, 0, KeyCount);
        Array.Clear(_scrollActions, 0, KeyCount);
        Array.Clear(_scrollForegrounds, 0, KeyCount);
        _latchedVk = 0;
        _pendingGStartVk = 0;
        _pendingG = false;
        _pendingGForeground = 0;
        _pendingGDeadline = 0;
    }

    public void ResyncHeldKey(int virtualKey)
    {
        if (!IsTracked(virtualKey) || IsModifierKey(virtualKey))
        {
            return;
        }

        // A key held across ResetInputState stays suppressed until its physical release.
        _pressed[virtualKey] = true;
        _suppressed[virtualKey] = true;
        _passedDown[virtualKey] = false;
        _scrollRepeat[virtualKey] = false;
        _scrollActions[virtualKey] = ShortcutAction.None;
        _scrollForegrounds[virtualKey] = 0;
    }

    // Clears pending g without dropping modifier or suppressed-key state (pause/tray).
    public void ClearPendingG()
    {
        var startVk = _pendingGStartVk;
        _pendingG = false;
        _pendingGForeground = 0;
        _pendingGDeadline = 0;
        _pendingGStartVk = 0;
        if (startVk != 0 && _latchedVk == startVk)
        {
            _latchedVk = 0;
        }
    }

    private bool TryHandlePendingG(
        int virtualKey,
        bool repeat,
        ModifierKeys modifiers,
        ShortcutContext context,
        Keymap keymap,
        out ShortcutDecision decision)
    {
        decision = PassDecision;

        if (context.Paused
            || _pendingGForeground != context.ForegroundId
            || !context.FocusInputEnabled
            || context.ContextDecision.Action != ContextAction.AllowAll)
        {
            ClearPendingG();
            return false;
        }

        if (context.TypingGuardPass())
        {
            // Typing eligibility changed; drop the prefix and let this physical key route normally.
            ClearPendingG();
            return false;
        }

        if (keymap.MatchesFocusStart(virtualKey, ModifierKeys.None))
        {
            if (!keymap.MatchesFocusStart(virtualKey, modifiers))
            {
                if (IsGlobalCommandKey(virtualKey, modifiers, context, keymap))
                {
                    ClearPendingG();
                    return false;
                }

                ClearPendingG();
                MarkPassed(virtualKey);
                return false;
            }

            if (repeat)
            {
                decision = SuppressDecision;
                return true;
            }

            ClearPendingG();
            MarkSuppressed(virtualKey);
            StartPendingG(context, virtualKey);
            decision = ReplaySingleSuppress(virtualKey);
            return true;
        }

        if (!repeat && keymap.MatchesFocusEnd(virtualKey, modifiers))
        {
            if (context.UnconditionalPass())
            {
                ClearPendingG();
                return false;
            }

            ClearPendingG();
            MarkSuppressed(virtualKey);
            _latchedVk = virtualKey;
            decision = FocusInputDecision;
            return true;
        }

        if (repeat
            && _suppressed[virtualKey]
            && _pendingGForeground == context.ForegroundId
            && !context.Paused)
        {
            // A held, already-suppressed key repeating is not a new command for pending g.
            return false;
        }

        if (!repeat && IsGlobalCommandKey(virtualKey, modifiers, context, keymap))
        {
            // Explicit triggers and global shortcuts run normally instead of becoming "g<key>".
            ClearPendingG();
            return false;
        }

        var wasPassedDown = _passedDown[virtualKey];
        var startVk = _pendingGStartVk;
        ClearPendingG();
        if (!wasPassedDown)
        {
            MarkSuppressed(virtualKey);
        }

        decision = ReplayTwoSuppress(startVk, virtualKey);
        return true;
    }

    private static bool IsTriggerEnabled(TriggerKind kind, ShortcutContext context) => kind switch
    {
        TriggerKind.ShiftF => context.HintsEnabled,
        TriggerKind.AltSemicolon => context.AltTriggerEnabled,
        TriggerKind.Custom => true,
        _ => false,
    };

    private static ShortcutDecision ShowHintsFor(TriggerKind kind) => kind switch
    {
        TriggerKind.AltSemicolon => ShowHintsAltSemicolonDecision,
        TriggerKind.Custom => ShowHintsCustomDecision,
        _ => ShowHintsDecision,
    };

    private static bool IsGlobalCommandKey(
        int virtualKey,
        ModifierKeys modifiers,
        ShortcutContext context,
        Keymap keymap)
    {
        if (keymap.TryMatchTrigger(virtualKey, modifiers, out var kind, out _)
            && IsTriggerEnabled(kind, context))
        {
            return true;
        }

        if (context.ContextDecision.Action != ContextAction.AllowAll)
        {
            return false;
        }

        if (context.ScrollKeysEnabled
            && (keymap.MatchesGlobalAction(GlobalAction.ScrollDown, virtualKey, modifiers)
                || keymap.MatchesGlobalAction(GlobalAction.ScrollUp, virtualKey, modifiers)))
        {
            return true;
        }

        if (context.CenterScrollEnabled
            && (keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredDown, virtualKey, modifiers)
                || keymap.MatchesGlobalAction(GlobalAction.ScrollCenteredUp, virtualKey, modifiers)))
        {
            return true;
        }

        if (context.NavigationKeysEnabled
            && (keymap.MatchesGlobalAction(GlobalAction.GoBack, virtualKey, modifiers)
                || keymap.MatchesGlobalAction(GlobalAction.GoForward, virtualKey, modifiers)))
        {
            return true;
        }

        return false;
    }

    private ShortcutDecision BlockTrigger(int virtualKey, ContextReason reason)
    {
        switch (reason)
        {
            case ContextReason.PerAppSkip:
                MarkSuppressed(virtualKey);
                _latchedVk = virtualKey;
                return BlockedSkipDecision;
            case ContextReason.Elevated:
                MarkPassed(virtualKey);
                return BlockedElevatedDecision;
            case ContextReason.Fullscreen:
                MarkPassed(virtualKey);
                return BlockedFullscreenDecision;
            case ContextReason.ScreenReader:
                MarkPassed(virtualKey);
                return BlockedScreenReaderDecision;
            default:
                // GlobalPause and unknown soft contexts let the trigger key pass without a block notice.
                MarkPassed(virtualKey);
                return PassDecision;
        }
    }

    private ShortcutDecision StartScroll(
        int virtualKey,
        ShortcutAction action,
        ShortcutContext context)
    {
        if (context.TypingGuardPass())
        {
            MarkPassed(virtualKey);
            return PassDecision;
        }

        _scrollRepeat[virtualKey] = true;
        _scrollActions[virtualKey] = action;
        _scrollForegrounds[virtualKey] = context.ForegroundId;
        MarkSuppressed(virtualKey);
        return SuppressForAction(action);
    }

    private ShortcutDecision StartCenteredScroll(
        int virtualKey,
        ShortcutAction action,
        ShortcutContext context)
    {
        if (context.UnconditionalPass())
        {
            MarkPassed(virtualKey);
            return PassDecision;
        }

        _scrollRepeat[virtualKey] = true;
        _scrollActions[virtualKey] = action;
        _scrollForegrounds[virtualKey] = context.ForegroundId;
        MarkSuppressed(virtualKey);
        return SuppressForAction(action);
    }

    private bool IsScrollRepeatValid(
        int virtualKey,
        ShortcutAction action,
        ModifierKeys modifiers,
        ShortcutContext context,
        Keymap keymap)
    {
        if (context.Paused
            || context.ContextDecision.Action != ContextAction.AllowAll
            || _scrollForegrounds[virtualKey] != context.ForegroundId)
        {
            return false;
        }

        switch (action)
        {
            case ShortcutAction.ScrollDown:
            case ShortcutAction.ScrollUp:
                return context.ScrollKeysEnabled
                    && keymap.MatchesGlobalAction(
                        action == ShortcutAction.ScrollDown ? GlobalAction.ScrollDown : GlobalAction.ScrollUp,
                        virtualKey,
                        modifiers)
                    && !context.TypingGuardPass();
            case ShortcutAction.ScrollCenteredDown:
            case ShortcutAction.ScrollCenteredUp:
                return context.CenterScrollEnabled
                    && keymap.MatchesGlobalAction(
                        action == ShortcutAction.ScrollCenteredDown
                            ? GlobalAction.ScrollCenteredDown
                            : GlobalAction.ScrollCenteredUp,
                        virtualKey,
                        modifiers)
                    && !context.UnconditionalPass();
            default:
                return false;
        }
    }

    private ShortcutDecision StartNavigation(
        int virtualKey,
        ShortcutAction action,
        ShortcutContext context)
    {
        if (context.TypingGuardPass())
        {
            MarkPassed(virtualKey);
            return PassDecision;
        }

        MarkSuppressed(virtualKey);
        _latchedVk = virtualKey;
        return SuppressForAction(action);
    }

    private static ShortcutDecision SuppressForAction(ShortcutAction action) => action switch
    {
        ShortcutAction.ShowHints => ShowHintsDecision,
        ShortcutAction.PauseToggle => PauseDecision,
        ShortcutAction.ScrollDown => ScrollDownDecision,
        ShortcutAction.ScrollUp => ScrollUpDecision,
        ShortcutAction.ScrollCenteredDown => ScrollCenteredDownDecision,
        ShortcutAction.ScrollCenteredUp => ScrollCenteredUpDecision,
        ShortcutAction.FocusInput => FocusInputDecision,
        ShortcutAction.GoBack => GoBackDecision,
        ShortcutAction.GoForward => GoForwardDecision,
        _ => SuppressDecision,
    };

    private static ShortcutDecision ReplaySinglePass(int virtualKey) =>
        ReplaySinglePassDecisions[virtualKey];

    private static ShortcutDecision ReplaySingleSuppress(int virtualKey) =>
        ReplaySingleSuppressDecisions[virtualKey];

    // Off-hook: Keymap construction calls this for its resolved focus-start key, so
    // ReplayTwoSuppress only reads a precomputed table on the hook path.
    internal static void PrepareReplayTable(int startVk)
    {
        if ((uint)startVk >= (uint)KeyCount || startVk == VirtualKeys.G)
        {
            return;
        }

        if (Volatile.Read(ref ReplayTwoSuppressByStart[startVk]) is not null)
        {
            return;
        }

        var created = CreateReplayTwoSuppressDecisions(CreateReplayWithStart(startVk));
        Interlocked.CompareExchange(ref ReplayTwoSuppressByStart[startVk], created, null);
    }

    private static ShortcutDecision ReplayTwoSuppress(int startVk, int virtualKey)
    {
        if (startVk == VirtualKeys.G)
        {
            return ReplayGWithKeySuppressDecisions[virtualKey];
        }

        var table = Volatile.Read(ref ReplayTwoSuppressByStart[startVk]);
        if (table is null)
        {
            // Focus-start tables are prepared when Keymap resolves its focus key; never allocate here.
            return SuppressDecision;
        }

        return table[virtualKey];
    }

    private ShortcutDecision HandleKeyUp(int virtualKey)
    {
        _pressed[virtualKey] = false;
        _scrollRepeat[virtualKey] = false;
        _scrollActions[virtualKey] = ShortcutAction.None;
        if (_latchedVk == virtualKey)
        {
            _latchedVk = 0;
        }

        var wasSuppressed = _suppressed[virtualKey];
        _suppressed[virtualKey] = false;
        _passedDown[virtualKey] = false;
        return wasSuppressed ? SuppressDecision : PassDecision;
    }

    private void MarkSuppressed(int virtualKey)
    {
        _suppressed[virtualKey] = true;
        _passedDown[virtualKey] = false;
    }

    private void MarkPassed(int virtualKey)
    {
        _passedDown[virtualKey] = true;
        _suppressed[virtualKey] = false;
    }

    private void StartPendingG(ShortcutContext context, int startVk)
    {
        _pendingG = true;
        _pendingGForeground = context.ForegroundId;
        _pendingGDeadline = Environment.TickCount64 + PendingGTimeoutMs;
        _pendingGStartVk = startVk;
        _latchedVk = startVk;
    }

    private static int[][] CreateReplaySingle()
    {
        var replays = new int[KeyCount][];
        for (var vk = 0; vk < KeyCount; vk++)
        {
            replays[vk] = new[] { vk };
        }

        return replays;
    }

    private static ShortcutDecision[] CreateReplaySingleDecisions(
        HookDisposition disposition,
        int[][] replays)
    {
        var decisions = new ShortcutDecision[KeyCount];
        for (var vk = 0; vk < KeyCount; vk++)
        {
            decisions[vk] = new ShortcutDecision(disposition, ReplayKeys: replays[vk]);
        }

        return decisions;
    }

    private static int[][] CreateReplayWithStart(int startVk)
    {
        var replays = new int[KeyCount][];
        for (var vk = 0; vk < KeyCount; vk++)
        {
            replays[vk] = new[] { startVk, vk };
        }

        return replays;
    }

    private static ShortcutDecision[] CreateReplayTwoSuppressDecisions(int[][] replays)
    {
        var decisions = new ShortcutDecision[KeyCount];
        for (var vk = 0; vk < KeyCount; vk++)
        {
            decisions[vk] = new ShortcutDecision(
                HookDisposition.Suppress,
                ReplayKeys: replays[vk]);
        }

        return decisions;
    }

    private static bool IsTracked(int virtualKey) => (uint)virtualKey < (uint)KeyCount;

    private static bool IsModifierKey(int virtualKey) =>
        virtualKey is VirtualKeys.LShift or VirtualKeys.RShift or VirtualKeys.Shift
            or VirtualKeys.LCtrl or VirtualKeys.RCtrl or VirtualKeys.Ctrl
            or VirtualKeys.LAlt or VirtualKeys.RAlt or VirtualKeys.Alt
            or VirtualKeys.LWin or VirtualKeys.RWin;
}
