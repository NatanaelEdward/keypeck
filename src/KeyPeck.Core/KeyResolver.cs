namespace KeyPeck.Core;

public interface IKeyboardLayout
{
    bool ProducesLatinLetters { get; }

    bool TryResolveCharacter(char character, out int virtualKey, out bool requiresShift);

    bool TryResolveNamedKey(string name, out int virtualKey);

    bool TryCharacterFromVirtualKey(int virtualKey, out char character);
}

public readonly record struct ResolvedBinding(int VirtualKey, ModifierKeys RequiredModifiers);

public static class KeyResolver
{
    public static ResolvedBinding? Resolve(KeyChord chord, IKeyboardLayout layout, IKeyboardLayout? fallbackLayout = null)
    {
        var key = chord.Key;
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (key.Length == 1)
        {
            var target = char.ToLowerInvariant(key[0]);
            var primary = !layout.ProducesLatinLetters && fallbackLayout is not null
                ? fallbackLayout
                : layout;
            var secondary = ReferenceEquals(primary, fallbackLayout) ? layout : fallbackLayout;

            if (primary.TryResolveCharacter(target, out var virtualKey, out var requiresShift)
                || (secondary is not null
                    && !ReferenceEquals(secondary, primary)
                    && secondary.TryResolveCharacter(target, out virtualKey, out requiresShift)))
            {
                var modifiers = chord.Modifiers | (requiresShift ? ModifierKeys.Shift : ModifierKeys.None);
                return new ResolvedBinding(virtualKey, modifiers);
            }

            return null;
        }

        if (layout.TryResolveNamedKey(key, out var namedVirtualKey)
            || (fallbackLayout is not null && fallbackLayout.TryResolveNamedKey(key, out namedVirtualKey)))
        {
            return new ResolvedBinding(namedVirtualKey, chord.Modifiers);
        }

        return null;
    }

    public static bool Matches(
        KeyChord chord,
        int virtualKey,
        ModifierKeys modifiers,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout = null)
    {
        var resolved = Resolve(chord, layout, fallbackLayout);
        return resolved is { } binding
            && binding.VirtualKey == virtualKey
            && binding.RequiredModifiers == modifiers;
    }

    public static bool TryMatchLabel(
        char labelCharacter,
        int virtualKey,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout = null)
    {
        var target = char.ToLowerInvariant(labelCharacter);
        if (target is < 'a' or > 'z')
        {
            return false;
        }

        return TryGetLabelCharacter(virtualKey, layout, fallbackLayout, out var label) && label == target;
    }

    public static bool TryGetLabelCharacter(
        int virtualKey,
        IKeyboardLayout layout,
        IKeyboardLayout? fallbackLayout,
        out char labelCharacter)
    {
        if (layout.ProducesLatinLetters && TryMapLabel(virtualKey, layout, out labelCharacter))
        {
            return true;
        }

        if (fallbackLayout is not null
            && !ReferenceEquals(fallbackLayout, layout)
            && TryMapLabel(virtualKey, fallbackLayout, out labelCharacter))
        {
            return true;
        }

        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            labelCharacter = (char)(virtualKey + 32);
            return true;
        }

        labelCharacter = '\0';
        return false;
    }

    private static bool TryMapLabel(int virtualKey, IKeyboardLayout layout, out char labelCharacter)
    {
        if (layout.TryCharacterFromVirtualKey(virtualKey, out var character))
        {
            character = char.ToLowerInvariant(character);
            if (character is >= 'a' and <= 'z')
            {
                labelCharacter = character;
                return true;
            }
        }

        labelCharacter = '\0';
        return false;
    }
}

public sealed class UsKeyboardLayout : IKeyboardLayout
{
    private UsKeyboardLayout()
    {
    }

    public static UsKeyboardLayout Instance { get; } = new();

    public bool ProducesLatinLetters => true;

