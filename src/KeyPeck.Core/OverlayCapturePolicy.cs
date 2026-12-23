namespace KeyPeck.Core;

public enum OverlayMode
{
    None,
    Scanning,
    Hints,
    Grid,
    Nudge,
}

public enum OverlayKeyRoute
{
    PassThrough,
    SuppressAndRoute,
    PassThroughAndCancel,
}

public static class OverlayCapturePolicy
{
    private const ModifierKeys CancelModifiers = ModifierKeys.Ctrl | ModifierKeys.Win | ModifierKeys.AltGr;

    public static OverlayKeyRoute Route(
        int virtualKey,
        ModifierKeys modifiers,
        bool isRepeat,
        bool isPauseHotkey,
        OverlayMode mode,
        Keymap? keymap = null)
    {
        if (isPauseHotkey)
        {
            return OverlayKeyRoute.SuppressAndRoute;
        }

        if (IsModifierKey(virtualKey))
        {
            return OverlayKeyRoute.PassThrough;
        }

        if (mode == OverlayMode.None)
        {
            return OverlayKeyRoute.PassThrough;
        }

        if ((modifiers & CancelModifiers) != 0)
        {
            return OverlayKeyRoute.PassThroughAndCancel;
        }

        var routeKey = keymap is null
            ? RouteLegacyKey(virtualKey, mode)
            : RouteKeymapKey(virtualKey, modifiers, mode, keymap);

        return routeKey ? OverlayKeyRoute.SuppressAndRoute : OverlayKeyRoute.PassThroughAndCancel;
    }

    private static bool RouteLegacyKey(int virtualKey, OverlayMode mode) => mode switch
    {
        OverlayMode.Scanning => virtualKey is VirtualKeys.Escape or VirtualKeys.SemicolonUs,
        OverlayMode.Hints => IsHintKey(virtualKey),
        OverlayMode.Grid => IsGridKey(virtualKey),
        OverlayMode.Nudge => IsNudgeKey(virtualKey),
        _ => false,
    };

    private static bool RouteKeymapKey(int virtualKey, ModifierKeys modifiers, OverlayMode mode, Keymap keymap) =>
        mode switch
        {
            OverlayMode.Scanning => virtualKey == VirtualKeys.Escape
                || MatchesGridKey(keymap, virtualKey, modifiers),
            OverlayMode.Hints => IsLabelKey(keymap, virtualKey)
                || virtualKey is VirtualKeys.Back or VirtualKeys.Escape
                || MatchesGridKey(keymap, virtualKey, modifiers),
            OverlayMode.Grid => IsLabelKey(keymap, virtualKey)
                || virtualKey is VirtualKeys.Back or VirtualKeys.Escape,
            OverlayMode.Nudge => keymap.MatchesNudgeKey(virtualKey, modifiers, out _)
                || virtualKey is VirtualKeys.R or VirtualKeys.Return or VirtualKeys.Space
                    or VirtualKeys.Back or VirtualKeys.Escape,
            _ => false,
        };

    private static bool IsLabelKey(Keymap keymap, int virtualKey) =>
        keymap.TryGetLabelCharacter(virtualKey, out var label)
        && label is >= 'a' and <= 'z';

    // Shift/Alt never canceled capture, so a grid key with those extra modifiers still routes.
    private static bool MatchesGridKey(Keymap keymap, int virtualKey, ModifierKeys modifiers) =>
        keymap.MatchesGridKey(virtualKey, modifiers)
        || keymap.MatchesGridKey(virtualKey, modifiers & ~ModifierKeys.Alt)
        || keymap.MatchesGridKey(virtualKey, modifiers & ~ModifierKeys.Shift)
        || keymap.MatchesGridKey(virtualKey, ModifierKeys.None);

    private static bool IsHintKey(int vk) =>
        vk is (>= 0x41 and <= 0x5A) or VirtualKeys.Back or VirtualKeys.Escape or VirtualKeys.SemicolonUs;

    private static bool IsGridKey(int vk) =>
        vk is (>= 0x41 and <= 0x5A) or VirtualKeys.Back or VirtualKeys.Escape;

    private static bool IsNudgeKey(int vk) =>
        vk is VirtualKeys.Left or VirtualKeys.Up or VirtualKeys.Right or VirtualKeys.Down
            or VirtualKeys.H or VirtualKeys.J or VirtualKeys.K or VirtualKeys.L or VirtualKeys.R
            or VirtualKeys.Return or VirtualKeys.Space or VirtualKeys.Back or VirtualKeys.Escape;

    private static bool IsModifierKey(int vk) =>
        vk is VirtualKeys.LShift or VirtualKeys.RShift or VirtualKeys.Shift
            or VirtualKeys.LCtrl or VirtualKeys.RCtrl or VirtualKeys.Ctrl
            or VirtualKeys.LAlt or VirtualKeys.RAlt or VirtualKeys.Alt
            or VirtualKeys.LWin or VirtualKeys.RWin;
}
