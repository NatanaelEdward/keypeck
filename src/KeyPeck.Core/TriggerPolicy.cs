namespace KeyPeck.Core;

public enum TriggerAction
{
    None,
    ShiftF,
    AltSemicolon,
    PauseToggle,
}

public static class TriggerPolicy
{
    private const int VkF = 0x46;
    private const int VkF12 = 0x7B;
    private const int VkSemicolon = 0xBA;

    public static TriggerAction Classify(
        int vkCode,
        bool shift,
        bool ctrl,
        bool alt,
        bool win,
        bool repeat,
        bool paused,
        bool shiftFEnabled,
        bool altSemicolonEnabled)
    {
        if (repeat)
        {
            return TriggerAction.None;
        }

        if (IsPauseHotkey(vkCode, shift, ctrl, alt, win, repeat))
        {
            return TriggerAction.PauseToggle;
        }

        if (paused)
        {
            return TriggerAction.None;
        }

        if (altSemicolonEnabled && vkCode == VkSemicolon && alt && !ctrl && !shift && !win)
        {
            return TriggerAction.AltSemicolon;
        }

        if (shiftFEnabled && vkCode == VkF && shift && !ctrl && !alt && !win)
        {
            return TriggerAction.ShiftF;
        }

        return TriggerAction.None;
    }

    public static bool IsPauseHotkey(int vkCode, bool shift, bool ctrl, bool alt, bool win, bool repeat) =>
        !repeat && vkCode == VkF12 && ctrl && alt && !shift && !win;
}
