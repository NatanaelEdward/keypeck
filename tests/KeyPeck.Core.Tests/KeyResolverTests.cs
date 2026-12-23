using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class KeyResolverTests
{
    [Theory]
    [InlineData('a', 0x41, false)]
    [InlineData('z', 0x5A, false)]
    [InlineData('A', 0x41, true)]
    [InlineData('1', 0x31, false)]
    [InlineData('0', 0x30, false)]
    [InlineData('!', 0x31, true)]
    [InlineData(';', 0xBA, false)]
    [InlineData(':', 0xBA, true)]
    [InlineData('[', 0xDB, false)]
    [InlineData('{', 0xDB, true)]
    [InlineData('\\', 0xDC, false)]
    [InlineData('|', 0xDC, true)]
    [InlineData('\'', 0xDE, false)]
    [InlineData('"', 0xDE, true)]
    [InlineData(',', 0xBC, false)]
    [InlineData('<', 0xBC, true)]
    [InlineData('.', 0xBE, false)]
    [InlineData('>', 0xBE, true)]
    [InlineData('/', 0xBF, false)]
    [InlineData('?', 0xBF, true)]
    [InlineData('`', 0xC0, false)]
    [InlineData('~', 0xC0, true)]
    [InlineData('-', 0xBD, false)]
    [InlineData('_', 0xBD, true)]
    [InlineData('=', 0xBB, false)]
    [InlineData('+', 0xBB, true)]
    [InlineData(' ', 0x20, false)]
    public void UsKeyboardLayout_ResolvesCharacters(char character, int virtualKey, bool requiresShift)
    {
        Assert.True(UsKeyboardLayout.Instance.TryResolveCharacter(character, out var vk, out var shift));
        Assert.Equal(virtualKey, vk);
        Assert.Equal(requiresShift, shift);
    }

    [Fact]
    public void UsKeyboardLayout_InvalidCharacter_Fails()
    {
        Assert.False(UsKeyboardLayout.Instance.TryResolveCharacter('é', out _, out _));
    }

    [Fact]
    public void UsKeyboardLayout_ResolvesNamedKeys_CaseInsensitive()
    {
        var us = UsKeyboardLayout.Instance;
        Assert.True(us.TryResolveNamedKey("F12", out var vk));
        Assert.Equal(0x7B, vk);
        Assert.True(us.TryResolveNamedKey("f1", out vk));
        Assert.Equal(0x70, vk);
        Assert.True(us.TryResolveNamedKey("F24", out vk));
        Assert.Equal(0x87, vk);
        Assert.True(us.TryResolveNamedKey("esc", out vk));
        Assert.Equal(0x1B, vk);
        Assert.True(us.TryResolveNamedKey("Escape", out vk));
        Assert.Equal(0x1B, vk);
        Assert.True(us.TryResolveNamedKey("Enter", out vk));
        Assert.Equal(0x0D, vk);
        Assert.True(us.TryResolveNamedKey("PageDown", out vk));
        Assert.Equal(0x22, vk);
        Assert.True(us.TryResolveNamedKey("Space", out vk));
        Assert.Equal(0x20, vk);
        Assert.True(us.TryResolveNamedKey("Left", out vk));
        Assert.Equal(0x25, vk);
        Assert.False(us.TryResolveNamedKey("F25", out _));
        Assert.False(us.TryResolveNamedKey("Nope", out _));
    }

    [Fact]
    public void UsKeyboardLayout_MapsVirtualKeysToBaseCharacters()
    {
        var us = UsKeyboardLayout.Instance;
        Assert.True(us.TryCharacterFromVirtualKey(0x41, out var c));
        Assert.Equal('a', c);
        Assert.True(us.TryCharacterFromVirtualKey(0x5A, out c));
        Assert.Equal('z', c);
        Assert.True(us.TryCharacterFromVirtualKey(0x31, out c));
        Assert.Equal('1', c);
        Assert.True(us.TryCharacterFromVirtualKey(0xBA, out c));
        Assert.Equal(';', c);
        Assert.True(us.TryCharacterFromVirtualKey(0xBC, out c));
        Assert.Equal(',', c);
        Assert.False(us.TryCharacterFromVirtualKey(0x70, out _));
    }

    [Fact]
    public void Resolve_BuiltInChords_UnderUsLayout()
    {
        var us = TestLayouts.Us;
        Assert.Equal(
            new ResolvedBinding(0x46, ModifierKeys.Shift),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Shift, "F"), us));
        Assert.Equal(
            new ResolvedBinding(0xBA, ModifierKeys.Alt),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Alt, ";"), us));
        Assert.Equal(
            new ResolvedBinding(0x7B, ModifierKeys.Ctrl | ModifierKeys.Alt),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Ctrl | ModifierKeys.Alt, "F12"), us));
    }

    [Fact]
    public void Resolve_UppercaseLetterChord_UsesExplicitShiftOnly()
    {
        var chord = new KeyChord(ModifierKeys.Alt, "J");
        Assert.Equal(new ResolvedBinding(0x4A, ModifierKeys.Alt), KeyResolver.Resolve(chord, TestLayouts.Us));
        Assert.True(KeyResolver.Matches(chord, 0x4A, ModifierKeys.Alt, TestLayouts.Us));
        Assert.False(KeyResolver.Matches(chord, 0x4A, ModifierKeys.Alt | ModifierKeys.Shift, TestLayouts.Us));
    }

    [Fact]
    public void Resolve_GermanSemicolon_RequiresShift()
    {
        var german = TestLayouts.German;
        var altSemicolon = new KeyChord(ModifierKeys.Alt, ";");
        Assert.Equal(
            new ResolvedBinding(0xBC, ModifierKeys.Alt | ModifierKeys.Shift),
            KeyResolver.Resolve(altSemicolon, german));
        Assert.False(KeyResolver.Matches(altSemicolon, 0xBC, ModifierKeys.Alt, german));
        Assert.False(KeyResolver.Matches(altSemicolon, 0x4C, ModifierKeys.Alt | ModifierKeys.Shift, german));
        Assert.True(KeyResolver.Matches(altSemicolon, 0xBC, ModifierKeys.Alt | ModifierKeys.Shift, german));

        var grid = new KeyChord(ModifierKeys.None, ";");
        Assert.Equal(new ResolvedBinding(0xBC, ModifierKeys.Shift), KeyResolver.Resolve(grid, german));
        Assert.False(KeyResolver.Matches(grid, 0xBC, ModifierKeys.None, german));
        Assert.True(KeyResolver.Matches(grid, 0xBC, ModifierKeys.Shift, german));
    }

    [Fact]
    public void Resolve_GermanZAndY_SwapPhysicalKeys()
    {
        Assert.Equal(
            new ResolvedBinding(0x59, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "z"), TestLayouts.German));
        Assert.Equal(
            new ResolvedBinding(0x5A, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "y"), TestLayouts.German));
    }

    [Fact]
    public void Resolve_Azerty_A_MapsToQwertyQKey()
    {
        var azerty = TestLayouts.Azerty;
        Assert.Equal(
            new ResolvedBinding(0x51, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "a"), azerty));
        Assert.Equal(
            new ResolvedBinding(0x41, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "q"), azerty));
        Assert.True(KeyResolver.Matches(new KeyChord(ModifierKeys.None, "a"), 0x51, ModifierKeys.None, azerty));
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.None, "a"), 0x41, ModifierKeys.None, azerty));
    }

    [Fact]
    public void Resolve_Russian_FallsBackToUsLayout()
    {
        var russian = TestLayouts.Russian;
        var us = TestLayouts.Us;
        Assert.False(russian.ProducesLatinLetters);
        Assert.Equal(
            new ResolvedBinding(0x46, ModifierKeys.Shift),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Shift, "F"), russian, us));
        Assert.Equal(
            new ResolvedBinding(0xBA, ModifierKeys.Alt),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Alt, ";"), russian, us));
        Assert.Equal(
            new ResolvedBinding(0x47, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "g"), russian, us));
        Assert.Null(KeyResolver.Resolve(new KeyChord(ModifierKeys.None, "a"), russian));
        Assert.Null(KeyResolver.Resolve(new KeyChord(ModifierKeys.Alt, ";"), russian));
    }

    [Fact]
    public void Resolve_RussianShiftedSemicolon_AllSingleCharactersPreferUsFallback()
    {
        var russian = TestLayouts.RussianShiftedSemicolon;
        Assert.False(russian.ProducesLatinLetters);
        Assert.True(russian.TryResolveCharacter(';', out var activeVirtualKey, out var activeShift));
        Assert.NotEqual(0xBA, activeVirtualKey);
        Assert.True(activeShift);

        Assert.Equal(
            new ResolvedBinding(0xBA, ModifierKeys.None),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.None, ";"), russian, TestLayouts.Us));
        Assert.Equal(
            new ResolvedBinding(0xBA, ModifierKeys.Alt),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Alt, ";"), russian, TestLayouts.Us));
        Assert.False(KeyResolver.Matches(
            new KeyChord(ModifierKeys.Alt, ";"),
            activeVirtualKey,
            ModifierKeys.Alt | ModifierKeys.Shift,
            russian,
            TestLayouts.Us));
        Assert.True(KeyResolver.Matches(
            new KeyChord(ModifierKeys.Alt, ";"),
            0xBA,
            ModifierKeys.Alt,
            russian,
            TestLayouts.Us));
        Assert.Equal(
            new ResolvedBinding(0x46, ModifierKeys.Shift),
            KeyResolver.Resolve(new KeyChord(ModifierKeys.Shift, "F"), russian, TestLayouts.Us));
        Assert.True(KeyResolver.TryGetLabelCharacter(0x48, russian, TestLayouts.Us, out var label));
        Assert.Equal('h', label);
    }

    [Fact]
    public void Matches_AltGr_DoesNotMatchAltOrCtrl()
    {
        var us = TestLayouts.Us;
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.Alt, ";"), 0xBA, ModifierKeys.AltGr, us));
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.Alt, "j"), 0x4A, ModifierKeys.AltGr, us));
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.Ctrl, "j"), 0x4A, ModifierKeys.AltGr, us));
        Assert.False(KeyResolver.Matches(
            new KeyChord(ModifierKeys.Ctrl | ModifierKeys.Alt, "F12"),
            0x7B,
            ModifierKeys.AltGr,
            us));
        Assert.False(KeyResolver.Matches(
            new KeyChord(ModifierKeys.Ctrl, "a"),
            0x41,
            ModifierKeys.Ctrl | ModifierKeys.AltGr,
            us));
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.Alt, ";"), 0xBA, ModifierKeys.Ctrl | ModifierKeys.Alt, us));
        Assert.False(KeyResolver.Matches(new KeyChord(ModifierKeys.Alt, ";"), 0x4C, ModifierKeys.Alt, us));
        Assert.True(KeyResolver.Matches(new KeyChord(ModifierKeys.Alt, ";"), 0xBA, ModifierKeys.Alt, us));
    }

    [Fact]
    public void Labels_MapThroughActiveLayout()
    {
        Assert.True(KeyResolver.TryGetLabelCharacter(0x41, TestLayouts.Us, null, out var c));
        Assert.Equal('a', c);
        Assert.True(KeyResolver.TryGetLabelCharacter(0x59, TestLayouts.German, null, out c));
        Assert.Equal('z', c);
        Assert.True(KeyResolver.TryGetLabelCharacter(0x5A, TestLayouts.German, null, out c));
        Assert.Equal('y', c);
        Assert.True(KeyResolver.TryGetLabelCharacter(0x51, TestLayouts.Azerty, null, out c));
        Assert.Equal('a', c);
        Assert.True(KeyResolver.TryGetLabelCharacter(0x41, TestLayouts.Azerty, null, out c));
        Assert.Equal('q', c);
        Assert.False(KeyResolver.TryGetLabelCharacter(0x31, TestLayouts.Us, null, out _));
        Assert.False(KeyResolver.TryGetLabelCharacter(0x7B, TestLayouts.Us, null, out _));
    }

    [Fact]
    public void Labels_Russian_FallBackToUsPhysicalPositions()
    {
        Assert.True(KeyResolver.TryGetLabelCharacter(0x48, TestLayouts.Russian, TestLayouts.Us, out var c));
        Assert.Equal('h', c);
        Assert.True(KeyResolver.TryGetLabelCharacter(0x48, TestLayouts.Russian, null, out c));
        Assert.Equal('h', c);
        Assert.True(KeyResolver.TryMatchLabel('h', 0x48, TestLayouts.Russian, TestLayouts.Us));
        Assert.True(KeyResolver.TryMatchLabel('h', 0x48, TestLayouts.Russian));
        Assert.False(KeyResolver.TryMatchLabel('h', 0x4A, TestLayouts.Russian, TestLayouts.Us));
    }

    [Fact]
    public void TryMatchLabel_UsesActiveLayoutAndIgnoresCase()
    {
        Assert.True(KeyResolver.TryMatchLabel('z', 0x59, TestLayouts.German, null));
        Assert.False(KeyResolver.TryMatchLabel('z', 0x5A, TestLayouts.German, null));
        Assert.True(KeyResolver.TryMatchLabel('a', 0x51, TestLayouts.Azerty, null));
        Assert.False(KeyResolver.TryMatchLabel('a', 0x41, TestLayouts.Azerty, null));
        Assert.True(KeyResolver.TryMatchLabel('H', 0x48, TestLayouts.Us, null));
        Assert.False(KeyResolver.TryMatchLabel('1', 0x31, TestLayouts.Us, null));
    }

    [Fact]
    public void LabelMatching_IgnoresShiftRequirementAndModifiers()
    {
        var shiftedA = new FakeLayout(
            producesLatinLetters: true,
            new Dictionary<char, (int Vk, bool Shift)> { ['a'] = (0x41, true), ['A'] = (0x41, true) },
            new Dictionary<int, char> { [0x41] = 'a' });

        Assert.True(KeyResolver.TryMatchLabel('a', 0x41, shiftedA));
        Assert.True(KeyResolver.TryGetLabelCharacter(0x41, shiftedA, null, out var c));
        Assert.Equal('a', c);

        var chord = new KeyChord(ModifierKeys.None, "a");
        Assert.False(KeyResolver.Matches(chord, 0x41, ModifierKeys.None, shiftedA));
        Assert.True(KeyResolver.Matches(chord, 0x41, ModifierKeys.Shift, shiftedA));
    }
}

