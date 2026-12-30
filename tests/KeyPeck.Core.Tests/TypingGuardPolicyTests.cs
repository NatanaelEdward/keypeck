using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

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
    public void ShouldPassThrough_EditableDocument_Passes()
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Document, null, EditableDocument: true)));
    }

    [Fact]
    public void ShouldPassThrough_ReadOnlyDocument_DoesNotPass()
    {
        Assert.False(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(FocusKind.Document, null, EditableDocument: false)));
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

    [Fact]
    public void FocusSnapshot_Defaults_ImeAndElevationFalse()
    {
        var snapshot = new FocusSnapshot(FocusKind.Edit, null);
        Assert.False(snapshot.ImeActive);
        Assert.False(snapshot.ElevatedAboveSelf);
    }

    [Theory]
    [InlineData(FocusKind.Document)]
    [InlineData(FocusKind.Button)]
    [InlineData(FocusKind.Other)]
    public void ShouldPassThrough_ImeActive_Passes(FocusKind kind)
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(kind, null, ImeActive: true)));
    }

    [Theory]
    [InlineData(FocusKind.Document)]
    [InlineData(FocusKind.Button)]
    [InlineData(FocusKind.Other)]
    public void ShouldPassThrough_ElevatedAboveSelf_Passes(FocusKind kind)
    {
        Assert.True(TypingGuardPolicy.ShouldPassThrough(new FocusSnapshot(kind, null, ElevatedAboveSelf: true)));
    }

    [Theory]
    [InlineData("Edit")]
    [InlineData("RichEdit20W")]
    [InlineData("RichEditD2DPT")]
    [InlineData("RichEdit60W")]
    [InlineData("_WwG")]
    [InlineData("TEdit")]
    [InlineData("TMemo")]
    [InlineData("TRichEdit")]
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
    [InlineData("RichEditD2DPT", true)]
    [InlineData("RichEdit60W", true)]
    [InlineData("_WwG", true)]
    [InlineData("Scintilla", true)]
    [InlineData("WindowsForms10.EDIT.app.0.141b42a_r8_ad1", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLegacyEditClass_ClassifiesKnownClasses(string? className, bool expected)
    {
        Assert.Equal(expected, TypingGuardPolicy.IsLegacyEditClass(className));
    }

    [Theory]
    [InlineData(FocusKind.Edit, null, false, true)]
    [InlineData(FocusKind.ComboBox, null, false, true)]
    [InlineData(FocusKind.Document, null, true, true)]
    [InlineData(FocusKind.Document, null, false, false)]
    [InlineData(FocusKind.Other, "RichEditD2DPT", false, true)]
    [InlineData(FocusKind.Unknown, "RichEditD2DPT", false, true)]
    [InlineData(FocusKind.DataItem, null, false, false)]
    [InlineData(FocusKind.DataItem, "RichEditD2DPT", false, false)]
    [InlineData(FocusKind.Unknown, null, false, false)]
    [InlineData(FocusKind.Button, null, false, false)]
    public void IsEditableText_OnlyTextEntryFocus(FocusKind kind, string? legacyClass, bool editableDocument, bool expected)
    {
        var snapshot = new FocusSnapshot(kind, legacyClass, EditableDocument: editableDocument);
        Assert.Equal(expected, TypingGuardPolicy.IsEditableText(snapshot));
    }

    [Fact]
    public void IsEditableText_TimedOut_IsFalse()
    {
        Assert.False(TypingGuardPolicy.IsEditableText(new FocusSnapshot(FocusKind.Edit, null, TimedOut: true)));
        Assert.False(TypingGuardPolicy.IsEditableText(new FocusSnapshot(FocusKind.Document, null, TimedOut: true, EditableDocument: true)));
    }

    [Theory]
    [InlineData(FocusKind.Edit, null, false)]
    [InlineData(FocusKind.ComboBox, null, false)]
    [InlineData(FocusKind.Document, null, true)]
    [InlineData(FocusKind.Other, "Edit", false)]
    public void IsEditableText_ImeActive_IsFalse(FocusKind kind, string? legacyClass, bool editableDocument)
    {
        var snapshot = new FocusSnapshot(kind, legacyClass, EditableDocument: editableDocument, ImeActive: true);
        Assert.False(TypingGuardPolicy.IsEditableText(snapshot));
    }

    [Fact]
    public void IsEditableText_ElevatedAboveSelf_IsFalse()
    {
        Assert.False(TypingGuardPolicy.IsEditableText(new FocusSnapshot(FocusKind.Edit, null, ElevatedAboveSelf: true)));
        Assert.False(TypingGuardPolicy.IsEditableText(new FocusSnapshot(FocusKind.Other, "Edit", ElevatedAboveSelf: true)));
    }

    [Theory]
    [InlineData(" Edit ")]
    [InlineData("RICHEDITD2DPT")]
    [InlineData("richedit60w")]
    [InlineData("_wwg")]
    public void IsLegacyEditClass_TrimsAndIgnoresCase(string className)
    {
        Assert.True(TypingGuardPolicy.IsLegacyEditClass(className));
    }

    [Fact]
    public void IsSnapshotFresh_VersionCurrentOldSnapshot_IsAccepted()
    {
        Assert.True(TypingGuardPolicy.IsSnapshotFresh(
            foregroundMatches: true,
            versionMatches: true,
            ageMs: 60_000));
    }

    [Fact]
    public void IsSnapshotFresh_StaleVersionRecentSnapshot_IsAccepted()
    {
        Assert.True(TypingGuardPolicy.IsSnapshotFresh(true, false, 0));
        Assert.True(TypingGuardPolicy.IsSnapshotFresh(true, false, 1500));
    }

    [Fact]
    public void IsSnapshotFresh_StaleVersionOldSnapshot_IsRejected()
    {
        Assert.False(TypingGuardPolicy.IsSnapshotFresh(true, false, 1501));
    }

    [Fact]
    public void IsSnapshotFresh_ForegroundMismatch_IsRejected()
    {
        Assert.False(TypingGuardPolicy.IsSnapshotFresh(false, true, 0));
        Assert.False(TypingGuardPolicy.IsSnapshotFresh(false, false, 0));
    }

    [Fact]
    public void IsSnapshotFresh_CustomMaxAge_UsesBoundary()
    {
        Assert.True(TypingGuardPolicy.IsSnapshotFresh(true, false, 200, maxAgeMs: 200));
        Assert.False(TypingGuardPolicy.IsSnapshotFresh(true, false, 201, maxAgeMs: 200));
    }

    [Fact]
    public void IsSnapshotUsable_LayoutMismatch_IsRejectedEvenWhenVersionCurrent()
    {
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(true, layoutMatches: false, versionMatches: true, ageMs: 0));
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(true, layoutMatches: false, versionMatches: false, ageMs: 0));
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(true, layoutMatches: false, versionMatches: true, ageMs: 60_000));
    }

    [Fact]
    public void IsSnapshotUsable_RequiresForegroundAndLayoutAndFreshness()
    {
        Assert.True(TypingGuardPolicy.IsSnapshotUsable(true, true, true, 60_000));
        Assert.True(TypingGuardPolicy.IsSnapshotUsable(true, true, false, 0));
        Assert.True(TypingGuardPolicy.IsSnapshotUsable(true, true, false, 1500));
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(true, true, false, 1501));
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(false, true, true, 0));
        Assert.True(TypingGuardPolicy.IsSnapshotUsable(true, true, false, 200, maxAgeMs: 200));
        Assert.False(TypingGuardPolicy.IsSnapshotUsable(true, true, false, 201, maxAgeMs: 200));
    }

    [Fact]
    public void IsSnapshotCurrent_RequiresForegroundLayoutAndVersionEvenWhenRecent()
    {
        Assert.True(TypingGuardPolicy.IsSnapshotCurrent(true, true, true));
        Assert.False(TypingGuardPolicy.IsSnapshotCurrent(false, true, true));
        Assert.False(TypingGuardPolicy.IsSnapshotCurrent(true, false, true));
        Assert.False(TypingGuardPolicy.IsSnapshotCurrent(true, true, false));
        Assert.False(TypingGuardPolicy.IsSnapshotCurrent(false, false, false));
    }

    [Fact]
    public void IsSnapshotFresh_VersionCurrentEventDrivenSnapshotOldAge_RemainsUsableForStrictCheck()
    {
        // Event-driven snapshots carry no age limit once their version is current.
        Assert.True(TypingGuardPolicy.IsSnapshotFresh(true, true, ageMs: 60_000));
        Assert.True(TypingGuardPolicy.IsSnapshotCurrent(true, true, true));
    }

    [Fact]
    public void FocusSnapshot_ContextDefaultsToNull()
    {
        var snapshot = new FocusSnapshot(FocusKind.Edit, null);
        Assert.Null(snapshot.Context);
    }

    [Fact]
    public void FocusSnapshot_ContextRoundTrips_WithoutChangingTypingPolicy()
    {
        var context = new ContextInput(
            Paused: false,
            Profile: UserProfile.Full,
            AppMode: null,
            AutoPauseForScreenReader: true,
            IsTerminal: true,
            IsRemoteOrVm: false,
            ImeActive: false,
            StickyOrFilterKeys: false,
            ElevatedAboveSelf: false,
            FullscreenCover: false,
            ScreenReaderRunning: false);
        var editable = new FocusSnapshot(FocusKind.Edit, null, Context: context);
        var plain = new FocusSnapshot(FocusKind.Button, null, Context: context);

        Assert.Equal(context, editable.Context);
        Assert.True(TypingGuardPolicy.ShouldPassThrough(editable));
        Assert.False(TypingGuardPolicy.ShouldPassThrough(plain));
    }
}
