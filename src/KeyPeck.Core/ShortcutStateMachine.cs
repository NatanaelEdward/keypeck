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
    bool CancelOverlay = false);

public sealed class ShortcutContext
{
    public bool Paused { get; set; }
    public OverlayMode OverlayMode { get; set; }
    public long ForegroundId { get; set; }
    public bool HintsEnabled { get; set; } = true;
    public bool AltTriggerEnabled { get; set; } = true;
    public Func<bool> TypingGuardPass { get; set; } = static () => true;
    public Func<bool> UnconditionalPass { get; set; } = static () => true;
}

public sealed class ShortcutStateMachine
{
    private const int KeyCount = 256;
    private const int PendingGTimeoutMs = 600;

    private static readonly ShortcutDecision PassDecision = new(HookDisposition.PassThrough);
    private static readonly ShortcutDecision SuppressDecision = new(HookDisposition.Suppress);
    private static readonly int[] ReplayG = { VirtualKeys.G };
    private static readonly int[] ReplayGi = { VirtualKeys.G, VirtualKeys.I };
    private static readonly int[][] ReplayGWithKey = CreateReplayGWithKey();

    private readonly ModifierTracker _modifiers = new();
    private readonly bool[] _pressed = new bool[KeyCount];
    private readonly bool[] _suppressed = new bool[KeyCount];
    private readonly bool[] _passedDown = new bool[KeyCount];
    private readonly bool[] _scrollRepeat = new bool[KeyCount];
    private readonly bool[] _scrollCentered = new bool[KeyCount];
    private int _latchedVk;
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
            _scrollCentered[virtualKey] = false;
        }

        var modifiers = _modifiers.Current;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        var ctrl = (modifiers & (ModifierKeys.Ctrl | ModifierKeys.AltGr)) != 0;
        var alt = (modifiers & (ModifierKeys.Alt | ModifierKeys.AltGr)) != 0;
        var win = (modifiers & ModifierKeys.Win) != 0;
        var noModifiers = modifiers == ModifierKeys.None;
        var shiftOnly = modifiers == ModifierKeys.Shift;
        var altOnly = modifiers == ModifierKeys.Alt;

        if (!repeat && TriggerPolicy.IsPauseHotkey(virtualKey, shift, ctrl, alt, win, repeat: false))
        {
            ClearPendingG();
            MarkSuppressed(virtualKey);
            _latchedVk = virtualKey;
            return new ShortcutDecision(HookDisposition.Suppress, ShortcutAction.PauseToggle);
        }

        if (_pendingG)
        {
            if (virtualKey == VirtualKeys.G)
            {
                var sameForeground = _pendingGForeground == context.ForegroundId;
                if (!noModifiers)
                {
                    ClearPendingG();
                    MarkPassed(virtualKey);
                    if (sameForeground && !context.Paused)
                    {
                        return new ShortcutDecision(
                            HookDisposition.PassThrough,
                            ReplayKeys: ReplayG);
                    }
                }
                else if (repeat)
                {
                    return SuppressDecision;
                }
                else if (sameForeground && !context.Paused)
                {
                    ClearPendingG();
                    if (context.TypingGuardPass())
                    {
                        MarkPassed(virtualKey);
                        return new ShortcutDecision(
                            HookDisposition.PassThrough,
                            ReplayKeys: ReplayG);
                    }

                    MarkSuppressed(virtualKey);
                    StartPendingG(context);
                    return new ShortcutDecision(
                        HookDisposition.Suppress,
                        ReplayKeys: ReplayG);
                }
                else
                {
                    ClearPendingG();
                }
            }
            else if (!repeat && virtualKey == VirtualKeys.I && noModifiers)
            {
                var sameForeground = _pendingGForeground == context.ForegroundId;
                if (sameForeground && !context.Paused)
                {
                    if (!context.TypingGuardPass() && !context.UnconditionalPass())
                    {
                        ClearPendingG();
                        MarkSuppressed(virtualKey);
                        _latchedVk = virtualKey;
                        return new ShortcutDecision(HookDisposition.Suppress, ShortcutAction.FocusInput);
                    }

                    ClearPendingG();
                    MarkSuppressed(virtualKey);
                    _latchedVk = virtualKey;
                    return new ShortcutDecision(
                        HookDisposition.Suppress,
                        ReplayKeys: ReplayGi);
                }

                ClearPendingG();
            }
            else if (repeat
                && _suppressed[virtualKey]
                && _pendingGForeground == context.ForegroundId
                && !context.Paused)
            {
                // A held, already-suppressed key repeating is not a new command for pending g.
            }
            else if (!repeat
                && IsGlobalCommandKey(virtualKey, shift, ctrl, alt, win, noModifiers, shiftOnly, altOnly, context))
            {
                // Explicit triggers and global shortcuts run normally instead of becoming "g<key>".
                ClearPendingG();
            }
            else
            {
                var sameForeground = _pendingGForeground == context.ForegroundId;
                if (sameForeground && !context.Paused)
                {
                    var wasPassedDown = _passedDown[virtualKey];
                    ClearPendingG();
                    if (!wasPassedDown)
                    {
                        MarkSuppressed(virtualKey);
                    }

                    return new ShortcutDecision(
                        HookDisposition.Suppress,
                        ReplayKeys: ReplayGWithKey[virtualKey]);
                }

                ClearPendingG();
            }
        }

        if (context.OverlayMode != OverlayMode.None)
        {
            var route = OverlayCapturePolicy.Route(
                virtualKey,
                modifiers,
                repeat,
                isPauseHotkey: false,
                context.OverlayMode);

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

            return new ShortcutDecision(HookDisposition.PassThrough, CancelOverlay: true);
        }

        if (repeat)
        {
            if (_scrollRepeat[virtualKey])
            {
                if (context.Paused)
                {
                    return SuppressDecision;
                }

                return new ShortcutDecision(
                    HookDisposition.Suppress,
                    ScrollAction(virtualKey, _scrollCentered[virtualKey]));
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

        var trigger = TriggerPolicy.Classify(
            virtualKey,
            shift,
            ctrl,
            alt,
            win,
            repeat: false,
            paused: false,
            shiftFEnabled: context.HintsEnabled,
            altSemicolonEnabled: context.AltTriggerEnabled);

        switch (trigger)
        {
            case TriggerAction.AltSemicolon:
                MarkSuppressed(virtualKey);
                _latchedVk = virtualKey;
                return new ShortcutDecision(HookDisposition.Suppress, ShortcutAction.ShowHints);
            case TriggerAction.ShiftF:
                if (context.TypingGuardPass())
                {
                    MarkPassed(virtualKey);
                    return PassDecision;
                }

                MarkSuppressed(virtualKey);
                _latchedVk = virtualKey;
                return new ShortcutDecision(HookDisposition.Suppress, ShortcutAction.ShowHints);
        }

        if (noModifiers && virtualKey is (VirtualKeys.J or VirtualKeys.K))
        {
            if (context.TypingGuardPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            _scrollRepeat[virtualKey] = true;
            _scrollCentered[virtualKey] = false;
            MarkSuppressed(virtualKey);
            return new ShortcutDecision(
                HookDisposition.Suppress,
                virtualKey == VirtualKeys.J ? ShortcutAction.ScrollDown : ShortcutAction.ScrollUp);
        }

        if (noModifiers && virtualKey == VirtualKeys.G)
        {
            if (context.TypingGuardPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            MarkSuppressed(virtualKey);
            StartPendingG(context);
            return SuppressDecision;
        }

        if (shiftOnly && virtualKey is (VirtualKeys.H or VirtualKeys.L))
        {
            if (context.TypingGuardPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            MarkSuppressed(virtualKey);
            _latchedVk = virtualKey;
            return new ShortcutDecision(
                HookDisposition.Suppress,
                virtualKey == VirtualKeys.H ? ShortcutAction.GoBack : ShortcutAction.GoForward);
        }

        if (altOnly && virtualKey is (VirtualKeys.J or VirtualKeys.K))
        {
            if (context.UnconditionalPass())
            {
                MarkPassed(virtualKey);
                return PassDecision;
            }

            _scrollRepeat[virtualKey] = true;
            _scrollCentered[virtualKey] = true;
            MarkSuppressed(virtualKey);
            return new ShortcutDecision(
                HookDisposition.Suppress,
                virtualKey == VirtualKeys.J
                    ? ShortcutAction.ScrollCenteredDown
                    : ShortcutAction.ScrollCenteredUp);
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
        ClearPendingG();

        if (!sameForeground || paused || context.TypingGuardPass())
        {
            return PassDecision;
        }

        return new ShortcutDecision(
            HookDisposition.PassThrough,
            ReplayKeys: ReplayG);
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
        Array.Clear(_scrollCentered, 0, KeyCount);
        _latchedVk = 0;
        _pendingG = false;
        _pendingGForeground = 0;
        _pendingGDeadline = 0;
    }

    private ShortcutDecision HandleKeyUp(int virtualKey)
    {
        _pressed[virtualKey] = false;
        _scrollRepeat[virtualKey] = false;
        _scrollCentered[virtualKey] = false;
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

    private void StartPendingG(ShortcutContext context)
    {
        _pendingG = true;
        _pendingGForeground = context.ForegroundId;
        _pendingGDeadline = Environment.TickCount64 + PendingGTimeoutMs;
        _latchedVk = VirtualKeys.G;
    }

    // Clears pending g without dropping modifier or suppressed-key state (pause/tray).
    public void ClearPendingG()
    {
        _pendingG = false;
        _pendingGForeground = 0;
        _pendingGDeadline = 0;
        if (_latchedVk == VirtualKeys.G)
        {
            _latchedVk = 0;
        }
    }

    private static ShortcutAction ScrollAction(int virtualKey, bool centered)
    {
        if (centered)
        {
            return virtualKey == VirtualKeys.J
                ? ShortcutAction.ScrollCenteredDown
                : ShortcutAction.ScrollCenteredUp;
        }

        return virtualKey == VirtualKeys.J ? ShortcutAction.ScrollDown : ShortcutAction.ScrollUp;
    }

    private static bool IsGlobalCommandKey(
        int virtualKey,
        bool shift,
        bool ctrl,
        bool alt,
        bool win,
        bool noModifiers,
        bool shiftOnly,
        bool altOnly,
        ShortcutContext context)
    {
        if (TriggerPolicy.Classify(
                virtualKey,
                shift,
                ctrl,
                alt,
                win,
                repeat: false,
                paused: context.Paused,
                shiftFEnabled: context.HintsEnabled,
                altSemicolonEnabled: context.AltTriggerEnabled) != TriggerAction.None)
        {
            return true;
        }

        return (noModifiers && virtualKey is (VirtualKeys.J or VirtualKeys.K))
            || (shiftOnly && virtualKey is (VirtualKeys.H or VirtualKeys.L))
            || (altOnly && virtualKey is (VirtualKeys.J or VirtualKeys.K));
    }

    private static int[][] CreateReplayGWithKey()
    {
        var replays = new int[KeyCount][];
        for (var vk = 0; vk < KeyCount; vk++)
        {
            replays[vk] = new[] { VirtualKeys.G, vk };
        }

        return replays;
    }

    private static bool IsTracked(int virtualKey) => (uint)virtualKey < (uint)KeyCount;

    private static bool IsModifierKey(int virtualKey) =>
        virtualKey is VirtualKeys.LShift or VirtualKeys.RShift or VirtualKeys.Shift
            or VirtualKeys.LCtrl or VirtualKeys.RCtrl or VirtualKeys.Ctrl
            or VirtualKeys.LAlt or VirtualKeys.RAlt or VirtualKeys.Alt
            or VirtualKeys.LWin or VirtualKeys.RWin;
}
