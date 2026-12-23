using System.Runtime.InteropServices;

namespace KeyPeck;

internal static unsafe class AccessibleName
{
    private const uint ObjidClient = 0xFFFFFFFC;
    private const uint ChildIdSelf = 0;
    private const uint ClsCtxInProcServer = 1;
    private const uint CoInitApartmentThreaded = 2;
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const int SlotSetHwndPropStr = 7;

    private static readonly Guid PropIdAccName = new(
        0x608d3df8,
        0x8128,
        0x4aa7,
        0xa4,
        0x28,
        0xf5,
        0x5e,
        0x49,
        0x26,
        0x72,
        0x91);
    private static readonly Guid ClsidAccPropServices = new("b5f8350b-0548-48b1-a6ee-88bd00b4a5e7");
    private static readonly Guid IidIAccPropServices = new("6e26e776-04f0-495d-80e4-3330352e3169");

    public static bool TrySet(IntPtr hwnd, string name)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var initHr = CoInitializeEx(IntPtr.Zero, CoInitApartmentThreaded);
        var shouldUninitialize = initHr >= 0;
        if (initHr < 0 && initHr != RpcEChangedMode)
        {
            LogFailure(hwnd, initHr);
            return false;
        }

        IntPtr services = IntPtr.Zero;
        try
        {
            var hr = CoCreateInstance(in ClsidAccPropServices, IntPtr.Zero, ClsCtxInProcServer, in IidIAccPropServices, out services);
            if (hr < 0 || services == IntPtr.Zero)
            {
                LogFailure(hwnd, hr);
                return false;
            }

            var prop = PropIdAccName;
            var text = name ?? string.Empty;
            fixed (char* textPointer = text)
            {
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, Guid, char*, int>)(*(void***)services)[SlotSetHwndPropStr])(
                    services,
                    hwnd,
                    ObjidClient,
                    ChildIdSelf,
                    prop,
                    textPointer);
            }

            if (hr == 0)
            {
                return true;
            }

            LogFailure(hwnd, hr);
            return false;
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"AccessibleName.TrySet unavailable: {ex.GetType().Name}");
            }

            return false;
        }
        finally
        {
            ComRelease.Release(services);
            if (shouldUninitialize)
            {
                CoUninitialize();
            }
        }
    }

    private static void LogFailure(IntPtr hwnd, int hr)
    {
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"AccessibleName.TrySet failed hwnd=0x{hwnd.ToInt64():X} hr=0x{hr:X8}");
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);
}