    public bool TryResolveCharacter(char character, out int virtualKey, out bool requiresShift)
    {
        requiresShift = false;
        if (character is >= 'a' and <= 'z')
        {
            virtualKey = 0x41 + (character - 'a');
            return true;
        }

        if (character is >= 'A' and <= 'Z')
        {
            virtualKey = 0x41 + (character - 'A');
            requiresShift = true;
            return true;
        }

        if (character is >= '0' and <= '9')
        {
            virtualKey = 0x30 + (character - '0');
            return true;
        }

        switch (character)
        {
            case '!': virtualKey = 0x31; requiresShift = true; return true;
            case '@': virtualKey = 0x32; requiresShift = true; return true;
            case '#': virtualKey = 0x33; requiresShift = true; return true;
            case '$': virtualKey = 0x34; requiresShift = true; return true;
            case '%': virtualKey = 0x35; requiresShift = true; return true;
            case '^': virtualKey = 0x36; requiresShift = true; return true;
            case '&': virtualKey = 0x37; requiresShift = true; return true;
            case '*': virtualKey = 0x38; requiresShift = true; return true;
            case '(': virtualKey = 0x39; requiresShift = true; return true;
            case ')': virtualKey = 0x30; requiresShift = true; return true;
            case '-': virtualKey = 0xBD; return true;
            case '_': virtualKey = 0xBD; requiresShift = true; return true;
            case '=': virtualKey = 0xBB; return true;
            case '+': virtualKey = 0xBB; requiresShift = true; return true;
            case '[': virtualKey = 0xDB; return true;
            case '{': virtualKey = 0xDB; requiresShift = true; return true;
            case ']': virtualKey = 0xDD; return true;
            case '}': virtualKey = 0xDD; requiresShift = true; return true;
            case '\\': virtualKey = 0xDC; return true;
            case '|': virtualKey = 0xDC; requiresShift = true; return true;
            case ';': virtualKey = 0xBA; return true;
            case ':': virtualKey = 0xBA; requiresShift = true; return true;
            case '\'': virtualKey = 0xDE; return true;
            case '"': virtualKey = 0xDE; requiresShift = true; return true;
            case ',': virtualKey = 0xBC; return true;
            case '<': virtualKey = 0xBC; requiresShift = true; return true;
            case '.': virtualKey = 0xBE; return true;
            case '>': virtualKey = 0xBE; requiresShift = true; return true;
            case '/': virtualKey = 0xBF; return true;
            case '?': virtualKey = 0xBF; requiresShift = true; return true;
            case '`': virtualKey = 0xC0; return true;
            case '~': virtualKey = 0xC0; requiresShift = true; return true;
            case ' ': virtualKey = VirtualKeys.Space; return true;
            default: virtualKey = 0; return false;
        }
    }

    public bool TryResolveNamedKey(string name, out int virtualKey) =>
        NamedKeys.TryGetVirtualKey(name, out virtualKey);

    public bool TryCharacterFromVirtualKey(int virtualKey, out char character)
    {
        if (virtualKey is >= 0x41 and <= 0x5A)
        {
            character = (char)(virtualKey + 32);
            return true;
        }

        if (virtualKey is >= 0x30 and <= 0x39)
        {
            character = (char)virtualKey;
            return true;
        }

        switch (virtualKey)
        {
            case 0xBA: character = ';'; return true;
            case 0xBB: character = '='; return true;
            case 0xBC: character = ','; return true;
            case 0xBD: character = '-'; return true;
            case 0xBE: character = '.'; return true;
            case 0xBF: character = '/'; return true;
            case 0xC0: character = '`'; return true;
            case 0xDB: character = '['; return true;
            case 0xDC: character = '\\'; return true;
            case 0xDD: character = ']'; return true;
            case 0xDE: character = '\''; return true;
            case VirtualKeys.Space: character = ' '; return true;
            default: character = '\0'; return false;
        }
    }
}
