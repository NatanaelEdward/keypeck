using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class FocusBlurPolicyTests
{
    private const int Group = 50026;
    private const int Pane = 50033;
    private const int TabItem = 50019;
    private const int ListItem = 50007;
    private const int TreeItem = 50024;
    private const int List = 50008;
    private const int Table = 50036;
    private const int Custom = 50025;
    private const int HeaderItem = 50035;
    private const int Button = 50000;
    private const int Hyperlink = 50005;
    private const int MenuItem = 50011;
    private const int CheckBox = 50002;
    private const int RadioButton = 50013;
    private const int SplitButton = 50031;
    private const int Slider = 50015;
    private const int Spinner = 50016;

    [Fact]
    public void TargetTypeOrder_PrefersNeutralContainersThenControlsInExactOrder()
    {
        var expected = new[]
        {
            Group,
            Pane,
            TabItem,
            ListItem,
            TreeItem,
            List,
            Table,
            Custom,
            HeaderItem,
            Button,
            Hyperlink,
            MenuItem,
            CheckBox,
            RadioButton,
            SplitButton,
            Slider,
            Spinner,
        };

        Assert.Equal(expected, FocusBlurPolicy.TargetTypeOrder);
    }
}
