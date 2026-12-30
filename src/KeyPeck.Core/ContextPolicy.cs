namespace KeyPeck.Core;

public enum ContextAction
{
    AllowAll,
    PassPlainKeys,
    AutoPaused,
}

public enum ContextReason
{
    None,
    GlobalPause,
    PerAppSkip,
    Elevated,
    Fullscreen,
    ScreenReader,
    PerAppHintsOnly,
    Terminal,
    RemoteDesktop,
    Ime,
    StickyOrFilterKeys,
    SafeProfile,
}

public readonly record struct ContextInput(
    bool Paused,
    UserProfile Profile,
    AppMode? AppMode,
    bool AutoPauseForScreenReader,
    bool IsTerminal,
    bool IsRemoteOrVm,
    bool ImeActive,
    bool StickyOrFilterKeys,
    bool ElevatedAboveSelf,
    bool FullscreenCover,
    bool ScreenReaderRunning);

public readonly record struct ContextDecision(ContextAction Action, ContextReason Reason, bool AllowExplicitTrigger);

public static class ContextPolicy
{
    public static ContextDecision UnknownContext { get; } =
        new(ContextAction.PassPlainKeys, ContextReason.None, false);

    public static ContextDecision Evaluate(in ContextInput input)
    {
        if (input.Paused)
        {
            return AutoPaused(ContextReason.GlobalPause);
        }

        if (input.AppMode == AppMode.Skip)
        {
            return AutoPaused(ContextReason.PerAppSkip);
        }

        if (input.ElevatedAboveSelf)
        {
            return AutoPaused(ContextReason.Elevated);
        }

        if (input.FullscreenCover)
        {
            return AutoPaused(ContextReason.Fullscreen);
        }

        if (input.ScreenReaderRunning && input.AutoPauseForScreenReader)
        {
            return AutoPaused(ContextReason.ScreenReader);
        }

        if (input.AppMode == AppMode.HintsOnly)
        {
            return new ContextDecision(ContextAction.PassPlainKeys, ContextReason.PerAppHintsOnly, true);
        }

        if (input.AppMode == AppMode.Full)
        {
            return new ContextDecision(ContextAction.AllowAll, ContextReason.None, true);
        }

        if (input.IsTerminal)
        {
            return PassPlainKeys(ContextReason.Terminal);
        }

        if (input.IsRemoteOrVm)
        {
            return PassPlainKeys(ContextReason.RemoteDesktop);
        }

        if (input.ImeActive)
        {
            return PassPlainKeys(ContextReason.Ime);
        }

        if (input.StickyOrFilterKeys)
        {
            return PassPlainKeys(ContextReason.StickyOrFilterKeys);
        }

        if (input.Profile == UserProfile.Safe)
        {
            return PassPlainKeys(ContextReason.SafeProfile);
        }

        return new ContextDecision(ContextAction.AllowAll, ContextReason.None, true);
    }

    private static ContextDecision AutoPaused(ContextReason reason) =>
        new(ContextAction.AutoPaused, reason, false);

    private static ContextDecision PassPlainKeys(ContextReason reason) =>
        new(ContextAction.PassPlainKeys, reason, true);
}