internal sealed class FakeLayout : IKeyboardLayout
{
    private readonly Dictionary<char, (int Vk, bool Shift)> _chars;
    private readonly Dictionary<int, char> _vkChars;

    public FakeLayout(
        bool producesLatinLetters,
        Dictionary<char, (int Vk, bool Shift)> chars,
        Dictionary<int, char> vkChars)
    {
        ProducesLatinLetters = producesLatinLetters;
        _chars = chars;
        _vkChars = vkChars;
    }

    public bool ProducesLatinLetters { get; }

    public bool TryResolveCharacter(char character, out int virtualKey, out bool requiresShift)
    {
        if (_chars.TryGetValue(character, out var entry))
        {
            virtualKey = entry.Vk;
            requiresShift = entry.Shift;
            return true;
        }

        virtualKey = 0;
        requiresShift = false;
        return false;
    }

    public bool TryResolveNamedKey(string name, out int virtualKey) =>
        TestNamedKeys.TryGet(name, out virtualKey);

    public bool TryCharacterFromVirtualKey(int virtualKey, out char character) =>
        _vkChars.TryGetValue(virtualKey, out character);
}

internal static class TestNamedKeys
{
    private static readonly Dictionary<string, int> Map = Create();

    public static bool TryGet(string name, out int virtualKey) => Map.TryGetValue(name, out virtualKey);

