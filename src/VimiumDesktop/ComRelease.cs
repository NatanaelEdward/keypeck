using System.Runtime.InteropServices;

namespace VimiumDesktop;

internal static class ComRelease
{
    public static void Release(object? instance)
    {
        if (instance is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(instance))
            {
                Marshal.FinalReleaseComObject(instance);
            }
        }
        catch
        {
        }
    }
}
