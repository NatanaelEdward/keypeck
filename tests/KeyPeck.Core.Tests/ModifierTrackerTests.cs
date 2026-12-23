using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ModifierTrackerTests
{
    [Fact]
    public void LeftShift_TracksShiftDownAndUp()
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(VirtualKeys.LShift, true);
        Assert.Equal(ModifierKeys.Shift, tracker.Current);

        tracker.OnKey(VirtualKeys.LShift, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Fact]
    public void RightShift_TracksShiftDownAndUp()
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(VirtualKeys.RShift, true);
        Assert.Equal(ModifierKeys.Shift, tracker.Current);

        tracker.OnKey(VirtualKeys.RShift, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Theory]
    [InlineData(VirtualKeys.LCtrl)]
    [InlineData(VirtualKeys.RCtrl)]
    [InlineData(VirtualKeys.Ctrl)]
    public void CtrlKeys_MapToCtrl(int vk)
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(vk, true);
        Assert.Equal(ModifierKeys.Ctrl, tracker.Current);

        tracker.OnKey(vk, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Theory]
    [InlineData(VirtualKeys.LAlt)]
    [InlineData(VirtualKeys.Alt)]
    public void AltKeys_MapToAlt(int vk)
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(vk, true);
        Assert.Equal(ModifierKeys.Alt, tracker.Current);

        tracker.OnKey(vk, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Fact]
    public void RightAltAlone_MapsToAlt()
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(VirtualKeys.RAlt, true);
        Assert.Equal(ModifierKeys.Alt, tracker.Current);

        tracker.OnKey(VirtualKeys.RAlt, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Theory]
    [InlineData(VirtualKeys.LCtrl)]
    [InlineData(VirtualKeys.RCtrl)]
    [InlineData(VirtualKeys.Ctrl)]
    public void RightAltWithCtrl_ReportsAltGrWithoutPlainCtrlOrAlt(int ctrlVk)
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(ctrlVk, true);
        tracker.OnKey(VirtualKeys.RAlt, true);

        Assert.Equal(ModifierKeys.AltGr, tracker.Current);
        Assert.False(tracker.Current.HasFlag(ModifierKeys.Ctrl));
        Assert.False(tracker.Current.HasFlag(ModifierKeys.Alt));
    }

    [Fact]
    public void ReleasingRightAlt_ClearsAltGrAndRestoresCtrl()
    {
        var tracker = new ModifierTracker();
        tracker.OnKey(VirtualKeys.LCtrl, true);
        tracker.OnKey(VirtualKeys.RAlt, true);

        tracker.OnKey(VirtualKeys.RAlt, false);

        Assert.Equal(ModifierKeys.Ctrl, tracker.Current);
    }

    [Fact]
    public void AltGrWithShift_KeepsShift()
    {
        var tracker = new ModifierTracker();
        tracker.OnKey(VirtualKeys.LCtrl, true);
        tracker.OnKey(VirtualKeys.RAlt, true);
        tracker.OnKey(VirtualKeys.LShift, true);

        Assert.Equal(ModifierKeys.AltGr | ModifierKeys.Shift, tracker.Current);
    }

    [Theory]
    [InlineData(VirtualKeys.LWin)]
    [InlineData(VirtualKeys.RWin)]
    public void WinKeys_MapToWin(int vk)
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(vk, true);
        Assert.Equal(ModifierKeys.Win, tracker.Current);

        tracker.OnKey(vk, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Fact]
    public void GenericShift_MapsToShiftAndDoesNotLeakAfterLeftOrRightRelease()
    {
        var tracker = new ModifierTracker();

        tracker.OnKey(VirtualKeys.Shift, true);
        Assert.Equal(ModifierKeys.Shift, tracker.Current);

        tracker.OnKey(VirtualKeys.LShift, true);
        tracker.OnKey(VirtualKeys.LShift, false);
        Assert.Equal(ModifierKeys.Shift, tracker.Current);

        tracker.OnKey(VirtualKeys.RShift, true);
        tracker.OnKey(VirtualKeys.RShift, false);
        Assert.Equal(ModifierKeys.Shift, tracker.Current);

        tracker.OnKey(VirtualKeys.Shift, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);

        tracker.OnKey(VirtualKeys.LShift, true);
        tracker.OnKey(VirtualKeys.LShift, false);
        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Fact]
    public void Reset_ClearsAllModifiers()
    {
        var tracker = new ModifierTracker();
        tracker.OnKey(VirtualKeys.LShift, true);
        tracker.OnKey(VirtualKeys.RCtrl, true);
        tracker.OnKey(VirtualKeys.RAlt, true);
        tracker.OnKey(VirtualKeys.LWin, true);

        tracker.Reset();

        Assert.Equal(ModifierKeys.None, tracker.Current);
    }

    [Fact]
    public void UnrelatedKey_DoesNotChangeCurrent()
    {
        var tracker = new ModifierTracker();
        tracker.OnKey(VirtualKeys.LShift, true);

        tracker.OnKey(VirtualKeys.J, true);
        tracker.OnKey(VirtualKeys.J, false);

        Assert.Equal(ModifierKeys.Shift, tracker.Current);
    }
}
