namespace KeyPeck.Core;

public enum FocusKind
{
    Unknown,
    Edit,
    ComboBox,
    DataItem,
    Document,
    Button,
    Other,
}

public readonly record struct FocusSnapshot(
    FocusKind Kind,
    string? LegacyClassName,
    bool TimedOut = false,
    bool EditableDocument = false,
    bool ImeActive = false,
    bool ElevatedAboveSelf = false,
    ContextInput? Context = null);

public static class TypingGuardPolicy
{
    private static readonly HashSet<string> EditClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Edit",
        "RichEdit",
        "RichEdit20A",
        "RichEdit20W",
        "RichEdit50W",
        "RichEdit60W",
        "RichEditD2DPT",
        "Scintilla",
        "_WwG",
        "TEdit",
        "TMemo",
        "TRichEdit",
    };

    public static bool ShouldPassThrough(FocusSnapshot snapshot)
    {
        if (snapshot.ImeActive || snapshot.ElevatedAboveSelf || snapshot.TimedOut)
        {
            return true;
        }

        if (snapshot.Kind is FocusKind.Unknown or FocusKind.Edit or FocusKind.ComboBox or FocusKind.DataItem)
        {
            return true;
        }

        if (snapshot.Kind == FocusKind.Document && snapshot.EditableDocument)
        {
            return true;
        }

        return IsLegacyEditClass(snapshot.LegacyClassName);
    }

    public static bool IsEditableText(FocusSnapshot snapshot)
    {
        if (snapshot.ImeActive || snapshot.ElevatedAboveSelf || snapshot.TimedOut)
        {
            return false;
        }

        if (snapshot.Kind is FocusKind.Edit or FocusKind.ComboBox)
        {
            return true;
        }

        if (snapshot.Kind == FocusKind.DataItem)
        {
            return false;
        }

        if (snapshot.Kind == FocusKind.Document && snapshot.EditableDocument)
        {
            return true;
        }

        return IsLegacyEditClass(snapshot.LegacyClassName);
    }

    public static bool IsLegacyEditClass(string? className)
    {
        if (string.IsNullOrWhiteSpace(className))
        {
            return false;
        }

        var name = className.Trim();
        return EditClasses.Contains(name) || name.Contains(".EDIT.", StringComparison.OrdinalIgnoreCase);
    }

    // Event-driven snapshots keep the same version until a focus/foreground event,
    // so a version-current snapshot stays valid past the fallback age window.
    public static bool IsSnapshotFresh(bool foregroundMatches, bool versionMatches, long ageMs, long maxAgeMs = 1500) =>
        IsSnapshotUsable(foregroundMatches, layoutMatches: true, versionMatches, ageMs, maxAgeMs);

    // Authorizing actions require a version-current snapshot regardless of age;
    // the age-based fallback above is only for fail-safe pass-through callers.
    public static bool IsSnapshotCurrent(bool foregroundMatches, bool layoutMatches, bool versionMatches) =>
        foregroundMatches && layoutMatches && versionMatches;

    // Layout/IME switches in place (Alt+Shift/Win+Space) don't fire focus/foreground
    // WinEvents, so context/keymap reads also require the live HKLs to match.
    public static bool IsSnapshotUsable(
        bool foregroundMatches,
        bool layoutMatches,
        bool versionMatches,
        long ageMs,
        long maxAgeMs = 1500) =>
        foregroundMatches && layoutMatches && (versionMatches || ageMs <= maxAgeMs);
}
