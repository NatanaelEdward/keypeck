using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TypingGuard : IDisposable
{
    private const int FocusWaitMilliseconds = 80;
    private const long PassCacheMilliseconds = 300;
    private readonly Func<AppSettings> _getSettings;
    private readonly FocusProbe _probe = new();
    private IntPtr _cachedPassForeground;
    private long _cachedPassUntil;

    public TypingGuard(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public void Dispose()
    {
        _probe.Dispose();
    }

    public bool ShouldPassShortcut()
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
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

        if (foreground == _cachedPassForeground && Environment.TickCount64 < _cachedPassUntil)
        {
            DebugLog.Write($"TypingGuard cached pass elapsed={elapsed.ElapsedMilliseconds}");
            return true;
        }

        var settings = _getSettings();
        var processName = ProcessNames.GetName((int)pid);
        if (settings.ShouldSkipProcess(processName))
        {
            DebugLog.Write($"TypingGuard skip process={processName} elapsed={elapsed.ElapsedMilliseconds}");
            return true;
        }

        var legacyClass = GetLegacyFocusClass(foreground);
        if (TypingGuardPolicy.IsLegacyEditClass(legacyClass))
        {
            DebugLog.Write($"TypingGuard legacy edit class={legacyClass} process={processName} elapsed={elapsed.ElapsedMilliseconds}");
            return true;
        }

        var snapshot = GetFocusSnapshot(legacyClass);
        var pass = TypingGuardPolicy.ShouldPassThrough(snapshot);
        if (pass)
        {
            _cachedPassForeground = foreground;
            _cachedPassUntil = Environment.TickCount64 + PassCacheMilliseconds;
        }
        else
        {
            _cachedPassUntil = 0;
        }

        DebugLog.Write($"TypingGuard process={processName} legacy={legacyClass} kind={snapshot.Kind} timedOut={snapshot.TimedOut} pass={pass} elapsed={elapsed.ElapsedMilliseconds}");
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

    private FocusSnapshot GetFocusSnapshot(string? legacyClass)
    {
        var kind = _probe.Query(FocusWaitMilliseconds);
        return kind.HasValue
            ? new FocusSnapshot(kind.Value, legacyClass)
            : new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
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

    // Keeps one UI Automation client warm on a worker thread so the keyboard hook
    // never pays for COM activation on every shortcut key.
    private sealed class FocusProbe : IDisposable
    {
        private readonly object _lock = new();
        private readonly Thread _thread;
        private long _requested;
        private long _completed;
        private FocusKind _result;
        private bool _busy;
        private bool _disposed;

        public FocusProbe()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "KeyPeck FocusProbe",
            };
            _thread.Start();
        }

        public FocusKind? Query(int timeoutMilliseconds)
        {
            lock (_lock)
            {
                if (_disposed || _busy)
                {
                    return null;
                }

                _busy = true;
                var request = ++_requested;
                Monitor.PulseAll(_lock);

                var deadline = Environment.TickCount64 + timeoutMilliseconds;
                while (_completed < request)
                {
                    var remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0 || _disposed)
                    {
                        return null;
                    }

                    Monitor.Wait(_lock, (int)remaining);
                }

                return _result;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Monitor.PulseAll(_lock);
            }

            _thread.Join(500);
        }

        private void Run()
        {
            UiaClient? uia = null;
            try
            {
                while (true)
                {
                    long request;
                    lock (_lock)
                    {
                        while (!_disposed && _requested == _completed)
                        {
                            Monitor.Wait(_lock);
                        }

                        if (_disposed)
                        {
                            return;
                        }

                        request = _requested;
                    }

                    FocusKind kind;
                    try
                    {
                        uia ??= UiaClient.TryCreate();
                        if (uia == null)
                        {
                            kind = FocusKind.Unknown;
                        }
                        else
                        {
                            var element = uia.GetFocusedElement();
                            if (element == IntPtr.Zero)
                            {
                                kind = FocusKind.Unknown;
                            }
                            else
                            {
                                try
                                {
                                    kind = MapKind(UiaClient.GetCurrentControlType(element));
                                }
                                finally
                                {
                                    ComRelease.Release(element);
                                }
                            }
                        }
                    }
                    catch
                    {
                        kind = FocusKind.Unknown;
                    }

                    lock (_lock)
                    {
                        _result = kind;
                        _completed = request;
                        _busy = false;
                        Monitor.PulseAll(_lock);
                    }
                }
            }
            finally
            {
                uia?.Dispose();
            }
        }
    }
}
