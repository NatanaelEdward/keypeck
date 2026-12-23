using System.Runtime.InteropServices;

namespace KeyPeck.Native;

internal static class UIA_PropertyIds
{
    public const int UIA_BoundingRectanglePropertyId = 30001;
    public const int UIA_ControlTypePropertyId = 30003;
    public const int UIA_NamePropertyId = 30005;
    public const int UIA_IsKeyboardFocusablePropertyId = 30009;
    public const int UIA_IsEnabledPropertyId = 30010;
    public const int UIA_ClassNamePropertyId = 30012;
    public const int UIA_IsControlElementPropertyId = 30016;
    public const int UIA_IsOffscreenPropertyId = 30022;
    public const int UIA_IsExpandCollapsePatternAvailablePropertyId = 30028;
    public const int UIA_IsInvokePatternAvailablePropertyId = 30031;
    public const int UIA_IsSelectionItemPatternAvailablePropertyId = 30036;
    public const int UIA_IsTogglePatternAvailablePropertyId = 30041;
}

internal static class UIA_ControlTypeIds
{
    public const int UIA_ButtonControlTypeId = 50000;
    public const int UIA_CheckBoxControlTypeId = 50002;
    public const int UIA_ComboBoxControlTypeId = 50003;
    public const int UIA_EditControlTypeId = 50004;
    public const int UIA_HyperlinkControlTypeId = 50005;
    public const int UIA_ListItemControlTypeId = 50007;
    public const int UIA_MenuItemControlTypeId = 50011;
    public const int UIA_RadioButtonControlTypeId = 50013;
    public const int UIA_SliderControlTypeId = 50015;
    public const int UIA_SpinnerControlTypeId = 50016;
    public const int UIA_TabItemControlTypeId = 50019;
    public const int UIA_TreeItemControlTypeId = 50024;
    public const int UIA_DataItemControlTypeId = 50029;
    public const int UIA_DocumentControlTypeId = 50030;
    public const int UIA_SplitButtonControlTypeId = 50031;
    public const int UIA_HeaderItemControlTypeId = 50035;
}

internal static class UIA_PatternIds
{
    public const int UIA_InvokePatternId = 10000;
    public const int UIA_ValuePatternId = 10002;
    public const int UIA_ExpandCollapsePatternId = 10005;
    public const int UIA_SelectionItemPatternId = 10010;
    public const int UIA_TogglePatternId = 10015;
}

internal static class TreeScope
{
    public const int TreeScope_Descendants = 4;
}

internal static class AutomationElementMode
{
    public const int AutomationElementMode_None = 0;
    public const int AutomationElementMode_Full = 1;
}

internal static class ExpandCollapseState
{
    public const int ExpandCollapseState_Collapsed = 0;
    public const int ExpandCollapseState_Expanded = 1;
}

// Hand-written vtable calls instead of Interop.UIAutomationClient, which relies on
// built-in COM interop that NativeAOT does not support.
internal sealed unsafe class UiaClient : IDisposable
{
    private const uint ClsCtxInProcServer = 1;
    private const uint CoInitMultithreaded = 0;
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const int ConnectionTimeoutMs = 1000;
    private const int TransactionTimeoutMs = 2000;

    private static readonly Guid ClsidCuiAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidIUiAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");
    private static readonly Guid ClsidCuiAutomation8 = new("E22AD333-B25F-460C-83D0-0581107395C9");
    private static readonly Guid IidIUiAutomation2 = new("34723AFF-0C9D-49D0-9896-7AB52DF8CD8A");

    private IntPtr _uia;
    private bool _uninitCom;

    private UiaClient(IntPtr uia, bool uninitCom)
    {
        _uia = uia;
        _uninitCom = uninitCom;
    }

