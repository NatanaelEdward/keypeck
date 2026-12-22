namespace KeyPeck;

internal static unsafe class ComRelease
{
    public static void Release(IntPtr instance)
    {
        if (instance == IntPtr.Zero)
        {
            return;
        }

        try
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(void***)instance)[2])(instance);
        }
        catch
        {
        }
    }
}
