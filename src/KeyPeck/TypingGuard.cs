using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TypingGuard : IDisposable
{
    private const long RefreshAfterMilliseconds = 1500;
    private const long HangAbandonMilliseconds = 2000;
    private const int MaxAbandonedWorkers = 2;

    private static readonly int GuiThreadInfoSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>();

    private readonly FocusMonitor _monitor;
    private readonly NativeMethods.WinEventProc _winEventProc;
    private IntPtr _focusHook;
    private IntPtr _foregroundHook;
    private bool _disposed;

    public TypingGuard(Func<AppSettings> getSettings)
    {
        _monitor = new FocusMonitor(getSettings);
        _winEventProc = OnWinEvent;
        _focusHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_FOCUS,
            NativeMethods.EVENT_OBJECT_FOCUS,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"TypingGuard hooks focus={_focusHook} foreground={_foregroundHook}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_focusHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_focusHook);
            _focusHook = IntPtr.Zero;
        }

        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        _monitor.Dispose();
    }

    // Used by Alt+J/K, which should keep working while typing. Reads the cached
    // snapshot only so the low-level keyboard hook never waits on anything.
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

        var snapshot = _monitor.Snapshot;
        if (snapshot != null && snapshot.Foreground == foreground && snapshot.Version == _monitor.Version)
        {
            return snapshot.SkipProcess;
        }

        _monitor.RequestRefresh();
        return false;
    }

    public bool ShouldPassShortcut()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return true;
        }

        var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == Environment.ProcessId)
        {
            return true;
        }

        var snapshot = _monitor.Snapshot;
        if (snapshot == null)
        {
            _monitor.RequestRefresh();
            return true;
        }

        var focusHwnd = GetFocusHwnd(threadId);
        if (snapshot.Foreground != foreground
            || snapshot.FocusHwnd != focusHwnd
            || snapshot.Version != _monitor.Version)
        {
            // Focus changed or the snapshot is stale: let the key type and refresh off-thread.
            _monitor.RequestRefresh();
            return true;
        }

        if (Environment.TickCount64 - snapshot.Ticks > RefreshAfterMilliseconds)
        {
            _monitor.RequestRefresh();
        }

        return snapshot.PassThrough;
    }

    // Vimium-style exit from a text field: plain Escape still reaches the app,
    // then the worker moves focus to a neutral control if the same edit kept focus.
    public void HandleEscape()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return;
        }

        var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == Environment.ProcessId)
        {
            return;
        }

        var snapshot = _monitor.Snapshot;
        if (snapshot == null || snapshot.Foreground != foreground || snapshot.Version != _monitor.Version)
        {
            return;
        }

        var focusHwnd = GetFocusHwnd(threadId);
        if (snapshot.FocusHwnd != focusHwnd || snapshot.SkipProcess || !snapshot.Editable)
        {
            return;
        }

        _monitor.RequestBlur(foreground, focusHwnd);
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND && hwnd != IntPtr.Zero)
            {
                var foreground = NativeMethods.GetForegroundWindow();
                if (foreground == IntPtr.Zero)
                {
                    return;
                }

                if (hwnd != foreground && !NativeMethods.IsChild(foreground, hwnd))
                {
                    NativeMethods.GetWindowThreadProcessId(foreground, out var foregroundPid);
                    NativeMethods.GetWindowThreadProcessId(hwnd, out var hwndPid);
                    if (foregroundPid == 0 || foregroundPid != hwndPid)
                    {
                        return;
                    }
                }
            }

            _monitor.NotifyChanged();
        }
        catch
        {
        }
    }

    private static IntPtr GetFocusHwnd(uint threadId)
    {
        if (threadId == 0)
        {
            return IntPtr.Zero;
        }

        var info = new NativeMethods.GUITHREADINFO { cbSize = GuiThreadInfoSize };
        return NativeMethods.GetGUIThreadInfo(threadId, ref info) ? info.hwndFocus : IntPtr.Zero;
    }

    private static string? GetLegacyFocusClass(IntPtr hwndFocus)
    {
        if (hwndFocus == IntPtr.Zero)
        {
            return null;
        }

        var builder = new StringBuilder(256);
        return NativeMethods.GetClassNameW(hwndFocus, builder, builder.Capacity) > 0 ? builder.ToString() : null;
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

    private static bool IsEditableDocument(IntPtr element)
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
        finally
        {
            ComRelease.Release(pattern);
        }
    }

    private sealed record FocusState(
        IntPtr Foreground,
        IntPtr FocusHwnd,
        long Version,
        long Ticks,
        bool SkipProcess,
        bool PassThrough,
        bool Editable,
        FocusKind Kind);

    // One warm worker keeps a UI Automation client and publishes an immutable
    // snapshot of the foreground/focus state. WinEvent focus changes wake it;
    // callers only read the snapshot and never wait.
    private sealed class FocusMonitor : IDisposable
    {
        private readonly Func<AppSettings> _getSettings;
        private readonly object _lifecycleLock = new();
        private readonly AutoResetEvent _wake = new(false);
        private readonly List<Worker> _abandoned = new();
        private Worker? _worker;
        private FocusState? _snapshot;
        private long _version;
        private long _blurForeground;
        private long _blurFocusHwnd;
        private int _blurRequested;
        private int _disposed;

        public FocusMonitor(Func<AppSettings> getSettings)
        {
            _getSettings = getSettings;
            _worker = new Worker(this);
        }

        public FocusState? Snapshot => Volatile.Read(ref _snapshot);

        public long Version => Volatile.Read(ref _version);

        public void NotifyChanged()
        {
            Interlocked.Increment(ref _version);
            RequestRefresh();
        }

        public void RequestRefresh()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            EnsureWorker();
            Signal();
        }

        public void RequestBlur(IntPtr foreground, IntPtr focusHwnd)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            Volatile.Write(ref _blurForeground, foreground.ToInt64());
            Volatile.Write(ref _blurFocusHwnd, focusHwnd.ToInt64());
            Interlocked.Exchange(ref _blurRequested, 1);
            EnsureWorker();
            Signal();
        }

        public void Dispose()
        {
            Worker? worker;
            List<Worker> abandoned;
            lock (_lifecycleLock)
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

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

            Signal();
            worker?.Join(300);
            try
            {
                _wake.Dispose();
            }
            catch
            {
            }
        }

        private void Signal()
        {
            try
            {
                _wake.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void EnsureWorker()
        {
            var worker = Volatile.Read(ref _worker);
            if (worker != null && !worker.IsHung())
            {
                return;
            }

            lock (_lifecycleLock)
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                worker = _worker;
                if (worker != null && !worker.IsHung())
                {
                    return;
                }

                if (worker != null)
                {
                    _abandoned.RemoveAll(static item => !item.IsAlive);
                    if (_abandoned.Count >= MaxAbandonedWorkers)
                    {
                        return;
                    }

                    _abandoned.Add(worker);
                    worker.Abandon();
                    _worker = null;
                }

                Volatile.Write(ref _worker, new Worker(this));
            }
        }

        private sealed class Worker
        {
            private readonly FocusMonitor _monitor;
            private readonly Thread _thread;
            private volatile bool _abandoned;
            private long _busySinceTicks;
            private UiaClient? _uia;

            public Worker(FocusMonitor monitor)
            {
                _monitor = monitor;
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "KeyPeck FocusProbe",
                };
                _thread.Start();
            }

            public bool IsAlive => _thread.IsAlive;

            public bool IsHung()
            {
                var busySince = Volatile.Read(ref _busySinceTicks);
                return busySince != 0 && Environment.TickCount64 - busySince >= HangAbandonMilliseconds;
            }

            public void Abandon() => _abandoned = true;

            public void Join(int milliseconds) => _thread.Join(milliseconds);

            private void Run()
            {
                try
                {
                    while (!_abandoned)
                    {
                        _monitor._wake.WaitOne();
                        if (_abandoned)
                        {
                            return;
                        }

                        Volatile.Write(ref _busySinceTicks, Environment.TickCount64);
                        try
                        {
                            if (Interlocked.Exchange(ref _monitor._blurRequested, 0) != 0)
                            {
                                BlurFocusedEdit();
                            }

                            if (!_abandoned)
                            {
                                ProbeLoop();
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            Volatile.Write(ref _busySinceTicks, 0);
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    _uia?.Dispose();
                    _uia = null;
                }
            }

            private void ProbeLoop()
            {
                while (!_abandoned)
                {
                    var version = Volatile.Read(ref _monitor._version);
                    var state = Probe(version);
                    if (_abandoned)
                    {
                        return;
                    }

                    Volatile.Write(ref _monitor._snapshot, state);
                    if (Volatile.Read(ref _monitor._version) == version)
                    {
                        return;
                    }
                }
            }

            private FocusState Probe(long version)
            {
                var foreground = NativeMethods.GetForegroundWindow();
                var now = Environment.TickCount64;
                if (foreground == IntPtr.Zero)
                {
                    return new FocusState(IntPtr.Zero, IntPtr.Zero, version, now, true, true, false, FocusKind.Unknown);
                }

                var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
                if (pid == Environment.ProcessId)
                {
                    return new FocusState(foreground, IntPtr.Zero, version, now, true, true, false, FocusKind.Unknown);
                }

                var processName = ProcessNames.GetName((int)pid);
                if (_monitor._getSettings().ShouldSkipProcess(processName))
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write($"TypingGuard skip process={processName}");
                    }

                    return new FocusState(foreground, IntPtr.Zero, version, now, true, true, false, FocusKind.Unknown);
                }

                var focusHwnd = GetFocusHwnd(threadId);
                var legacyClass = GetLegacyFocusClass(focusHwnd);
                if (TypingGuardPolicy.IsLegacyEditClass(legacyClass))
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write($"TypingGuard legacy edit process={processName} class={legacyClass}");
                    }

                    return new FocusState(foreground, focusHwnd, version, now, false, true, true, FocusKind.Edit);
                }

                var kind = FocusKind.Unknown;
                var editableDocument = false;
                try
                {
                    _uia ??= UiaClient.TryCreate();
                    if (_uia != null)
                    {
                        var element = _uia.GetFocusedElement();
                        if (element != IntPtr.Zero)
                        {
                            try
                            {
                                if (UiaClient.GetCurrentProcessId(element) == (int)pid)
                                {
                                    kind = MapKind(UiaClient.GetCurrentControlType(element));
                                    if (kind == FocusKind.Document)
                                    {
                                        editableDocument = IsEditableDocument(element);
                                    }
                                }
                            }
                            catch
                            {
                                kind = FocusKind.Unknown;
                                editableDocument = false;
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
                    editableDocument = false;
                }

                var snapshot = new FocusSnapshot(kind, legacyClass, EditableDocument: editableDocument);
                var pass = TypingGuardPolicy.ShouldPassThrough(snapshot);
                var editable = TypingGuardPolicy.IsEditableText(snapshot);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"TypingGuard process={processName} legacy={legacyClass} kind={kind} editableDoc={editableDocument} pass={pass} editable={editable}");
                }

                return new FocusState(foreground, focusHwnd, version, now, false, pass, editable, kind);
            }

            private void BlurFocusedEdit()
            {
                var foreground = new IntPtr(Volatile.Read(ref _monitor._blurForeground));
                var expectedFocus = new IntPtr(Volatile.Read(ref _monitor._blurFocusHwnd));
                if (foreground == IntPtr.Zero)
                {
                    return;
                }

                try
                {
                    if (NativeMethods.GetForegroundWindow() != foreground)
                    {
                        return;
                    }

                    var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var foregroundPid);
                    if (foregroundPid == 0 || GetFocusHwnd(threadId) != expectedFocus)
                    {
                        return;
                    }

                    _uia ??= UiaClient.TryCreate();
                    if (_uia == null)
                    {
                        return;
                    }

                    var focused = _uia.GetFocusedElement();
                    if (focused == IntPtr.Zero)
                    {
                        return;
                    }

                    try
                    {
                        if (UiaClient.GetCurrentProcessId(focused) != (int)foregroundPid
                            || !IsEditableElement(focused, expectedFocus))
                        {
                            return;
                        }

                        var root = _uia.ElementFromHandle(foreground);
                        if (root == IntPtr.Zero)
                        {
                            return;
                        }

                        try
                        {
                            if (!TryFindBlurTarget(root, focused, out var target))
                            {
                                return;
                            }

                            try
                            {
                                if (NativeMethods.GetForegroundWindow() != foreground
                                    || GetFocusHwnd(threadId) != expectedFocus)
                                {
                                    return;
                                }

                                var moved = UiaClient.SetFocus(target);
                                if (DebugLog.Enabled)
                                {
                                    DebugLog.Write($"TypingGuard escape blur moved={moved}");
                                }
                            }
                            finally
                            {
                                ComRelease.Release(target);
                            }
                        }
                        finally
                        {
                            ComRelease.Release(root);
                        }
                    }
                    finally
                    {
                        ComRelease.Release(focused);
                    }
                }
                catch (Exception ex)
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write("TypingGuard escape blur failed: " + ex.GetType().Name);
                    }
                }
            }

            private bool IsEditableElement(IntPtr element, IntPtr focusHwnd)
            {
                var legacy = GetLegacyFocusClass(focusHwnd);
                if (TypingGuardPolicy.IsLegacyEditClass(legacy))
                {
                    return true;
                }

                var kind = MapKind(UiaClient.GetCurrentControlType(element));
                if (kind is FocusKind.Edit or FocusKind.ComboBox)
                {
                    return true;
                }

                return kind == FocusKind.Document && IsEditableDocument(element);
            }

            private bool TryFindBlurTarget(IntPtr root, IntPtr focused, out IntPtr target)
            {
                target = IntPtr.Zero;
                var conditions = new List<IntPtr>();
                IntPtr cache = IntPtr.Zero;
                IntPtr elements = IntPtr.Zero;
                try
                {
                    var focusable = AddCondition(
                        conditions,
                        _uia!.CreatePropertyCondition(UIA_PropertyIds.UIA_IsKeyboardFocusablePropertyId, true));
                    var enabled = AddCondition(
                        conditions,
                        _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsEnabledPropertyId, true));
                    var condition = AddCondition(conditions, _uia.CreateAndCondition(focusable, enabled));
                    cache = _uia.CreateCacheRequest();
                    if (cache == IntPtr.Zero)
                    {
                        return false;
                    }

                    UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ControlTypePropertyId);
                    UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsOffscreenPropertyId);
                    UiaClient.CacheSetElementMode(cache, AutomationElementMode.AutomationElementMode_Full);
                    elements = UiaClient.FindAllBuildCache(root, TreeScope.TreeScope_Descendants, condition, cache);
                    if (elements == IntPtr.Zero)
                    {
                        return false;
                    }

                    var count = UiaClient.GetArrayLength(elements);
                    var candidates = new List<FocusCandidate>(count);
                    for (var i = 0; i < count; i++)
                    {
                        var element = UiaClient.GetArrayElement(elements, i);
                        if (element == IntPtr.Zero)
                        {
                            candidates.Add(new FocusCandidate(0, true));
                            continue;
                        }

                        try
                        {
                            if (_uia.CompareElements(focused, element))
                            {
                                candidates.Add(new FocusCandidate(0, true));
                                continue;
                            }

                            candidates.Add(new FocusCandidate(
                                UiaClient.GetCachedControlType(element),
                                UiaClient.GetCachedIsOffscreen(element) != 0));
                        }
                        finally
                        {
                            ComRelease.Release(element);
                        }
                    }

                    var index = FocusBlurPolicy.ChooseTarget(candidates);
                    if (index < 0)
                    {
                        return false;
                    }

                    target = UiaClient.GetArrayElement(elements, index);
                    return target != IntPtr.Zero;
                }
                finally
                {
                    ComRelease.Release(elements);
                    ComRelease.Release(cache);
                    foreach (var item in conditions)
                    {
                        ComRelease.Release(item);
                    }
                }
            }

            private static IntPtr AddCondition(List<IntPtr> conditions, IntPtr condition)
            {
                if (condition != IntPtr.Zero)
                {
                    conditions.Add(condition);
                }

                return condition;
            }
        }
    }
}
