using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class TriggerPolicyTests
{
    private const int VkF = 0x46;
    private const int VkSemicolon = 0xBA;
    private const int VkF12 = 0x7B;

    private static TriggerAction Classify(
        int vk,
        bool shift = false,
        bool ctrl = false,
        bool alt = false,
        bool win = false,
        bool repeat = false,
        bool paused = false,
        bool shiftFEnabled = true,
        bool altSemicolonEnabled = true) =>
        TriggerPolicy.Classify(vk, shift, ctrl, alt, win, repeat, paused, shiftFEnabled, altSemicolonEnabled);

    [Fact]
    public void ShiftF_ReturnsShiftF()
    {
        Assert.Equal(TriggerAction.ShiftF, Classify(VkF, shift: true));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    public void ShiftF_WithOtherModifiers_ReturnsNone(bool ctrl, bool alt, bool win)
    {
        Assert.Equal(TriggerAction.None, Classify(VkF, shift: true, ctrl: ctrl, alt: alt, win: win));
    }

    [Fact]
    public void AltSemicolon_ReturnsAltSemicolon()
    {
        Assert.Equal(TriggerAction.AltSemicolon, Classify(VkSemicolon, alt: true));
    }

    [Fact]
    public void CtrlAltSemicolon_AltGr_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkSemicolon, ctrl: true, alt: true));
    }

    [Fact]
    public void ShiftAltSemicolon_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkSemicolon, shift: true, alt: true));
    }

    [Fact]
    public void CtrlAltF12_ReturnsPauseToggle()
    {
        Assert.Equal(TriggerAction.PauseToggle, Classify(VkF12, ctrl: true, alt: true));
        Assert.True(TriggerPolicy.IsPauseHotkey(VkF12, shift: false, ctrl: true, alt: true, win: false, repeat: false));
        Assert.False(TriggerPolicy.IsPauseHotkey(VkF12, shift: false, ctrl: true, alt: true, win: false, repeat: true));
    }

    [Fact]
    public void CtrlAltShiftF12_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkF12, shift: true, ctrl: true, alt: true));
    }

    [Fact]
    public void DisabledShiftF_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkF, shift: true, shiftFEnabled: false));
    }

    [Fact]
    public void DisabledAltSemicolon_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkSemicolon, alt: true, altSemicolonEnabled: false));
    }

    [Fact]
    public void Paused_BlocksTriggersButNotPauseToggle()
    {
        Assert.Equal(TriggerAction.None, Classify(VkF, shift: true, paused: true));
        Assert.Equal(TriggerAction.None, Classify(VkSemicolon, alt: true, paused: true));
        Assert.Equal(TriggerAction.PauseToggle, Classify(VkF12, ctrl: true, alt: true, paused: true));
    }

    [Theory]
    [InlineData(VkF, true, false, false)]
    [InlineData(VkSemicolon, false, true, false)]
    [InlineData(VkF12, false, true, true)]
    public void Repeat_ReturnsNone(int vk, bool shift, bool alt, bool ctrl)
    {
        Assert.Equal(TriggerAction.None, Classify(vk, shift: shift, ctrl: ctrl, alt: alt, repeat: true));
    }

    [Fact]
    public void PlainF_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkF));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void F12WithWrongModifiers_ReturnsNone(bool shift, bool ctrl, bool win)
    {
        Assert.Equal(TriggerAction.None, Classify(VkF12, shift: shift, ctrl: ctrl, win: win));
    }

    [Fact]
    public void WinAltSemicolon_ReturnsNone()
    {
        Assert.Equal(TriggerAction.None, Classify(VkSemicolon, alt: true, win: true));
    }

    [Fact]
    public void PauseHotkeyPredicate_RequiresCtrlAltWithoutShiftOrWin()
    {
        Assert.True(TriggerPolicy.IsPauseHotkey(VkF12, shift: false, ctrl: true, alt: true, win: false, repeat: false));
        Assert.False(TriggerPolicy.IsPauseHotkey(VkF12, shift: true, ctrl: true, alt: true, win: false, repeat: false));
        Assert.False(TriggerPolicy.IsPauseHotkey(VkF12, shift: false, ctrl: true, alt: true, win: true, repeat: false));
        Assert.False(TriggerPolicy.IsPauseHotkey(VkF12, shift: false, ctrl: true, alt: true, win: false, repeat: true));
    }
}
