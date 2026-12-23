using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ContextPolicyTests
{
    private static ContextInput Input(
        bool paused = false,
        UserProfile profile = UserProfile.Full,
        AppMode? appMode = null,
        bool autoPauseForScreenReader = true,
        bool isTerminal = false,
        bool isRemoteOrVm = false,
        bool imeActive = false,
        bool stickyOrFilterKeys = false,
        bool elevatedAboveSelf = false,
        bool fullscreenCover = false,
        bool screenReaderRunning = false) => new(
            paused,
            profile,
            appMode,
            autoPauseForScreenReader,
            isTerminal,
            isRemoteOrVm,
            imeActive,
            stickyOrFilterKeys,
            elevatedAboveSelf,
            fullscreenCover,
            screenReaderRunning);

    [Fact]
    public void Evaluate_FullProfileNoFlags_AllowsAll()
    {
        var decision = ContextPolicy.Evaluate(Input());
        Assert.Equal(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true), decision);
    }

    [Fact]
    public void Evaluate_SafeProfileNoFlags_PassesPlainKeysAsSafeProfile()
    {
        var decision = ContextPolicy.Evaluate(Input(profile: UserProfile.Safe));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true), decision);
    }

    // --- Global pause ---

    [Fact]
    public void Evaluate_Paused_AutoPausesAsGlobalPause()
    {
        var decision = ContextPolicy.Evaluate(Input(paused: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.GlobalPause, false), decision);
    }

    [Theory]
    [InlineData(AppMode.Full)]
    [InlineData(AppMode.HintsOnly)]
    [InlineData(AppMode.Skip)]
    [InlineData(null)]
    public void Evaluate_Paused_BeatsPerAppModeAndSoftAndHard(AppMode? appMode)
    {
        var decision = ContextPolicy.Evaluate(Input(
            paused: true,
            profile: UserProfile.Safe,
            appMode: appMode,
            isTerminal: true,
            isRemoteOrVm: true,
            imeActive: true,
            stickyOrFilterKeys: true,
            elevatedAboveSelf: true,
            fullscreenCover: true,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.GlobalPause, false), decision);
    }

    // --- Per-app Skip ---

    [Theory]
    [InlineData(UserProfile.Safe)]
    [InlineData(UserProfile.Full)]
    public void Evaluate_PerAppSkip_AutoPausesAsPerAppSkip(UserProfile profile)
    {
        var decision = ContextPolicy.Evaluate(Input(profile: profile, appMode: AppMode.Skip));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false), decision);
    }

    [Fact]
    public void Evaluate_PerAppSkip_BeatsHardAutoPause()
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: AppMode.Skip,
            isTerminal: true,
            elevatedAboveSelf: true,
            fullscreenCover: true,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.PerAppSkip, false), decision);
    }

    // --- Hard auto-pause ---

    [Theory]
    [InlineData(null)]
    [InlineData(AppMode.Full)]
    [InlineData(AppMode.HintsOnly)]
    public void Evaluate_Elevated_AutoPausesAsElevated(AppMode? appMode)
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: appMode,
            profile: UserProfile.Safe,
            elevatedAboveSelf: true,
            isTerminal: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.Elevated, false), decision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppMode.Full)]
    [InlineData(AppMode.HintsOnly)]
    public void Evaluate_Fullscreen_AutoPausesAsFullscreen(AppMode? appMode)
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: appMode,
            fullscreenCover: true,
            isRemoteOrVm: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.Fullscreen, false), decision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppMode.Full)]
    [InlineData(AppMode.HintsOnly)]
    public void Evaluate_ScreenReaderWithAutoPauseOn_AutoPausesAsScreenReader(AppMode? appMode)
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: appMode,
            autoPauseForScreenReader: true,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.AutoPaused, ContextReason.ScreenReader, false), decision);
    }

    [Fact]
    public void Evaluate_HardAutoPauseOrder_ElevatedThenFullscreenThenScreenReader()
    {
        Assert.Equal(ContextReason.Elevated, ContextPolicy.Evaluate(Input(
            elevatedAboveSelf: true, fullscreenCover: true, screenReaderRunning: true)).Reason);
        Assert.Equal(ContextReason.Elevated, ContextPolicy.Evaluate(Input(
            elevatedAboveSelf: true, screenReaderRunning: true)).Reason);
        Assert.Equal(ContextReason.Fullscreen, ContextPolicy.Evaluate(Input(
            fullscreenCover: true, screenReaderRunning: true)).Reason);
    }

    // --- Screen reader running with auto-pause off falls through ---

    [Fact]
    public void Evaluate_ScreenReaderWithAutoPauseOff_NullModeFullProfile_FallsThroughToAllowAll()
    {
        var decision = ContextPolicy.Evaluate(Input(
            autoPauseForScreenReader: false,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true), decision);
    }

    [Fact]
    public void Evaluate_ScreenReaderWithAutoPauseOff_NullModeSafeProfile_FallsThroughToSafeProfile()
    {
        var decision = ContextPolicy.Evaluate(Input(
            profile: UserProfile.Safe,
            autoPauseForScreenReader: false,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.SafeProfile, true), decision);
    }

    [Fact]
    public void Evaluate_ScreenReaderWithAutoPauseOff_ExplicitFull_FallsThroughToAllowAll()
    {
        var decision = ContextPolicy.Evaluate(Input(
            profile: UserProfile.Safe,
            appMode: AppMode.Full,
            autoPauseForScreenReader: false,
            screenReaderRunning: true,
            isTerminal: true));
        Assert.Equal(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true), decision);
    }

    [Fact]
    public void Evaluate_ScreenReaderWithAutoPauseOff_ExplicitHintsOnly_FallsThroughToPerAppHintsOnly()
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: AppMode.HintsOnly,
            autoPauseForScreenReader: false,
            screenReaderRunning: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.PerAppHintsOnly, true), decision);
    }

    [Fact]
    public void Evaluate_ScreenReaderWithAutoPauseOff_NullModeFallsThroughToSoftPassThrough()
    {
        var decision = ContextPolicy.Evaluate(Input(
            autoPauseForScreenReader: false,
            screenReaderRunning: true,
            isTerminal: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.Terminal, true), decision);
    }

    // --- Explicit per-app modes ---

    [Theory]
    [InlineData(UserProfile.Safe)]
    [InlineData(UserProfile.Full)]
    public void Evaluate_ExplicitHintsOnly_PassesPlainKeysAsPerAppHintsOnly(UserProfile profile)
    {
        var decision = ContextPolicy.Evaluate(Input(profile: profile, appMode: AppMode.HintsOnly));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.PerAppHintsOnly, true), decision);
    }

    [Fact]
    public void Evaluate_ExplicitHintsOnly_BeatsSoftPassThrough()
    {
        var decision = ContextPolicy.Evaluate(Input(
            appMode: AppMode.HintsOnly,
            isTerminal: true,
            isRemoteOrVm: true,
            imeActive: true,
            stickyOrFilterKeys: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.PerAppHintsOnly, true), decision);
    }

    [Fact]
    public void Evaluate_ExplicitFull_OverridesSafeProfile()
    {
        var decision = ContextPolicy.Evaluate(Input(
            profile: UserProfile.Safe,
            appMode: AppMode.Full));
        Assert.Equal(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true), decision);
    }

    [Fact]
    public void Evaluate_ExplicitFull_OverridesSoftPassThrough()
    {
        var decision = ContextPolicy.Evaluate(Input(
            profile: UserProfile.Safe,
            appMode: AppMode.Full,
            isTerminal: true,
            isRemoteOrVm: true,
            imeActive: true,
            stickyOrFilterKeys: true));
        Assert.Equal(new ContextDecision(ContextAction.AllowAll, ContextReason.None, true), decision);
    }

    // --- Soft pass-through (null app mode) ---

    [Fact]
    public void Evaluate_NullModeTerminal_PassesPlainKeysAsTerminal()
    {
        var decision = ContextPolicy.Evaluate(Input(isTerminal: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.Terminal, true), decision);
    }

    [Fact]
    public void Evaluate_NullModeRemoteOrVm_PassesPlainKeysAsRemoteDesktop()
    {
        var decision = ContextPolicy.Evaluate(Input(isRemoteOrVm: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.RemoteDesktop, true), decision);
    }

    [Fact]
    public void Evaluate_NullModeIme_PassesPlainKeysAsIme()
    {
        var decision = ContextPolicy.Evaluate(Input(imeActive: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.Ime, true), decision);
    }

    [Fact]
    public void Evaluate_NullModeStickyOrFilter_PassesPlainKeysAsStickyOrFilterKeys()
    {
        var decision = ContextPolicy.Evaluate(Input(stickyOrFilterKeys: true));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, ContextReason.StickyOrFilterKeys, true), decision);
    }

    [Fact]
    public void Evaluate_SoftPassThroughOrder_TerminalRemoteImeSticky()
    {
        Assert.Equal(ContextReason.Terminal, ContextPolicy.Evaluate(Input(
            isTerminal: true, isRemoteOrVm: true, imeActive: true, stickyOrFilterKeys: true)).Reason);
        Assert.Equal(ContextReason.RemoteDesktop, ContextPolicy.Evaluate(Input(
            isRemoteOrVm: true, imeActive: true, stickyOrFilterKeys: true)).Reason);
        Assert.Equal(ContextReason.Ime, ContextPolicy.Evaluate(Input(
            imeActive: true, stickyOrFilterKeys: true)).Reason);
        Assert.Equal(ContextReason.RemoteDesktop, ContextPolicy.Evaluate(Input(
            isRemoteOrVm: true, stickyOrFilterKeys: true)).Reason);
    }

    // --- Soft pass-through comes before SafeProfile ---

    [Theory]
    [InlineData("terminal", ContextReason.Terminal)]
    [InlineData("remote", ContextReason.RemoteDesktop)]
    [InlineData("ime", ContextReason.Ime)]
    [InlineData("sticky", ContextReason.StickyOrFilterKeys)]
    public void Evaluate_SafeProfile_SoftPassThroughBeatsSafeProfile(string softKind, ContextReason expected)
    {
        var decision = ContextPolicy.Evaluate(Input(
            profile: UserProfile.Safe,
            isTerminal: softKind == "terminal",
            isRemoteOrVm: softKind == "remote",
            imeActive: softKind == "ime",
            stickyOrFilterKeys: softKind == "sticky"));
        Assert.Equal(new ContextDecision(ContextAction.PassPlainKeys, expected, true), decision);
    }

    // --- Explicit trigger flag ---

    [Fact]
    public void Evaluate_ExplicitTriggerFlag_TrueForPassAndAllowAndFalseForPaused()
    {
        Assert.True(ContextPolicy.Evaluate(Input()).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(profile: UserProfile.Safe)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(appMode: AppMode.Full)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(appMode: AppMode.HintsOnly)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(isTerminal: true)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(isRemoteOrVm: true)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(imeActive: true)).AllowExplicitTrigger);
        Assert.True(ContextPolicy.Evaluate(Input(stickyOrFilterKeys: true)).AllowExplicitTrigger);

        Assert.False(ContextPolicy.Evaluate(Input(paused: true)).AllowExplicitTrigger);
        Assert.False(ContextPolicy.Evaluate(Input(appMode: AppMode.Skip)).AllowExplicitTrigger);
        Assert.False(ContextPolicy.Evaluate(Input(elevatedAboveSelf: true)).AllowExplicitTrigger);
        Assert.False(ContextPolicy.Evaluate(Input(fullscreenCover: true)).AllowExplicitTrigger);
        Assert.False(ContextPolicy.Evaluate(Input(screenReaderRunning: true)).AllowExplicitTrigger);
    }
}
