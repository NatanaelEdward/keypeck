using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class TrayPresentationTests
{
    [Fact]
    public void PausedTip_IsExact()
    {
        Assert.Equal("KeyPeck - paused (Ctrl+Alt+F12)", TrayPresentation.PausedTip);
    }

    [Theory]
    [InlineData("Shift+F, Alt+;")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildTip_Paused_ReturnsPausedTip(string? summary)
    {
        Assert.Equal("KeyPeck - paused (Ctrl+Alt+F12)", TrayPresentation.BuildTip(true, summary));
        Assert.Equal(TrayPresentation.PausedTip, TrayPresentation.BuildTip(true, summary));
    }

    [Theory]
    [InlineData("Shift+F, Alt+;", "KeyPeck - Shift+F, Alt+;")]
    [InlineData("  Shift+F  ", "KeyPeck - Shift+F")]
    [InlineData("Alt+;", "KeyPeck - Alt+;")]
    public void BuildTip_ActiveWithSummary_FormatsTrimmedSummary(string summary, string expected)
    {
        Assert.Equal(expected, TrayPresentation.BuildTip(false, summary));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildTip_ActiveWithoutSummary_UsesFallback(string? summary)
    {
        Assert.Equal("KeyPeck - Shift+F hints", TrayPresentation.BuildTip(false, summary));
    }
}