    private static Dictionary<string, int> Create()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i <= 24; i++)
        {
            map["F" + i] = 0x6F + i;
        }

        map["Space"] = 0x20;
        map["Tab"] = 0x09;
        map["Enter"] = 0x0D;
        map["Esc"] = 0x1B;
        map["Escape"] = 0x1B;
        map["Backspace"] = 0x08;
        map["Left"] = 0x25;
        map["Right"] = 0x27;
        map["Up"] = 0x26;
        map["Down"] = 0x28;
        map["Home"] = 0x24;
        map["End"] = 0x23;
        map["PageUp"] = 0x21;
        map["PageDown"] = 0x22;
        map["Insert"] = 0x2D;
        map["Delete"] = 0x2E;
        return map;
    }
}

internal static class TestLayouts
{
    public static IKeyboardLayout Us { get; } = CreateUs();
    public static IKeyboardLayout German { get; } = CreateGerman();
    public static IKeyboardLayout Azerty { get; } = CreateAzerty();
    public static IKeyboardLayout Russian { get; } = CreateRussian();
    public static IKeyboardLayout RussianShiftedSemicolon { get; } = CreateRussianShiftedSemicolon();

    private static Dictionary<char, (int Vk, bool Shift)> CreateUsChars()
    {
        var map = new Dictionary<char, (int Vk, bool Shift)>();
        for (var c = 'a'; c <= 'z'; c++)
        {
            map[c] = (0x41 + (c - 'a'), false);
            map[char.ToUpperInvariant(c)] = (0x41 + (c - 'a'), true);
        }

        for (var c = '0'; c <= '9'; c++)
        {
            map[c] = (0x30 + (c - '0'), false);
        }

        map['!'] = (0x31, true);
        map['@'] = (0x32, true);
        map['#'] = (0x33, true);
        map['$'] = (0x34, true);
        map['%'] = (0x35, true);
        map['^'] = (0x36, true);
        map['&'] = (0x37, true);
        map['*'] = (0x38, true);
        map['('] = (0x39, true);
        map[')'] = (0x30, true);
        map['-'] = (0xBD, false);
        map['_'] = (0xBD, true);
        map['='] = (0xBB, false);
        map['+'] = (0xBB, true);
        map['['] = (0xDB, false);
        map['{'] = (0xDB, true);
        map[']'] = (0xDD, false);
        map['}'] = (0xDD, true);
        map['\\'] = (0xDC, false);
        map['|'] = (0xDC, true);
        map[';'] = (0xBA, false);
        map[':'] = (0xBA, true);
        map['\''] = (0xDE, false);
        map['"'] = (0xDE, true);
        map[','] = (0xBC, false);
        map['<'] = (0xBC, true);
        map['.'] = (0xBE, false);
        map['>'] = (0xBE, true);
        map['/'] = (0xBF, false);
        map['?'] = (0xBF, true);
        map['`'] = (0xC0, false);
        map['~'] = (0xC0, true);
        map[' '] = (0x20, false);
        return map;
    }

