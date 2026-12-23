using KeyPeck.Native;

namespace KeyPeck;

internal static class UiaEditor
{
    public static bool IsEditableDocument(IntPtr element)
    {
        var pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_ValuePatternId);
        if (pattern == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return UiaClient.TryGetValueIsReadOnly(pattern, out var isReadOnly) && !isReadOnly;
        }
        catch
        {
            return false;
        }
        finally
        {
            ComRelease.Release(pattern);
        }
    }
}
