using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TypingGuard : IDisposable
{
    private const int FocusWaitMilliseconds = 40;
    private const long PassCacheMilliseconds = 300;
    private const long LastResultMilliseconds = 2000;
    private readonly Func<AppSettings> _getSettings;
    private readonly FocusProbe _probe = new();
    private IntPtr _cachedPassForeground;
    private long _cachedPassUntil;
    private IntPtr _lastResultForeground;
    private FocusKind _lastResultKind;
    private long _lastResultTicks;

    public TypingGuard(Func<AppSettings> getSettings)
    {
        _getSettings = getSettings;
    }

    public void Dispose()
    {
        _probe.Dispose();
    }

    public bool ShouldSkipShortcut()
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

        var processName = ProcessNames.GetName((int)pid);
        return _getSettings().ShouldSkipProcess(processName);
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

        var now = Environment.TickCount64;
        if (foreground == _cachedPassForeground && now < _cachedPassUntil)
        {
            DebugLog.Write($"TypingGuard cached pass elapsed={elapsed.ElapsedMilliseconds}");
            return true;
        }

        var kind = _probe.Query(FocusWaitMilliseconds);
        FocusSnapshot snapshot;
        if (kind.HasValue)
        {
            snapshot = new FocusSnapshot(kind.Value, legacyClass);
            _lastResultForeground = foreground;
            _lastResultKind = kind.Value;
            _lastResultTicks = now;
            if (kind.Value is FocusKind.Edit or FocusKind.ComboBox or FocusKind.DataItem)
            {
                _cachedPassForeground = foreground;
                _cachedPassUntil = now + PassCacheMilliseconds;
            }
            else
            {
                _cachedPassUntil = 0;
            }
        }
        else if (foreground == _lastResultForeground && now - _lastResultTicks <= LastResultMilliseconds)
        {
            snapshot = new FocusSnapshot(_lastResultKind, legacyClass);
        }
        else
        {
            snapshot = new FocusSnapshot(FocusKind.Unknown, legacyClass, TimedOut: true);
        }

        var pass = TypingGuardPolicy.ShouldPassThrough(snapshot);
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
    // never pays for COM activation on every shortcut key. Slow queries reuse the
    // last result; only a worker stuck for seconds is abandoned and replaced.
    private sealed class FocusProbe : IDisposable
    {
        private const int MaxAbandonedWorkers = 2;
        private const long HangAbandonMilliseconds = 2000;

        private readonly object _lock = new();
        private readonly List<Worker> _abandoned = new();
        private Worker? _worker;
        private bool _disposed;

        public FocusKind? Query(int timeoutMilliseconds)
        {
            Worker worker;
            lock (_lock)
            {
                if (_disposed)
                {
                    return null;
                }

                _abandoned.RemoveAll(static candidate => !candidate.IsAlive);
                var now = Environment.TickCount64;
                if (_worker != null && _worker.IsHung(now))
                {
                    _abandoned.Add(_worker);
                    _worker.Abandon();
                    _worker = null;
                }

                if (_worker == null)
                {
                    if (_abandoned.Count >= MaxAbandonedWorkers)
                    {
                        return null;
                    }

                    _worker = new Worker();
                }

                worker = _worker;
            }

            var result = worker.Query(timeoutMilliseconds);
            if (result.HasValue)
            {
                return result;
            }

            lock (_lock)
            {
                if (ReferenceEquals(_worker, worker) && worker.IsHung(Environment.TickCount64))
                {
                    _worker = null;
                    _abandoned.Add(worker);
                    worker.Abandon();
                }
            }

            return null;
        }

        public void Dispose()
        {
            Worker? worker;
            List<Worker> abandoned;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                worker = _worker;
                _worker = null;
                abandoned = new List<Worker>(_abandoned);
                _abandoned.Clear();
            }

            worker?.Abandon();
            foreach (var item in abandoned)
            {
                item.Abandon();
            }

            worker?.Join(500);
        }

        private sealed class Worker
        {
            private readonly object _lock = new();
            private readonly Thread _thread;
            private long _requested;
            private long _completed;
            private long _busySinceTicks;
            private FocusKind _result;
            private bool _busy;
            private bool _abandoned;

            public Worker()
            {
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "KeyPeck FocusProbe",
                };
                _thread.Start();
            }

            public bool IsAlive => _thread.IsAlive;

            public bool IsHung(long now)
            {
                lock (_lock)
                {
                    return _busy && now - _busySinceTicks >= HangAbandonMilliseconds;
                }
            }

            public FocusKind? Query(int timeoutMilliseconds)
            {
                lock (_lock)
                {
                    if (_abandoned || _busy)
                    {
                        return null;
                    }

                    _busy = true;
                    _busySinceTicks = Environment.TickCount64;
                    var request = ++_requested;
                    Monitor.PulseAll(_lock);

                    var deadline = Environment.TickCount64 + timeoutMilliseconds;
                    while (_completed < request)
                    {
                        var remaining = deadline - Environment.TickCount64;
                        if (remaining <= 0 || _abandoned)
                        {
                            return null;
                        }

                        Monitor.Wait(_lock, (int)remaining);
                    }

                    return _result;
                }
            }

            public void Abandon()
            {
                lock (_lock)
                {
                    _abandoned = true;
                    Monitor.PulseAll(_lock);
                }
            }

            public void Join(int milliseconds)
            {
                _thread.Join(milliseconds);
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
                            while (!_abandoned && _requested == _completed)
                            {
                                Monitor.Wait(_lock);
                            }

                            if (_abandoned)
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
                            if (_abandoned)
                            {
                                return;
                            }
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
}
