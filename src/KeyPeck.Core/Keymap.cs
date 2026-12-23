namespace KeyPeck.Core;

public enum TriggerKind
{
    None,
    ShiftF,
    AltSemicolon,
    Custom,
}

public sealed class Keymap
{
    private const int KeyCount = 256;
    private static readonly int GlobalActionCount = Enum.GetValues<GlobalAction>().Length;

    private readonly IKeyboardLayout _layout;
    private readonly TriggerEntry[] _triggers;
    private readonly ResolvedBinding?[] _actions;
    private readonly ResolvedBinding? _focusStart;
    private readonly ResolvedBinding? _focusEnd;
    private readonly ResolvedBinding? _gridKey;
    private readonly char[] _labels = new char[KeyCount];

    static Keymap()
    {
        UsDefault = new Keymap(new AppSettings(), UsKeyboardLayout.Instance);
    }

    public static Keymap UsDefault { get; }

    public Keymap(AppSettings settings, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        ProducesLatinLetters = layout.ProducesLatinLetters;

        _actions = new ResolvedBinding?[GlobalActionCount];
        _actions[(int)GlobalAction.ScrollDown] = ResolveChord(ModifierKeys.None, "j", layout, fallbackLayout);
        _actions[(int)GlobalAction.ScrollUp] = ResolveChord(ModifierKeys.None, "k", layout, fallbackLayout);
        _actions[(int)GlobalAction.ScrollCenteredDown] = ResolveChord(ModifierKeys.Alt, "j", layout, fallbackLayout);
        _actions[(int)GlobalAction.ScrollCenteredUp] = ResolveChord(ModifierKeys.Alt, "k", layout, fallbackLayout);
        _actions[(int)GlobalAction.GoBack] = ResolveChord(ModifierKeys.Shift, "h", layout, fallbackLayout);
        _actions[(int)GlobalAction.GoForward] = ResolveChord(ModifierKeys.Shift, "l", layout, fallbackLayout);
        _actions[(int)GlobalAction.Pause] = ResolveChord(
            ModifierKeys.Ctrl | ModifierKeys.Alt,
            "F12",
            layout,
            fallbackLayout);
        _focusStart = ResolveChord(ModifierKeys.None, "g", layout, fallbackLayout);
        if (_focusStart is { } focusStart)
        {
            ShortcutStateMachine.PrepareReplayTable(focusStart.VirtualKey);
        }

        _focusEnd = ResolveChord(ModifierKeys.None, "i", layout, fallbackLayout);
        _gridKey = ResolveChord(ModifierKeys.None, ";", layout, fallbackLayout);

        _triggers = ResolveTriggers(settings, layout, fallbackLayout);
        for (var virtualKey = 0; virtualKey < KeyCount; virtualKey++)
        {
            if (KeyResolver.TryGetLabelCharacter(virtualKey, layout, fallbackLayout, out var label))
            {
                _labels[virtualKey] = label;
            }
        }
    }

    public bool ProducesLatinLetters { get; }

    public IKeyboardLayout Layout => _layout;

    public bool TryMatchTrigger(int virtualKey, ModifierKeys modifiers, out TriggerKind kind, out bool guarded)
    {
        var triggers = _triggers;
        for (var i = 0; i < triggers.Length; i++)
        {
            var trigger = triggers[i];
            if (trigger.VirtualKey == virtualKey && trigger.RequiredModifiers == modifiers)
            {
                kind = trigger.Kind;
                guarded = trigger.Guarded;
                return true;
            }
        }

        kind = TriggerKind.None;
        guarded = false;
        return false;
    }

    public bool MatchesGridKey(int virtualKey, ModifierKeys modifiers) =>
        Matches(_gridKey, virtualKey, modifiers);

    public bool MatchesGlobalAction(GlobalAction action, int virtualKey, ModifierKeys modifiers)
    {
        var index = (int)action;
        if ((uint)index >= (uint)_actions.Length)
        {
            return false;
        }

        return Matches(_actions[index], virtualKey, modifiers);
    }

    public bool MatchesFocusStart(int virtualKey, ModifierKeys modifiers) =>
        Matches(_focusStart, virtualKey, modifiers);

    public bool MatchesFocusEnd(int virtualKey, ModifierKeys modifiers) =>
        Matches(_focusEnd, virtualKey, modifiers);

    public bool TryGetLabelCharacter(int virtualKey, out char labelCharacter)
    {
        if ((uint)virtualKey < KeyCount && _labels[virtualKey] != '\0')
        {
            labelCharacter = _labels[virtualKey];
            return true;
        }

        labelCharacter = '\0';
        return false;
    }

    public bool MatchesNudgeKey(int virtualKey, ModifierKeys modifiers, out NudgeDirection direction)
    {
        direction = default;
        if ((modifiers & (ModifierKeys.Ctrl | ModifierKeys.Win | ModifierKeys.AltGr)) != 0)
        {
            return false;
        }

        switch (virtualKey)
        {
            case VirtualKeys.Left:
                direction = NudgeDirection.Left;
                return true;
            case VirtualKeys.Right:
                direction = NudgeDirection.Right;
                return true;
            case VirtualKeys.Up:
                direction = NudgeDirection.Up;
                return true;
            case VirtualKeys.Down:
                direction = NudgeDirection.Down;
                return true;
        }

        if ((uint)virtualKey >= KeyCount)
        {
            return false;
        }

        switch (_labels[virtualKey])
        {
            case 'h':
                direction = NudgeDirection.Left;
                return true;
            case 'j':
                direction = NudgeDirection.Down;
                return true;
            case 'k':
                direction = NudgeDirection.Up;
                return true;
            case 'l':
                direction = NudgeDirection.Right;
                return true;
            default:
                return false;
        }
    }

    private static bool Matches(ResolvedBinding? binding, int virtualKey, ModifierKeys modifiers) =>
        binding is { } resolved
        && resolved.VirtualKey == virtualKey
        && resolved.RequiredModifiers == modifiers;

    private static ResolvedBinding? ResolveChord(
        ModifierKeys modifiers,
        string key,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout) =>
        KeyResolver.Resolve(new KeyChord(modifiers, key), layout, fallbackLayout);

    private static TriggerEntry[] ResolveTriggers(
        AppSettings settings,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout)
    {
        var bindings = settings.GetTriggerBindings();
        var triggers = new List<TriggerEntry>(bindings.Count);
        var index = 0;

        if (settings.UseShiftF && index < bindings.Count)
        {
            AddTrigger(bindings[index++], TriggerKind.ShiftF, layout, fallbackLayout, triggers);
        }

        if (settings.UseAltSemicolon && index < bindings.Count)
        {
            AddTrigger(bindings[index++], TriggerKind.AltSemicolon, layout, fallbackLayout, triggers);
        }

        for (; index < bindings.Count; index++)
        {
            AddTrigger(bindings[index], TriggerKind.Custom, layout, fallbackLayout, triggers);
        }

        return triggers.ToArray();
    }

    private static void AddTrigger(
        TriggerBinding binding,
        TriggerKind kind,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout,
        List<TriggerEntry> triggers)
    {
        if (!KeyChordParser.TryParse(binding.Chord, out var chord))
        {
            return;
        }

        if (KeyResolver.Resolve(chord, layout, fallbackLayout) is not { } resolved)
        {
            return;
        }

        triggers.Add(new TriggerEntry(
            resolved.VirtualKey,
            resolved.RequiredModifiers,
            kind,
            binding.Guarded));
    }

    private readonly record struct TriggerEntry(
        int VirtualKey,
        ModifierKeys RequiredModifiers,
        TriggerKind Kind,
        bool Guarded);
}