    public static UiaClient? TryCreate()
    {
        var initHr = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
        var uninit = initHr >= 0;
        if (initHr < 0 && initHr != RpcEChangedMode)
        {
            return null;
        }

        var hr = CoCreateInstance(in ClsidCuiAutomation8, IntPtr.Zero, ClsCtxInProcServer, in IidIUiAutomation2, out var uia);
        var isV2 = hr >= 0 && uia != IntPtr.Zero;
        if (!isV2)
        {
            if (uia != IntPtr.Zero)
            {
                ComRelease.Release(uia);
                uia = IntPtr.Zero;
            }

            hr = CoCreateInstance(in ClsidCuiAutomation, IntPtr.Zero, ClsCtxInProcServer, in IidIUiAutomation, out uia);
            if (hr < 0 || uia == IntPtr.Zero)
            {
                if (uninit)
                {
                    CoUninitialize();
                }

                return null;
            }

            if (DebugLog.Enabled)
            {
                DebugLog.Write("UIA: CUIAutomation8/IUIAutomation2 unavailable; using CUIAutomation");
            }
        }

        var client = new UiaClient(uia, uninit);
        if (isV2)
        {
            client.ConfigureTimeouts(ConnectionTimeoutMs, TransactionTimeoutMs);
        }

        return client;
    }

