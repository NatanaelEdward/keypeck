using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ProcessNameCachePolicyTests
{
    private const long StartTicks = 638_000_000_000_000_000;
    private const long Now = 1_000_000;

    [Fact]
    public void IsHit_SameStartTime_ReturnsCachedNameBeyondTtl()
    {
        var entry = new ProcessNameCacheEntry("notepad", StartTicks, Now - 120_000);

        Assert.True(ProcessNameCachePolicy.IsHit(entry, StartTicks, Now));
    }

    [Fact]
    public void IsHit_DifferentStartTime_TreatsPidAsReusedEvenWhenFresh()
    {
        var entry = new ProcessNameCacheEntry("notepad", StartTicks, Now);

        Assert.False(ProcessNameCachePolicy.IsHit(entry, StartTicks + 1, Now));
    }

    [Fact]
    public void IsHit_MissingStartTime_UsesFallbackTtl()
    {
        var fresh = new ProcessNameCacheEntry("notepad", null, Now - 29_999);
        var stale = new ProcessNameCacheEntry("notepad", null, Now - 30_000);

        Assert.True(ProcessNameCachePolicy.IsHit(fresh, null, Now));
        Assert.False(ProcessNameCachePolicy.IsHit(stale, null, Now));
    }

    [Fact]
    public void IsHit_StartTimeUnavailableForLookup_FallsBackToTtl()
    {
        var fresh = new ProcessNameCacheEntry("notepad", StartTicks, Now - 1_000);
        var stale = new ProcessNameCacheEntry("notepad", StartTicks, Now - 30_001);

        Assert.True(ProcessNameCachePolicy.IsHit(fresh, null, Now));
        Assert.False(ProcessNameCachePolicy.IsHit(stale, null, Now));
    }
}
