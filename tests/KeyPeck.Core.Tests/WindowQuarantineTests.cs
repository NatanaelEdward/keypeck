using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class WindowQuarantineTests
{
    [Fact]
    public void Quarantine_IsTrueUntilTtlBoundary()
    {
        var quarantine = new WindowQuarantine(120000);
        quarantine.Quarantine(0x100, 1000);

        Assert.True(quarantine.IsQuarantined(0x100, 1000));
        Assert.True(quarantine.IsQuarantined(0x100, 120999));
        Assert.False(quarantine.IsQuarantined(0x100, 121000));
        Assert.False(quarantine.IsQuarantined(0x100, 121001));
    }

    [Fact]
    public void UnknownHandle_IsNotQuarantined()
    {
        var quarantine = new WindowQuarantine();

        Assert.False(quarantine.IsQuarantined(0x999, 1000));
    }

    [Fact]
    public void DifferentHandles_AreIndependent()
    {
        var quarantine = new WindowQuarantine(500);
        quarantine.Quarantine(1, 100);

        Assert.True(quarantine.IsQuarantined(1, 100));
        Assert.False(quarantine.IsQuarantined(2, 100));

        quarantine.Quarantine(2, 400);
        Assert.True(quarantine.IsQuarantined(2, 400));
        Assert.False(quarantine.IsQuarantined(1, 600));
        Assert.True(quarantine.IsQuarantined(2, 899));
        Assert.False(quarantine.IsQuarantined(2, 900));
    }

    [Fact]
    public void QuarantineAgain_ExtendsTtl()
    {
        var quarantine = new WindowQuarantine(100);
        quarantine.Quarantine(1, 0);
        quarantine.Quarantine(1, 80);

        Assert.True(quarantine.IsQuarantined(1, 150));
        Assert.False(quarantine.IsQuarantined(1, 180));
    }

    [Fact]
    public void Prune_RemovesExpiredAndKeepsActive()
    {
        var quarantine = new WindowQuarantine(100);
        quarantine.Quarantine(1, 0);
        quarantine.Quarantine(2, 50);

        quarantine.Prune(100);

        Assert.False(quarantine.IsQuarantined(1, 100));
        Assert.True(quarantine.IsQuarantined(2, 100));

        quarantine.Quarantine(1, 150);
        Assert.True(quarantine.IsQuarantined(1, 150));

        quarantine.Prune(150);
        Assert.True(quarantine.IsQuarantined(1, 150));
        Assert.False(quarantine.IsQuarantined(2, 150));

        quarantine.Prune(250);
        Assert.False(quarantine.IsQuarantined(1, 250));
    }

    [Fact]
    public void Prune_OnEmptyQuarantine_DoesNotThrow()
    {
        var quarantine = new WindowQuarantine();

        quarantine.Prune(12345);

        Assert.False(quarantine.IsQuarantined(1, 12345));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void Constructor_RejectsNonPositiveTtl(long ttlMs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WindowQuarantine(ttlMs));
    }
}
