using System.Runtime.InteropServices;
using KeyPeck.Native;

namespace KeyPeck;

internal static class ProcessResolver
{
    public const string ApplicationFrameWindowClass = "ApplicationFrameWindow";
    public const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    private static readonly Lazy<uint?> SelfIntegrityRid = new(QuerySelfIntegrityRid);

    // ApplicationFrameHost owns a UWP frame; the hosted app runs in a
    // Windows.UI.Core.CoreWindow child process. Non-UWP windows return framePid.
    public static int ResolveAppProcessId(IntPtr foreground, int framePid) =>
        ResolveAppProcessId(foreground, framePid, out _, out _);

    public static int ResolveAppProcessId(
        IntPtr foreground,
        int framePid,
        out IntPtr coreWindow,
        out uint coreWindowThreadId)
    {
        coreWindow = IntPtr.Zero;
        coreWindowThreadId = 0;
        if (foreground == IntPtr.Zero || framePid <= 0)
        {
            return framePid;
        }

        try
        {
            if (!string.Equals(
                    NativeMethods.GetClassName(foreground),
                    ApplicationFrameWindowClass,
                    StringComparison.OrdinalIgnoreCase))
            {
                return framePid;
            }
        }
        catch
        {
            return framePid;
        }

        var hostedPid = 0;
        var hostedWindow = IntPtr.Zero;
        uint hostedThread = 0;
        NativeMethods.EnumWindowsProc callback = (child, _) =>
        {
            try
            {
                if (child == IntPtr.Zero
                    || !string.Equals(
                        NativeMethods.GetClassName(child),
                        CoreWindowClass,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var childThread = NativeMethods.GetWindowThreadProcessId(child, out var childPid);
                if (childPid == 0 || childPid == (uint)framePid)
                {
                    return true;
                }

                hostedPid = (int)childPid;
                hostedWindow = child;
                hostedThread = childThread;
                return false;
            }
            catch
            {
                return true;
            }
        };

        try
        {
            NativeMethods.EnumChildWindows(foreground, callback, IntPtr.Zero);
        }
        catch
        {
            return framePid;
        }
        finally
        {
            GC.KeepAlive(callback);
        }

        if (hostedPid > 0)
        {
            coreWindow = hostedWindow;
            coreWindowThreadId = hostedThread;
            return hostedPid;
        }

        return framePid;
    }

    public static bool IsElevatedAboveSelf(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId)
        {
            return false;
        }

        var selfRid = SelfIntegrityRid.Value;
        if (selfRid == null)
        {
            return false;
        }

        // Protected or otherwise unopenable processes count as above our integrity level.
        return !TryGetProcessIntegrityRid(pid, out var rid) || rid > selfRid.Value;
    }

    private static bool TryGetProcessIntegrityRid(int pid, out uint rid)
    {
        rid = 0;
        var process = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
            false,
            (uint)pid);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out var token))
            {
                return false;
            }

            try
            {
                return TryReadTokenIntegrityRid(token, out rid);
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(process);
        }
    }

    private static uint? QuerySelfIntegrityRid()
    {
        if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_QUERY,
                out var token))
        {
            return null;
        }

        try
        {
            return TryReadTokenIntegrityRid(token, out var rid) ? rid : null;
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    private static bool TryReadTokenIntegrityRid(IntPtr token, out uint rid)
    {
        rid = 0;
        try
        {
            NativeMethods.GetTokenInformation(
                token,
                NativeMethods.TokenIntegrityLevel,
                IntPtr.Zero,
                0,
                out var size);
            if (size == 0)
            {
                return false;
            }

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (!NativeMethods.GetTokenInformation(
                        token,
                        NativeMethods.TokenIntegrityLevel,
                        buffer,
                        size,
                        out size))
                {
                    return false;
                }

                // TOKEN_MANDATORY_LABEL starts with SID_AND_ATTRIBUTES whose first field is the PSID.
                var sid = Marshal.ReadIntPtr(buffer);
                if (sid == IntPtr.Zero)
                {
                    return false;
                }

                var count = Marshal.ReadByte(sid, 1);
                if (count == 0)
                {
                    return false;
                }

                rid = unchecked((uint)Marshal.ReadInt32(sid, 8 + (count - 1) * 4));
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return false;
        }
    }
}
