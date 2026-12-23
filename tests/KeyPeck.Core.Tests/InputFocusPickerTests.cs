using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class InputFocusPickerTests
{
    [Fact]
    public void Choose_ReturnsMinusOne_WhenNoCandidates()
    {
        Assert.Equal(-1, InputFocusPicker.Choose(Array.Empty<InputFocusCandidate>()));
    }

    [Fact]
    public void Choose_PrefersLowerControlTypeOrder_BeforePosition()
    {
        var candidates = new[]
        {
            new InputFocusCandidate(2, 0, 0, 100, 20),
            new InputFocusCandidate(0, 500, 500, 100, 20),
            new InputFocusCandidate(1, 10, 10, 100, 20),
        };

        Assert.Equal(1, InputFocusPicker.Choose(candidates));
    }

    [Fact]
    public void Choose_WithinSameType_PicksTopRowThenLeftColumn()
    {
        var candidates = new[]
        {
            new InputFocusCandidate(0, 100, 10, 100, 20),
            new InputFocusCandidate(0, 50, 500, 100, 20),
            new InputFocusCandidate(0, 50, 100, 100, 20),
        };

        Assert.Equal(2, InputFocusPicker.Choose(candidates));
    }

    [Fact]
    public void Choose_HandlesNegativeCoordinates()
    {
        var candidates = new[]
        {
            new InputFocusCandidate(0, -100, -200, 80, 20),
            new InputFocusCandidate(0, -500, 50, 80, 20),
            new InputFocusCandidate(0, -500, -800, 80, 20),
        };

        Assert.Equal(2, InputFocusPicker.Choose(candidates));
    }

    [Fact]
    public void Choose_DoesNotLetWideScreenXReOrderRows()
    {
        var candidates = new[]
        {
            new InputFocusCandidate(0, 1, 0, 100, 20),
            new InputFocusCandidate(0, 0, 19000, 100, 20),
            new InputFocusCandidate(0, 214748, 19000, 100, 20),
        };

        Assert.Equal(1, InputFocusPicker.Choose(candidates));
    }
}