    private static Dictionary<int, char> CreateVkChars(Dictionary<char, (int Vk, bool Shift)> chars)
    {
        var map = new Dictionary<int, char>();
        foreach (var pair in chars)
        {
            if (!pair.Value.Shift)
            {
                map[pair.Value.Vk] = pair.Key;
            }
        }

        return map;
    }

    private static IKeyboardLayout CreateUs()
    {
        var chars = CreateUsChars();
        return new FakeLayout(true, chars, CreateVkChars(chars));
    }

    private static IKeyboardLayout CreateGerman()
    {
        var chars = CreateUsChars();
        RemoveLetter(chars, 'y', 'Y');
        RemoveLetter(chars, 'z', 'Z');
        chars['z'] = (0x59, false);
        chars['Z'] = (0x59, true);
        chars['y'] = (0x5A, false);
        chars['Y'] = (0x5A, true);

        chars.Remove(';');
        chars.Remove(':');
        chars[';'] = (0xBC, true);
        chars[':'] = (0xBE, true);
        return new FakeLayout(true, chars, CreateVkChars(chars));
    }

    private static IKeyboardLayout CreateAzerty()
    {
        var chars = CreateUsChars();
        RemoveLetter(chars, 'a', 'A');
        RemoveLetter(chars, 'q', 'Q');
        chars['a'] = (0x51, false);
        chars['A'] = (0x51, true);
        chars['q'] = (0x41, false);
        chars['Q'] = (0x41, true);
        return new FakeLayout(true, chars, CreateVkChars(chars));
    }

    private static IKeyboardLayout CreateRussian()
    {
        var vkChars = new Dictionary<int, char>();
        for (var vk = 0x41; vk <= 0x5A; vk++)
        {
            vkChars[vk] = (char)(0x430 + (vk - 0x41));
        }

        return new FakeLayout(false, new Dictionary<char, (int Vk, bool Shift)>(), vkChars);
    }

    private static IKeyboardLayout CreateRussianShiftedSemicolon()
    {
        var vkChars = new Dictionary<int, char>();
        for (var vk = 0x41; vk <= 0x5A; vk++)
        {
            vkChars[vk] = (char)(0x430 + (vk - 0x41));
        }

        // Russian HKL maps ';' to Shift+4; US physical positions must still win via fallback.
        var chars = new Dictionary<char, (int Vk, bool Shift)>
        {
            [';'] = (0x34, true),
        };
        return new FakeLayout(false, chars, vkChars);
    }

    private static void RemoveLetter(Dictionary<char, (int Vk, bool Shift)> chars, char lower, char upper)
    {
        chars.Remove(lower);
        chars.Remove(upper);
    }
}