    private void ConfigureTimeouts(int connectionTimeoutMs, int transactionTimeoutMs)
    {
        // IUIAutomation2 adds AutoSetFocus (58/59), ConnectionTimeout (60/61) and
        // TransactionTimeout (62/63) after IUIAutomation's methods (slots 3-57).
        var connectionHr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(void***)_uia)[61])(_uia, (uint)connectionTimeoutMs);
        var transactionHr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(void***)_uia)[63])(_uia, (uint)transactionTimeoutMs);
        if (DebugLog.Enabled && (connectionHr < 0 || transactionHr < 0))
        {
            DebugLog.Write($"UIA: timeout configuration failed connectionHr=0x{connectionHr:X8} transactionHr=0x{transactionHr:X8}");
        }
    }

    public void Dispose()
    {
        if (_uia != IntPtr.Zero)
        {
            ComRelease.Release(_uia);
            _uia = IntPtr.Zero;
        }

        if (_uninitCom)
        {
            _uninitCom = false;
            CoUninitialize();
        }
    }

    public bool CompareElements(IntPtr first, IntPtr second)
    {
        int same = 0;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int*, int>)(*(void***)_uia)[3])(_uia, first, second, &same);
        return hr >= 0 && same != 0;
    }

    public IntPtr ElementFromHandle(IntPtr hwnd)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)(*(void***)_uia)[6])(_uia, hwnd, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public IntPtr ElementFromPoint(int x, int y)
    {
        IntPtr result = IntPtr.Zero;
        var pt = new NativeMethods.POINT { X = x, Y = y };
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, NativeMethods.POINT, IntPtr*, int>)(*(void***)_uia)[7])(_uia, pt, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public IntPtr GetFocusedElement()
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(void***)_uia)[8])(_uia, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public IntPtr CreateCacheRequest()
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(void***)_uia)[20])(_uia, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public IntPtr CreatePropertyCondition(int propertyId, bool value)
    {
        var variant = new Variant { vt = 11, boolVal = (short)(value ? -1 : 0) };
        return CreatePropertyConditionCore(propertyId, &variant);
    }

    public IntPtr CreatePropertyCondition(int propertyId, int value)
    {
        var variant = new Variant { vt = 3, intVal = value };
        return CreatePropertyConditionCore(propertyId, &variant);
    }

    public IntPtr CreateAndCondition(IntPtr condition1, IntPtr condition2)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)(*(void***)_uia)[25])(_uia, condition1, condition2, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public IntPtr CreateOrCondition(IntPtr condition1, IntPtr condition2)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)(*(void***)_uia)[28])(_uia, condition1, condition2, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public static void CacheAddProperty(IntPtr cache, int propertyId)
    {
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)(*(void***)cache)[3])(cache, propertyId);
        Check(hr);
    }

    public static void CacheSetElementMode(IntPtr cache, int mode)
    {
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)(*(void***)cache)[11])(cache, mode);
        Check(hr);
    }

    public static IntPtr FindFirst(IntPtr root, int scope, IntPtr condition)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr*, int>)(*(void***)root)[5])(
            root, scope, condition, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public static IntPtr FindAllBuildCache(IntPtr element, int scope, IntPtr condition, IntPtr cache)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, IntPtr*, int>)(*(void***)element)[8])(
            element, scope, condition, cache, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public static int GetArrayLength(IntPtr array) => GetInt(array, 3);

    public static IntPtr GetArrayElement(IntPtr array, int index)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)(*(void***)array)[4])(array, index, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public static int GetCachedControlType(IntPtr element) => GetInt(element, 53);

    public static int GetCachedIsEnabled(IntPtr element) => GetInt(element, 60);

    public static int GetCachedIsOffscreen(IntPtr element) => GetInt(element, 70);

    public static string GetCachedName(IntPtr element) => GetBstr(element, 55);

    public static string GetCachedClassName(IntPtr element) => GetBstr(element, 62);

    public static NativeMethods.RECT GetCachedBoundingRectangle(IntPtr element) => GetRect(element, 75);

    public static int GetCurrentProcessId(IntPtr element) => GetInt(element, 20);

    public static int GetCurrentControlType(IntPtr element) => GetInt(element, 21);

    public static string GetCurrentName(IntPtr element) => GetBstr(element, 23);

    public static int GetCurrentIsEnabled(IntPtr element) => GetInt(element, 28);

    public static NativeMethods.RECT GetCurrentBoundingRectangle(IntPtr element) => GetRect(element, 43);

    public static IntPtr GetCurrentPattern(IntPtr element, int patternId)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)(*(void***)element)[16])(element, patternId, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    public static bool SetFocus(IntPtr element)
    {
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)element)[3])(element);
        return hr >= 0;
    }

    public static bool TryGetValueIsReadOnly(IntPtr pattern, out bool isReadOnly)
    {
        int result = 0;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)(*(void***)pattern)[5])(pattern, &result);
        isReadOnly = result != 0;
        return hr >= 0;
    }

    public static bool Invoke(IntPtr pattern) => CallMethod(pattern, 3);

    public static bool Toggle(IntPtr pattern) => CallMethod(pattern, 3);

    public static bool Select(IntPtr pattern) => CallMethod(pattern, 3);

    public static bool Expand(IntPtr pattern) => CallMethod(pattern, 3);

    public static bool Collapse(IntPtr pattern) => CallMethod(pattern, 4);

    public static int GetExpandCollapseState(IntPtr pattern) => GetInt(pattern, 5);

    private IntPtr CreatePropertyConditionCore(int propertyId, Variant* value)
    {
        IntPtr result = IntPtr.Zero;
        // x64 passes a 24-byte VARIANT by value as a pointer to a caller copy.
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, Variant*, IntPtr*, int>)(*(void***)_uia)[23])(
            _uia, propertyId, value, &result);
        return hr >= 0 ? result : IntPtr.Zero;
    }

    private static int GetInt(IntPtr comObject, int slot)
    {
        int result = 0;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)(*(void***)comObject)[slot])(comObject, &result);
        Check(hr);
        return result;
    }

    private static string GetBstr(IntPtr comObject, int slot)
    {
        IntPtr result = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(void***)comObject)[slot])(comObject, &result);
        if (hr < 0 || result == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return Marshal.PtrToStringBSTR(result) ?? string.Empty;
        }
        finally
        {
            SysFreeString(result);
        }
    }

    private static NativeMethods.RECT GetRect(IntPtr comObject, int slot)
    {
        NativeMethods.RECT result = default;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, NativeMethods.RECT*, int>)(*(void***)comObject)[slot])(comObject, &result);
        Check(hr);
        return result;
    }

    private static bool CallMethod(IntPtr comObject, int slot)
    {
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)comObject)[slot])(comObject);
        return hr >= 0;
    }

    private static void Check(int hr)
    {
        if (hr < 0)
        {
            throw new COMException("UI Automation call failed.", hr);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)]
        public ushort vt;

        [FieldOffset(8)]
        public int intVal;

        [FieldOffset(8)]
        public short boolVal;
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("oleaut32.dll")]
    private static extern void SysFreeString(IntPtr bstr);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);
}
