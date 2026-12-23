using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class KeyChordTests
{
    [Theory]
    [InlineData("Shift+F", ModifierKeys.Shift, "F")]
    [InlineData("shift+f", ModifierKeys.Shift, "f")]
    [InlineData("Alt+j", ModifierKeys.Alt, "j")]
    [InlineData("Alt+J", ModifierKeys.Alt, "J")]
    [InlineData("Alt+;", ModifierKeys.Alt, ";")]
    [InlineData(";", ModifierKeys.None, ";")]
    [InlineData("j", ModifierKeys.None, "j")]
    [InlineData("Ctrl+Alt+F12", ModifierKeys.Ctrl | ModifierKeys.Alt, "F12")]
    [InlineData("  Ctrl+Alt+Shift+Win+PageDown  ", ModifierKeys.Ctrl | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Win, "PageDown")]
    [InlineData("esc", ModifierKeys.None, "Escape")]
    [InlineData("Escape", ModifierKeys.None, "Escape")]
    [InlineData("Backspace", ModifierKeys.None, "Backspace")]
    [InlineData("f24", ModifierKeys.None, "F24")]
    public void TryParse_Valid_ParsesModifiersAndKey(string text, ModifierKeys modifiers, string key)
    {
        Assert.True(KeyChordParser.TryParse(text, out var chord));
        Assert.Equal(modifiers, chord.Modifiers);
        Assert.Equal(key, chord.Key);
    }

    [Fact]
    public void TryParse_AllNamedKeys()
    {
        var names = new[]
        {
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
            "F13", "F14", "F15", "F16", "F17", "F18", "F19", "F20", "F21", "F22", "F23", "F24",
            "Space", "Tab", "Enter", "Escape", "Backspace", "Left", "Right", "Up", "Down",
            "Home", "End", "PageUp", "PageDown", "Insert", "Delete",
        };
        foreach (var name in names)
        {
            Assert.True(KeyChordParser.TryParse(name.ToLowerInvariant(), out var chord), name);
            Assert.Equal(ModifierKeys.None, chord.Modifiers);
            Assert.Equal(name, chord.Key);
        }

        Assert.True(KeyChordParser.TryParse("Esc", out var esc));
        Assert.Equal("Escape", esc.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("+")]
    [InlineData("Ctrl+")]
    [InlineData("+A")]
    [InlineData("Ctrl++A")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Foo+A")]
    [InlineData("Ctrl+Foo")]
    [InlineData("Ctrl+AB")]
    [InlineData("Ctrl+Alt")]
    [InlineData("F0")]
    [InlineData("F25")]
    [InlineData("F01")]
    [InlineData("Page Up")]
    [InlineData("Ctrl+ ;")]
    [InlineData("Ctrl + A")]
    public void TryParse_Invalid_Rejected(string? text)
    {
        Assert.False(KeyChordParser.TryParse(text, out _));
    }

    [Fact]
    public void Format_CanonicalModifierOrderAndKeyCasing()
    {
        var allModifiers = new KeyChord(
            ModifierKeys.Win | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Ctrl,
            "j");
        Assert.Equal("Ctrl+Alt+Shift+Win+j", KeyChordParser.Format(allModifiers));
        Assert.Equal("Shift+F", KeyChordParser.Format(new KeyChord(ModifierKeys.Shift, "F")));
        Assert.Equal("Alt+;", KeyChordParser.Format(new KeyChord(ModifierKeys.Alt, ";")));
        Assert.Equal("Ctrl+Alt+F12", KeyChordParser.Format(new KeyChord(ModifierKeys.Ctrl | ModifierKeys.Alt, "f12")));
        Assert.Equal("j", KeyChordParser.Format(new KeyChord(ModifierKeys.None, "j")));
    }

    [Theory]
    [InlineData("shift+f")]
    [InlineData("win+alt+ctrl+shift+J")]
    [InlineData("Ctrl+Alt+;")]
    [InlineData("Ctrl+Alt+F12")]
    [InlineData("Escape")]
    public void Format_RoundTrips_ParsedChord(string text)
    {
        Assert.True(KeyChordParser.TryParse(text, out var chord));
        var formatted = KeyChordParser.Format(chord);
        Assert.True(KeyChordParser.TryParse(formatted, out var reparsed));
        Assert.Equal(chord.Modifiers, reparsed.Modifiers);
        Assert.Equal(chord.Key, reparsed.Key);
        Assert.Equal(formatted, KeyChordParser.Format(reparsed));
    }
}
