using System.Text;

namespace KeyPeck.Core;

public readonly record struct KeyChord(ModifierKeys Modifiers, string Key);

public static class KeyChordParser
{
    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokens = text.Trim().Split('+');
        var modifiers = ModifierKeys.None;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            if (!TryParseModifier(tokens[i], out var modifier) || (modifiers & modifier) != 0)
            {
                return false;
            }

            modifiers |= modifier;
        }

        var keyToken = tokens[^1];
        if (keyToken.Length == 0)
        {
            return false;
        }

        if (keyToken.Length == 1)
        {
            chord = new KeyChord(modifiers, keyToken);
            return true;
        }

        if (NamedKeys.TryGetCanonicalName(keyToken, out var canonical))
        {
            chord = new KeyChord(modifiers, canonical);
            return true;
        }

        return false;
    }

    public static string Format(KeyChord chord)
    {
        var builder = new StringBuilder();
        if ((chord.Modifiers & ModifierKeys.Ctrl) != 0)
        {
            builder.Append("Ctrl+");
        }

        if ((chord.Modifiers & ModifierKeys.Alt) != 0)
        {
            builder.Append("Alt+");
        }

        if ((chord.Modifiers & ModifierKeys.Shift) != 0)
        {
            builder.Append("Shift+");
        }

        if ((chord.Modifiers & ModifierKeys.Win) != 0)
        {
            builder.Append("Win+");
        }

        if (chord.Key is { Length: > 1 } && NamedKeys.TryGetCanonicalName(chord.Key, out var canonical))
        {
            builder.Append(canonical);
        }
        else
        {
            builder.Append(chord.Key);
        }

        return builder.ToString();
    }

    private static bool TryParseModifier(string token, out ModifierKeys modifier)
    {
        if (EqualsIgnoreCase(token, "Ctrl"))
        {
            modifier = ModifierKeys.Ctrl;
            return true;
        }

        if (EqualsIgnoreCase(token, "Alt"))
        {
            modifier = ModifierKeys.Alt;
            return true;
        }

        if (EqualsIgnoreCase(token, "Shift"))
        {
            modifier = ModifierKeys.Shift;
            return true;
        }

        if (EqualsIgnoreCase(token, "Win"))
        {
            modifier = ModifierKeys.Win;
            return true;
        }

        modifier = ModifierKeys.None;
        return false;
    }

    private static bool EqualsIgnoreCase(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

internal static class NamedKeys
{
    private static readonly string[] FunctionKeyNames = CreateFunctionKeyNames();

    public static bool TryGetVirtualKey(string? name, out int virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (TryGetFunctionKeyNumber(name!, out var number))
        {
            virtualKey = 0x70 + number - 1;
            return true;
        }

        if (Eq(name!, "Space"))
        {
            virtualKey = VirtualKeys.Space;
            return true;
        }

        if (Eq(name!, "Tab"))
        {
            virtualKey = VirtualKeys.Tab;
            return true;
        }

        if (Eq(name!, "Enter"))
        {
            virtualKey = VirtualKeys.Return;
            return true;
        }

        if (Eq(name!, "Esc") || Eq(name!, "Escape"))
        {
            virtualKey = VirtualKeys.Escape;
            return true;
        }

        if (Eq(name!, "Backspace"))
        {
            virtualKey = VirtualKeys.Back;
            return true;
        }

        if (Eq(name!, "Left"))
        {
            virtualKey = VirtualKeys.Left;
            return true;
        }

        if (Eq(name!, "Right"))
        {
            virtualKey = VirtualKeys.Right;
            return true;
        }

        if (Eq(name!, "Up"))
        {
            virtualKey = VirtualKeys.Up;
            return true;
        }

        if (Eq(name!, "Down"))
        {
            virtualKey = VirtualKeys.Down;
            return true;
        }

        if (Eq(name!, "Home"))
        {
            virtualKey = 0x24;
            return true;
        }

        if (Eq(name!, "End"))
        {
            virtualKey = 0x23;
            return true;
        }

        if (Eq(name!, "PageUp"))
        {
            virtualKey = 0x21;
            return true;
        }

        if (Eq(name!, "PageDown"))
        {
            virtualKey = 0x22;
            return true;
        }

        if (Eq(name!, "Insert"))
        {
            virtualKey = 0x2D;
            return true;
        }

        if (Eq(name!, "Delete"))
        {
            virtualKey = 0x2E;
            return true;
        }

        return false;
    }

    public static bool TryGetCanonicalName(string? name, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (TryGetFunctionKeyNumber(name!, out var number))
        {
            canonical = FunctionKeyNames[number - 1];
            return true;
        }

        if (Eq(name!, "Space"))
        {
            canonical = "Space";
            return true;
        }

        if (Eq(name!, "Tab"))
        {
            canonical = "Tab";
            return true;
        }

        if (Eq(name!, "Enter"))
        {
            canonical = "Enter";
            return true;
        }

        if (Eq(name!, "Esc") || Eq(name!, "Escape"))
        {
            canonical = "Escape";
            return true;
        }

        if (Eq(name!, "Backspace"))
        {
            canonical = "Backspace";
            return true;
        }

        if (Eq(name!, "Left"))
        {
            canonical = "Left";
            return true;
        }

        if (Eq(name!, "Right"))
        {
            canonical = "Right";
            return true;
        }

        if (Eq(name!, "Up"))
        {
            canonical = "Up";
            return true;
        }

        if (Eq(name!, "Down"))
        {
            canonical = "Down";
            return true;
        }

        if (Eq(name!, "Home"))
        {
            canonical = "Home";
            return true;
        }

        if (Eq(name!, "End"))
        {
            canonical = "End";
            return true;
        }

        if (Eq(name!, "PageUp"))
        {
            canonical = "PageUp";
            return true;
        }

        if (Eq(name!, "PageDown"))
        {
            canonical = "PageDown";
            return true;
        }

        if (Eq(name!, "Insert"))
        {
            canonical = "Insert";
            return true;
        }

        if (Eq(name!, "Delete"))
        {
            canonical = "Delete";
            return true;
        }

        return false;
    }

    private static bool TryGetFunctionKeyNumber(string name, out int number)
    {
        number = 0;
        if (name.Length == 2
            && (name[0] == 'F' || name[0] == 'f')
            && name[1] >= '1'
            && name[1] <= '9')
        {
            number = name[1] - '0';
            return true;
        }

        if (name.Length == 3
            && (name[0] == 'F' || name[0] == 'f')
            && name[1] >= '1'
            && name[1] <= '2'
            && name[2] >= '0'
            && name[2] <= '9')
        {
            var value = (name[1] - '0') * 10 + (name[2] - '0');
            if (value is >= 10 and <= 24)
            {
                number = value;
                return true;
            }
        }

        return false;
    }

    private static string[] CreateFunctionKeyNames()
    {
        var names = new string[24];
        for (var i = 0; i < names.Length; i++)
        {
            names[i] = "F" + (i + 1);
        }

        return names;
    }

    private static bool Eq(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
