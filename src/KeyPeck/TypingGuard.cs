using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class TypingGuard : IDisposable
{
    private const long HangAbandonMilliseconds = 2000;
    private const int MaxAbandonedWorkers = 2;
    private const long SnapshotMaxAgeMs = 1500;
    private const int FallbackRefreshIntervalMs = 1500;

    private static readonly int GuiThreadInfoSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>();
    private static readonly ConcurrentDictionary<long, bool> ImeLayoutCache = new();
    private static readonly HashSet<string> ShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
    };

    private readonly FocusMonitor _monitor;
    private readonly NativeMethods.WinEventProc _winEventProc;
    private IntPtr _focusHook;
    private IntPtr _foregroundHook;
    private IntPtr _systemHook;
    private IntPtr _locationHook;
    private bool _disposed;

    public TypingGuard(Func<AppSettings> getSettings)
    {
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
        _systemHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZESTART,
            NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        _locationHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventProc,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        var eventsAvailable = _focusHook != IntPtr.Zero
            && _foregroundHook != IntPtr.Zero
            && _systemHook != IntPtr.Zero
            && _locationHook != IntPtr.Zero;
        _monitor = new FocusMonitor(getSettings, eventsAvailable, () => ForegroundChanged?.Invoke());
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"TypingGuard hooks focus={_focusHook} foreground={_foregroundHook} system={_systemHook} location={_locationHook}");
        }
    }

    public Action? ForegroundChanged { get; set; }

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

        if (_systemHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_systemHook);
            _systemHook = IntPtr.Zero;
        }

        if (_locationHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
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
        if (snapshot != null
            && TypingGuardPolicy.IsSnapshotFresh(
                snapshot.Foreground == foreground,
                snapshot.Version == _monitor.Version,
                Environment.TickCount64 - snapshot.Ticks,
                SnapshotMaxAgeMs))
        {
            return snapshot.SkipProcess;
        }

        // Stale or unknown focus state: pass the shortcut through instead of scrolling a skipped app.
        _monitor.RequestRefresh();
        return true;
    }

    // Hook path: reads only the cached snapshot and falls back to plain-key pass-through
    // while the worker refreshes a missing or stale snapshot.
    public ContextDecision GetContextDecision(bool paused)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var snapshot = _monitor.Snapshot;
        if (snapshot?.Context is { } context
            && TypingGuardPolicy.IsSnapshotUsable(
                snapshot.Foreground == foreground,
                LayoutMatches(snapshot, foreground),
                snapshot.Version == _monitor.Version,
                Environment.TickCount64 - snapshot.Ticks,
                SnapshotMaxAgeMs))
        {
            return ContextPolicy.Evaluate(context with { Paused = paused });
        }

        _monitor.RequestRefresh();
        return new ContextDecision(ContextAction.PassPlainKeys, ContextReason.None, true);
    }

    public void Refresh()
    {
        if (!_disposed)
        {
            _monitor.NotifyChanged();
        }
    }

    public Keymap? Keymap
    {
        get
        {
            var foreground = NativeMethods.GetForegroundWindow();
            var snapshot = _monitor.Snapshot;
            if (snapshot?.Keymap is { } keymap
                && TypingGuardPolicy.IsSnapshotUsable(
                    snapshot.Foreground == foreground,
                    LayoutMatches(snapshot, foreground),
                    snapshot.Version == _monitor.Version,
                    Environment.TickCount64 - snapshot.Ticks,
                    SnapshotMaxAgeMs))
            {
                return keymap;
            }

            _monitor.RequestRefresh();
            return null;
        }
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

        if (snapshot.Foreground == foreground)
        {
            if (snapshot.ImeActive || snapshot.ElevatedAboveSelf)
            {
                return true;
            }

            if (!LayoutMatches(snapshot, threadId))
            {
                _monitor.RequestRefresh();
                return true;
            }
        }

        if (snapshot.Foreground == foreground
            && snapshot.Version == _monitor.Version
            && snapshot.SkipProcess)
        {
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

        if (_monitor.RefreshIntervalMs > 0
            && Environment.TickCount64 - snapshot.Ticks > _monitor.RefreshIntervalMs)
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
            _monitor.RequestRefresh();
            return;
        }

        if (snapshot.ImeActive || snapshot.ElevatedAboveSelf)
        {
            return;
        }

        if (!LayoutMatches(snapshot, threadId))
        {
            _monitor.RequestRefresh();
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
            if (eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE)
            {
                if (idObject != NativeMethods.OBJID_WINDOW
                    || idChild != NativeMethods.CHILDID_SELF
                    || hwnd == IntPtr.Zero
                    || hwnd != NativeMethods.GetForegroundWindow())
                {
                    return;
                }

                _monitor.NotifyChanged();
                return;
            }

            if (eventType is NativeMethods.EVENT_SYSTEM_MOVESIZEEND
                or NativeMethods.EVENT_SYSTEM_MINIMIZESTART
                or NativeMethods.EVENT_SYSTEM_MINIMIZEEND)
            {
                _monitor.NotifyChanged();
                return;
            }

            if (eventType != NativeMethods.EVENT_SYSTEM_FOREGROUND
                && eventType != NativeMethods.EVENT_OBJECT_FOCUS)
            {
                return;
            }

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
            if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
            {
                ForegroundChanged?.Invoke();
            }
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

    private static bool LayoutMatches(FocusState snapshot, IntPtr foreground)
    {
        if (foreground == IntPtr.Zero)
        {
            return snapshot.Hkl == 0 && snapshot.HostedThreadId == 0;
        }

        return LayoutMatches(snapshot, NativeMethods.GetWindowThreadProcessId(foreground, out _));
    }

    private static bool LayoutMatches(FocusState snapshot, uint threadId)
    {
        if (threadId == 0)
        {
            return snapshot.Hkl == 0 && snapshot.HostedThreadId == 0;
        }

        if (snapshot.Hkl != NativeMethods.GetKeyboardLayout(threadId).ToInt64())
        {
            return false;
        }

        return snapshot.HostedThreadId == 0
            || snapshot.HostedHkl == NativeMethods.GetKeyboardLayout(snapshot.HostedThreadId).ToInt64();
    }

    // Worker-only heuristic: a non-minimized window covering its whole monitor acts as a fullscreen cover.
    private static bool IsFullscreenCover(IntPtr foreground, string windowClass)
    {
        if (foreground == IntPtr.Zero
            || NativeMethods.IsIconic(foreground)
            || ShellWindowClasses.Contains(windowClass))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(foreground, out var rect)
            || rect.Right <= rect.Left
            || rect.Bottom <= rect.Top)
        {
            return false;
        }

        var bounds = Monitors.FromWindow(foreground).Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return false;
        }

        return rect.Left <= bounds.X
            && rect.Top <= bounds.Y
            && rect.Right >= bounds.Right
            && rect.Bottom >= bounds.Bottom;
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

    private static IntPtr GetThreadHkl(uint threadId)
    {
        if (threadId == 0)
        {
            return IntPtr.Zero;
        }

        try
        {
            return NativeMethods.GetKeyboardLayout(threadId);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    // Worker-only: resolving an IME layout allocates and calls IMM32, so cache per HKL.
    private static bool IsImeLayout(IntPtr layout)
    {
        if (layout == IntPtr.Zero)
        {
            return false;
        }

        var key = layout.ToInt64();
        if (ImeLayoutCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        bool resolved;
        try
        {
            var name = new StringBuilder(256);
            resolved = NativeMethods.ImmGetIMEFileNameW(layout, name, name.Capacity) > 0;
        }
        catch
        {
            resolved = false;
        }

        if (ImeLayoutCache.Count > 64)
        {
            ImeLayoutCache.Clear();
        }

        ImeLayoutCache[key] = resolved;
        return resolved;
    }

    private sealed record FocusState(
        IntPtr Foreground,
        IntPtr FocusHwnd,
        long Version,
        long Ticks,
        bool SkipProcess,
        bool PassThrough,
        bool Editable,
        FocusKind Kind,
        bool ImeActive = false,
        bool ElevatedAboveSelf = false,
        long Hkl = 0,
        uint HostedThreadId = 0,
        long HostedHkl = 0,
        ContextInput? Context = null,
        Keymap? Keymap = null);

    // One warm worker keeps a UI Automation client and publishes an immutable
    // snapshot of the foreground/focus state. WinEvent focus changes wake it;
    // callers only read the snapshot and never wait.
    private sealed class FocusMonitor : IDisposable
    {
        private readonly Func<AppSettings> _getSettings;
        private readonly Action _onForegroundChanged;
        private readonly long _refreshIntervalMs;
        private readonly object _lifecycleLock = new();
        private readonly AutoResetEvent _wake = new(false);
        private readonly List<Worker> _abandoned = new();
        private Worker? _worker;
        private AutoResetEvent? _fallbackStop;
        private Thread? _fallbackThread;
        private FocusState? _snapshot;
        private long _version;
        private long _blurForeground;
        private long _blurFocusHwnd;
        private int _blurRequested;
        private int _disposed;

        public FocusMonitor(Func<AppSettings> getSettings, bool eventsAvailable, Action onForegroundChanged)
        {
            _getSettings = getSettings;
            _onForegroundChanged = onForegroundChanged;
            _refreshIntervalMs = eventsAvailable ? 0 : FallbackRefreshIntervalMs;
            _worker = new Worker(this);
            _wake.Set();
            if (!eventsAvailable)
            {
                var stop = new AutoResetEvent(false);
                _fallbackStop = stop;
                _fallbackThread = new Thread(() => FallbackLoop(stop))
                {
                    IsBackground = true,
                    Name = "KeyPeck TypingGuard Fallback",
                };
                _fallbackThread.Start();
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"TypingGuard fallback refresh every {FallbackRefreshIntervalMs} ms");
                }
            }
        }

        public FocusState? Snapshot => Volatile.Read(ref _snapshot);

        public long Version => Volatile.Read(ref _version);

        public long RefreshIntervalMs => _refreshIntervalMs;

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
            AutoResetEvent? fallbackStop;
            Thread? fallbackThread;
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
                fallbackStop = _fallbackStop;
                fallbackThread = _fallbackThread;
                _fallbackStop = null;
                _fallbackThread = null;
            }

            fallbackStop?.Set();
            try
            {
                if (fallbackThread != null)
                {
                    fallbackThread.Join(1000);
                }
            }
            finally
            {
                try
                {
                    fallbackStop?.Dispose();
                }
                catch
                {
                }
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

        private void FallbackLoop(AutoResetEvent stop)
        {
            try
            {
                var lastForeground = NativeMethods.GetForegroundWindow();
                while (!stop.WaitOne(FallbackRefreshIntervalMs))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        return;
                    }

                    var foreground = NativeMethods.GetForegroundWindow();
                    if (foreground != lastForeground)
                    {
                        lastForeground = foreground;
                        NotifyChanged();
                        try
                        {
                            _onForegroundChanged();
                        }
                        catch
                        {
                        }

                        continue;
                    }

                    RequestRefresh();
                }
            }
            catch (ObjectDisposedException)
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
            if (worker != null && worker.IsAlive && !worker.IsHung())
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
                if (worker != null && worker.IsAlive && !worker.IsHung())
                {
                    return;
                }

                // Prune workers that actually exited before counting live abandoned ones.
                _abandoned.RemoveAll(static item => !item.IsAlive);
                if (worker != null)
                {
                    if (worker.IsAlive && _abandoned.Count >= MaxAbandonedWorkers)
                    {
                        return;
                    }

                    worker.Abandon();
                    if (worker.IsAlive)
                    {
                        _abandoned.Add(worker);
                    }

                    _worker = null;
                }

                if (_abandoned.Count >= MaxAbandonedWorkers)
                {
                    return;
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

                        try
                        {
                            if (Interlocked.Exchange(ref _monitor._blurRequested, 0) != 0)
                            {
                                Volatile.Write(ref _busySinceTicks, Environment.TickCount64);
                                try
                                {
                                    if (!_abandoned)
                                    {
                                        BlurFocusedEdit();
                                    }
                                }
                                finally
                                {
                                    Volatile.Write(ref _busySinceTicks, 0);
                                }
                            }

                            if (!_abandoned)
                            {
                                ProbeLoop();
                            }
                        }
                        catch
                        {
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
                    FocusState state;
                    Volatile.Write(ref _busySinceTicks, Environment.TickCount64);
                    try
                    {
                        state = Probe(version);
                    }
                    finally
                    {
                        Volatile.Write(ref _busySinceTicks, 0);
                    }

                    if (_abandoned)
                    {
                        return;
                    }

                    // Stamp publication time after a slow probe so staleness reflects the publish, not probe start.
                    Volatile.Write(ref _monitor._snapshot, state with { Ticks = Environment.TickCount64 });
                    if (Volatile.Read(ref _monitor._version) == version)
                    {
                        return;
                    }

                    // Let a burst of focus events settle before probing again.
                    Thread.Sleep(10);
                }
            }

            private FocusState Probe(long version)
            {
                var foreground = NativeMethods.GetForegroundWindow();
                var now = Environment.TickCount64;
                var settings = _monitor._getSettings();
                if (foreground == IntPtr.Zero)
                {
                    return new FocusState(
                        IntPtr.Zero,
                        IntPtr.Zero,
                        version,
                        now,
                        true,
                        true,
                        false,
                        FocusKind.Unknown,
                        Context: CreateContext(settings),
                        Keymap: CreateKeymap(settings, WindowsKeyboardLayout.UsFallback));
                }

                var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var framePid);
                if (framePid == Environment.ProcessId)
                {
                    var ownHkl = GetThreadHkl(threadId);
                    return new FocusState(
                        foreground,
                        IntPtr.Zero,
                        version,
                        now,
                        true,
                        true,
                        false,
                        FocusKind.Unknown,
                        Hkl: ownHkl.ToInt64(),
                        Context: CreateContext(settings),
                        Keymap: CreateKeymap(
                            settings,
                            ownHkl != IntPtr.Zero ? WindowsKeyboardLayout.ForHkl(ownHkl) : WindowsKeyboardLayout.UsFallback));
                }

                var focusHwnd = GetFocusHwnd(threadId);
                var framePidInt = (int)framePid;
                var foregroundHkl = GetThreadHkl(threadId);
                var appPid = ProcessResolver.ResolveAppProcessId(
                    foreground,
                    framePidInt,
                    out _,
                    out var hostedThreadId);
                var hostedHkl = hostedThreadId != 0 ? GetThreadHkl(hostedThreadId) : IntPtr.Zero;
                var imeActive = IsImeLayout(foregroundHkl) || IsImeLayout(hostedHkl);
                var elevatedAboveSelf = ProcessResolver.IsElevatedAboveSelf(framePidInt);
                var hkl = foregroundHkl.ToInt64();
                var hostedHklValue = hostedHkl.ToInt64();
                var layout = WindowsKeyboardLayout.ForHkl(hostedHkl != IntPtr.Zero ? hostedHkl : foregroundHkl);
                var keymap = CreateKeymap(settings, layout);
                var processName = ProcessNames.GetName(appPid);
                var appMode = settings.GetExplicitAppMode(processName);
                var windowClass = NativeMethods.GetClassName(foreground);
                var isTerminal = ContextDetectors.IsTerminal(processName, windowClass);
                var isRemote = ContextDetectors.IsRemoteOrVm(processName);
                var stickyOrFilter = NativeMethods.AreStickyOrFilterKeysOn();
                var fullscreenCover = IsFullscreenCover(foreground, windowClass);
                var screenReaderRunning = ScreenReaderDetector.IsRunning();
                var context = CreateContext(
                    settings,
                    appMode,
                    isTerminal: isTerminal,
                    isRemoteOrVm: isRemote,
                    imeActive: imeActive,
                    stickyOrFilterKeys: stickyOrFilter,
                    elevatedAboveSelf: elevatedAboveSelf,
                    fullscreenCover: fullscreenCover,
                    screenReaderRunning: screenReaderRunning);
                if (appMode == AppMode.Skip)
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write($"TypingGuard skip process={processName} appPid={appPid} framePid={framePid} context={context}");
                    }

                    return new FocusState(
                        foreground,
                        focusHwnd,
                        version,
                        now,
                        true,
                        true,
                        false,
                        FocusKind.Unknown,
                        imeActive,
                        elevatedAboveSelf,
                        hkl,
                        hostedThreadId,
                        hostedHklValue,
                        context,
                        keymap);
                }

                var legacyClass = GetLegacyFocusClass(focusHwnd);
                if (TypingGuardPolicy.IsLegacyEditClass(legacyClass))
                {
                    if (DebugLog.Enabled)
                    {
                        DebugLog.Write($"TypingGuard legacy edit process={processName} class={legacyClass} context={context}");
                    }

                    return new FocusState(
                        foreground,
                        focusHwnd,
                        version,
                        now,
                        false,
                        true,
                        !imeActive && !elevatedAboveSelf,
                        FocusKind.Edit,
                        imeActive,
                        elevatedAboveSelf,
                        hkl,
                        hostedThreadId,
                        hostedHklValue,
                        context,
                        keymap);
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
                                var elementPid = UiaClient.GetCurrentProcessId(element);
                                if (elementPid == appPid || elementPid == framePidInt)
                                {
                                    kind = MapKind(UiaClient.GetCurrentControlType(element));
                                    if (kind == FocusKind.Document)
                                    {
                                        editableDocument = UiaEditor.IsEditableDocument(element);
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

                var snapshot = new FocusSnapshot(
                    kind,
                    legacyClass,
                    EditableDocument: editableDocument,
                    ImeActive: imeActive,
                    ElevatedAboveSelf: elevatedAboveSelf,
                    Context: context);
                var pass = TypingGuardPolicy.ShouldPassThrough(snapshot);
                var editable = TypingGuardPolicy.IsEditableText(snapshot);
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"TypingGuard process={processName} appPid={appPid} framePid={framePid} class={windowClass} legacy={legacyClass} kind={kind} editableDoc={editableDocument} ime={imeActive} elevated={elevatedAboveSelf} terminal={isTerminal} remote={isRemote} stickyFilter={stickyOrFilter} fullscreen={fullscreenCover} screenReader={screenReaderRunning} appMode={appMode} pass={pass} editable={editable}");
                }

                return new FocusState(
                    foreground,
                    focusHwnd,
                    version,
                    now,
                    false,
                    pass,
                    editable,
                    kind,
                    imeActive,
                    elevatedAboveSelf,
                    hkl,
                    hostedThreadId,
                    hostedHklValue,
                    context,
                    keymap);
            }

            private static Keymap? CreateKeymap(AppSettings settings, IKeyboardLayout layout)
            {
                try
                {
                    return new Keymap(settings, layout, WindowsKeyboardLayout.UsFallback);
                }
                catch
                {
                    return null;
                }
            }

            private static ContextInput CreateContext(
                AppSettings settings,
                AppMode? appMode = null,
                bool isTerminal = false,
                bool isRemoteOrVm = false,
                bool imeActive = false,
                bool stickyOrFilterKeys = false,
                bool elevatedAboveSelf = false,
                bool fullscreenCover = false,
                bool screenReaderRunning = false) =>
                new(
                    Paused: false,
                    Profile: settings.Profile,
                    AppMode: appMode,
                    AutoPauseForScreenReader: settings.AutoPauseForScreenReader,
                    IsTerminal: isTerminal,
                    IsRemoteOrVm: isRemoteOrVm,
                    ImeActive: imeActive,
                    StickyOrFilterKeys: stickyOrFilterKeys,
                    ElevatedAboveSelf: elevatedAboveSelf,
                    FullscreenCover: fullscreenCover,
                    ScreenReaderRunning: screenReaderRunning);

            private void BlurFocusedEdit()
            {
                var foreground = new IntPtr(Volatile.Read(ref _monitor._blurForeground));
                var expectedFocus = new IntPtr(Volatile.Read(ref _monitor._blurFocusHwnd));
                if (foreground == IntPtr.Zero || _abandoned || Volatile.Read(ref _monitor._disposed) != 0)
                {
                    return;
                }

                try
                {
                    // Let the app process Escape first; if it moved focus itself, skip the blur.
                    Thread.Sleep(20);
                    if (_abandoned
                        || Volatile.Read(ref _monitor._disposed) != 0
                        || NativeMethods.GetForegroundWindow() != foreground)
                    {
                        return;
                    }

                    var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out var foregroundPid);
                    if (foregroundPid == 0 || GetFocusHwnd(threadId) != expectedFocus)
                    {
                        return;
                    }

                    var framePid = (int)foregroundPid;
                    var appPid = ProcessResolver.ResolveAppProcessId(foreground, framePid);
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
                        var focusedPid = UiaClient.GetCurrentProcessId(focused);
                        if ((focusedPid != appPid && focusedPid != framePid)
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
                                if (_abandoned
                                    || Volatile.Read(ref _monitor._disposed) != 0
                                    || NativeMethods.GetForegroundWindow() != foreground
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

                return kind == FocusKind.Document && UiaEditor.IsEditableDocument(element);
            }

            private bool TryFindBlurTarget(IntPtr root, IntPtr focused, out IntPtr target)
            {
                target = IntPtr.Zero;
                var conditions = new List<IntPtr>();
                try
                {
                    var focusable = AddCondition(
                        conditions,
                        _uia!.CreatePropertyCondition(UIA_PropertyIds.UIA_IsKeyboardFocusablePropertyId, true));
                    var enabled = AddCondition(
                        conditions,
                        _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsEnabledPropertyId, true));
                    var onscreen = AddCondition(
                        conditions,
                        _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_IsOffscreenPropertyId, false));
                    if (focusable == IntPtr.Zero || enabled == IntPtr.Zero || onscreen == IntPtr.Zero)
                    {
                        return false;
                    }

                    var focusableEnabled = AddCondition(conditions, _uia.CreateAndCondition(focusable, enabled));
                    var baseCondition = AddCondition(conditions, _uia.CreateAndCondition(focusableEnabled, onscreen));
                    if (baseCondition == IntPtr.Zero)
                    {
                        return false;
                    }

                    foreach (var typeId in FocusBlurPolicy.TargetTypeOrder)
                    {
                        IntPtr typeCondition = IntPtr.Zero;
                        IntPtr condition = IntPtr.Zero;
                        IntPtr candidate = IntPtr.Zero;
                        try
                        {
                            typeCondition = _uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, typeId);
                            if (typeCondition == IntPtr.Zero)
                            {
                                continue;
                            }

                            condition = _uia.CreateAndCondition(baseCondition, typeCondition);
                            if (condition == IntPtr.Zero)
                            {
                                continue;
                            }

                            candidate = UiaClient.FindFirst(root, TreeScope.TreeScope_Descendants, condition);
                            if (candidate == IntPtr.Zero)
                            {
                                continue;
                            }

                            if (_uia.CompareElements(focused, candidate))
                            {
                                continue;
                            }

                            target = candidate;
                            candidate = IntPtr.Zero;
                            return true;
                        }
                        finally
                        {
                            ComRelease.Release(candidate);
                            ComRelease.Release(condition);
                            ComRelease.Release(typeCondition);
                        }
                    }

                    return false;
                }
                finally
                {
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
