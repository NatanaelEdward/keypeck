namespace KeyPeck.Core;

public static class FocusBlurPolicy
{
    private const int GroupControlTypeId = 50026;
    private const int PaneControlTypeId = 50033;
    private const int TabItemControlTypeId = 50019;
    private const int ListItemControlTypeId = 50007;
    private const int TreeItemControlTypeId = 50024;
    private const int ListControlTypeId = 50008;
    private const int TableControlTypeId = 50036;
    private const int CustomControlTypeId = 50025;
    private const int HeaderItemControlTypeId = 50035;
    private const int ButtonControlTypeId = 50000;
    private const int HyperlinkControlTypeId = 50005;
    private const int MenuItemControlTypeId = 50011;
    private const int CheckBoxControlTypeId = 50002;
    private const int RadioButtonControlTypeId = 50013;
    private const int SliderControlTypeId = 50015;
    private const int SpinnerControlTypeId = 50016;
    private const int SplitButtonControlTypeId = 50031;

    public static readonly int[] TargetTypeOrder =
    {
        GroupControlTypeId,
        PaneControlTypeId,
        TabItemControlTypeId,
        ListItemControlTypeId,
        TreeItemControlTypeId,
        ListControlTypeId,
        TableControlTypeId,
        CustomControlTypeId,
        HeaderItemControlTypeId,
        ButtonControlTypeId,
        HyperlinkControlTypeId,
        MenuItemControlTypeId,
        CheckBoxControlTypeId,
        RadioButtonControlTypeId,
        SplitButtonControlTypeId,
        SliderControlTypeId,
        SpinnerControlTypeId,
    };
}
