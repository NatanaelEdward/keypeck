using VimiumDesktop.Core;

namespace VimiumDesktop.Core.Tests;

public class TypingGuardPolicyTests
{
    [Theory]
    [InlineData(FocusKind.Edit)]
    [InlineData(FocusKind.ComboBox)]
    [InlineData(FocusKind.DataItem)]
    public void ShouldPassThrough_TextEntryKinds_Pass(FocusKind kind)
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(kind, null)));
    }

    [Theory]
    [InlineData(FocusKind.Document)]
    [InlineData(FocusKind.Button)]
    [InlineData(FocusKind.Other)]
    public void ShouldPassThrough_NonTextKinds_DoNotPass(FocusKind kind)
    {
        Assert.False(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(kind, null)));
    }

    [Fact]
    public void ShouldPassThrough_UnknownKind_Passes()
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Unknown, null)));
    }

    [Fact]
    public void ShouldPassThrough_TimedOut_Passes()
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Document, null, TimedOut: true)));
    }

    [Theory]
    [InlineData("Edit")]
    [InlineData("RichEdit20W")]
    [InlineData("Scintilla")]
    [InlineData("WindowsForms10.EDIT.app.0.141b42a_r8_ad1")]
    [InlineData("richedit50w")]
    public void ShouldPassThrough_LegacyEditClass_Passes(string className)
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Other, className)));
    }

    [Theory]
    [InlineData("Chrome_WidgetWin_1")]
    [InlineData("Notepad")]
    [InlineData("")]
    [InlineData(null)]
    public void ShouldPassThrough_NonEditClass_DoesNotPass(string? className)
    {
        Assert.False(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Other, className)));
    }

    [Theory]
    [InlineData("Edit", true)]
    [InlineData("RichEdit", true)]
    [InlineData("RichEdit20A", true)]
    [InlineData("RichEdit20W", true)]
    [InlineData("RichEdit50W", true)]
    [InlineData("Scintilla", true)]
    [InlineData("WindowsForms10.EDIT.app.0.141b42a_r8_ad1", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLegacyEditClass_ClassifiesKnownClasses(string? className, bool expected)
    {
        Assert.Equal(expected, TypingGuardPolicy.IsLegacyEditClass(className));
    }
}
