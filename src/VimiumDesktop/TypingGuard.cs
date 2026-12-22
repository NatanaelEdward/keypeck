using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class TypingGuard
{
    private const int FocusWaitMilliseconds = 80;
    private readonly Func<AppSettings> _getSettings;

    public TypingGuard(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public bool ShouldPassShiftF()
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
                var element = AutomationElement.FocusedElement;
                if (element == null)
                {
                    return new FocusSnapshot(FocusKind.Unknown, legacyClass);
                }

                return new FocusSnapshot(MapKind(element.Current.ControlType), legacyClass);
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

    private static FocusKind MapKind(ControlType type)
    {
        if (type == ControlType.Edit)
        {
            return FocusKind.Edit;
        }

        if (type == ControlType.ComboBox)
        {
            return FocusKind.ComboBox;
        }

        if (type == ControlType.DataItem)
        {
            return FocusKind.DataItem;
        }

        if (type == ControlType.Document)
        {
            return FocusKind.Document;
        }

        if (type == ControlType.Button)
        {
            return FocusKind.Button;
        }

        return FocusKind.Other;
    }
}
