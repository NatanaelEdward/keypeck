using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class LifecyclePolicyTests
{
    [Fact]
    public void SessionUnlock_IsResume()
    {
        Assert.True(LifecyclePolicy.IsResume(LifecyclePolicy.WmWtsSessionChange, LifecyclePolicy.WtsSessionUnlock));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(0x1L)]
    [InlineData(0x2L)]
    [InlineData(0x7L)]
    [InlineData(0x9L)]
    [InlineData(0x12L)]
    public void OtherSessionChanges_AreNotResume(long wParam)
    {
        Assert.False(LifecyclePolicy.IsResume(LifecyclePolicy.WmWtsSessionChange, wParam));
    }

    [Fact]
    public void AutomaticResume_IsResume()
    {
        Assert.True(LifecyclePolicy.IsResume(LifecyclePolicy.WmPowerBroadcast, LifecyclePolicy.PbtApmResumeAutomatic));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(0x4L)]
    [InlineData(0x7L)]
    [InlineData(0x8L)]
    [InlineData(0x11L)]
    public void OtherPowerEvents_AreNotResume(long wParam)
    {
        Assert.False(LifecyclePolicy.IsResume(LifecyclePolicy.WmPowerBroadcast, wParam));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1920L)]
    public void DisplayChange_IsResume(long wParam)
    {
        Assert.True(LifecyclePolicy.IsResume(LifecyclePolicy.WmDisplayChange, wParam));
    }

    [Theory]
    [InlineData(0x0010, 0L)]
    [InlineData(0x0113, 1L)]
    [InlineData(0x0100, 0x41L)]
    [InlineData(0x007B, 0L)]
    [InlineData(0x02B0, 0x8L)]
    public void UnrelatedMessages_AreNotResume(int msg, long wParam)
    {
        Assert.False(LifecyclePolicy.IsResume(msg, wParam));
    }

    [Fact]
    public void ConstantsMatchWin32Values()
    {
        Assert.Equal(0x007E, LifecyclePolicy.WmDisplayChange);
        Assert.Equal(0x0218, LifecyclePolicy.WmPowerBroadcast);
        Assert.Equal(0x02B1, LifecyclePolicy.WmWtsSessionChange);
        Assert.Equal(0x8, LifecyclePolicy.WtsSessionUnlock);
        Assert.Equal(0x12, LifecyclePolicy.PbtApmResumeAutomatic);
    }
}
