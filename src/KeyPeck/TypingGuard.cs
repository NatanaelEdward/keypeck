using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TypingGuard
{
    private const int FocusWaitMilliseconds = 80;
    private readonly Func<AppSettings> _getSettings;

    public TypingGuard(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public bool ShouldPassShortcut()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return true;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == Environment.ProcessId)
        {
            return true;
        }

        var settings = _getSettings();
        var processName = ProcessNames.GetName((int)pid);
        if (settings.ShouldSkipProcess(processName))
        {
            DebugLog.Write($"TypingGuard skip process={processName}");
            return true;
        }

        var legacyClass = GetLegacyFocusClass(foreground);
        if (TypingGuardPolicy.IsLegacyEditClass(legacyClass))
        {
            DebugLog.Write($"TypingGuard legacy edit class={legacyClass} process={processName}");
            return true;
        }

        var snapshot = GetFocusSnapshot(legacyClass);
        var pass = TypingGuardPolicy.ShouldPassThrough(snapshot);
        DebugLog.Write($"TypingGuard process={processName} legacy={legacyClass} kind={snapshot.Kind} timedOut={snapshot.TimedOut} pass={pass}");
        return pass;
    }

    private static string? GetLegacyFocusClass(IntPtr foreground)
    {
        try
        {
            var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            if (threadId == 0)
            {
                return null;
            }

            var info = new NativeMethods.GUITHREADINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>(),
            };
            if (!NativeMethods.GetGUIThreadInfo(threadId, ref info) || info.hwndFocus == IntPtr.Zero)
            {
                return null;
            }

            var builder = new StringBuilder(256);
            return NativeMethods.GetClassNameW(info.hwndFocus, builder, builder.Capacity) > 0
                ? builder.ToString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static FocusSnapshot GetFocusSnapshot(string? legacyClass)
    {
        try
        {
            var task = Task.Run(() =>
            {
                try
                {
                    using var uia = UiaClient.TryCreate();
                    if (uia == null)
                    {
                        return new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
                    }

                    IntPtr element = IntPtr.Zero;
                    try
                    {
                        element = uia.GetFocusedElement();
                        if (element == IntPtr.Zero)
                        {
                            return new FocusSnapshot(FocusKind.Unknown, legacyClass);
                        }

                        return new FocusSnapshot(MapKind(UiaClient.GetCurrentControlType(element)), legacyClass);
                    }
                    finally
                    {
                        ComRelease.Release(element);
                    }
                }
                catch
                {
                    return new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
                }
            });

            if (task.Wait(FocusWaitMilliseconds))
            {
                return task.Result;
            }

            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
        }
        catch
        {
            return new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
        }
    }

    private static FocusKind MapKind(int controlTypeId) => controlTypeId switch
    {
        UIA_ControlTypeIds.UIA_EditControlTypeId => FocusKind.Edit,
        UIA_ControlTypeIds.UIA_ComboBoxControlTypeId => FocusKind.ComboBox,
        UIA_ControlTypeIds.UIA_DataItemControlTypeId => FocusKind.DataItem,
        UIA_ControlTypeIds.UIA_DocumentControlTypeId => FocusKind.Document,
        UIA_ControlTypeIds.UIA_ButtonControlTypeId => FocusKind.Button,
        _ => FocusKind.Other,
    };
}
