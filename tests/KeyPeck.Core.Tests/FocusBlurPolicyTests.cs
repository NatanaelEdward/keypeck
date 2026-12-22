using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class FocusBlurPolicyTests
{
    private const int Group = 50026;
    private const int Pane = 50033;
    private const int TabItem = 50019;
    private const int ListItem = 50007;
    private const int Edit = 50004;
    private const int ComboBox = 50003;
    private const int DataItem = 50029;
    private const int Document = 50030;
    private const int Button = 50000;

    [Fact]
    public void ChooseTarget_PrefersNeutralContainerOverButtons()
    {
        var candidates = new[]
        {
            new FocusCandidate(Button, IsOffscreen: false),
            new FocusCandidate(Group, IsOffscreen: false),
            new FocusCandidate(TabItem, IsOffscreen: false),
        };

        Assert.Equal(1, FocusBlurPolicy.ChooseTarget(candidates));
    }

    [Fact]
    public void ChooseTarget_UsesTabItemWhenNoContainerExists()
    {
        var candidates = new[]
        {
            new FocusCandidate(Button, IsOffscreen: false),
            new FocusCandidate(TabItem, IsOffscreen: false),
            new FocusCandidate(Edit, IsOffscreen: false),
        };

        Assert.Equal(1, FocusBlurPolicy.ChooseTarget(candidates));
    }

    [Fact]
    public void ChooseTarget_SkipsOffscreenAndEditableControls()
    {
        var candidates = new[]
        {
            new FocusCandidate(Group, IsOffscreen: true),
            new FocusCandidate(Edit, IsOffscreen: false),
            new FocusCandidate(ComboBox, IsOffscreen: false),
            new FocusCandidate(DataItem, IsOffscreen: false),
            new FocusCandidate(Document, IsOffscreen: false),
            new FocusCandidate(Pane, IsOffscreen: false),
        };

        Assert.Equal(5, FocusBlurPolicy.ChooseTarget(candidates));
    }

    [Fact]
    public void ChooseTarget_FallsBackToButtonWhenNothingElseIsFocusable()
    {
        var candidates = new[]
        {
            new FocusCandidate(Edit, IsOffscreen: false),
            new FocusCandidate(Button, IsOffscreen: false),
        };

        Assert.Equal(1, FocusBlurPolicy.ChooseTarget(candidates));
    }

    [Fact]
    public void ChooseTarget_ReturnsMinusOneWhenNoSafeTargetExists()
    {
        Assert.Equal(-1, FocusBlurPolicy.ChooseTarget(Array.Empty<FocusCandidate>()));
        Assert.Equal(-1, FocusBlurPolicy.ChooseTarget(new[]
        {
            new FocusCandidate(Edit, IsOffscreen: false),
            new FocusCandidate(Group, IsOffscreen: true),
        }));
    }

    [Fact]
    public void ChooseTarget_PrefersListedOrderOverArrayOrder()
    {
        var candidates = new[]
        {
            new FocusCandidate(ListItem, IsOffscreen: false),
            new FocusCandidate(TabItem, IsOffscreen: false),
            new FocusCandidate(Pane, IsOffscreen: false),
        };

        Assert.Equal(2, FocusBlurPolicy.ChooseTarget(candidates));
    }

    [Fact]
    public void TargetTypeOrder_StartsWithPreferredContainersAndExcludesTextEntry()
    {
        Assert.Equal(Group, FocusBlurPolicy.TargetTypeOrder[0]);
        Assert.Equal(Pane, FocusBlurPolicy.TargetTypeOrder[1]);
        Assert.Equal(TabItem, FocusBlurPolicy.TargetTypeOrder[2]);
        Assert.DoesNotContain(Edit, FocusBlurPolicy.TargetTypeOrder);
        Assert.DoesNotContain(ComboBox, FocusBlurPolicy.TargetTypeOrder);
        Assert.DoesNotContain(DataItem, FocusBlurPolicy.TargetTypeOrder);
        Assert.DoesNotContain(Document, FocusBlurPolicy.TargetTypeOrder);
        Assert.Contains(Button, FocusBlurPolicy.TargetTypeOrder);
        Assert.Equal(FocusBlurPolicy.TargetTypeOrder.Length, FocusBlurPolicy.TargetTypeOrder.Distinct().Count());
    }
}
