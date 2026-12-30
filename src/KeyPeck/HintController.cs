using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class HintController : IDisposable
{
    private const int ScanTimeoutMilliseconds = 2500;
    private const int ActionDelayMilliseconds = 40;
    private const uint ForegroundTimerId = 1;
    private const string FallbackNoticeMessage = "No accessible controls — grid mode";

    private readonly UiDispatcher _dispatcher;
    private readonly IntPtr _timerWindow;
    private readonly UiaScanner _scanner;
    private readonly ActionExecutor _executor;
    private readonly OverlayManager _overlays;
    private readonly MouseHook _mouseHook;
    private readonly Func<AppSettings> _getSettings;
    private readonly HintSessionState _session = new();

    private int _startPending;
    private volatile bool _paused;
    private IntPtr _foregroundHwnd;
    private IntPtr _hintOriginHwnd;
    private long _hintOriginVersion;
    private long _sessionContextVersion;
    private Keymap _sessionKeymap = Keymap.UsDefault;
    private MonitorInfo? _activeMonitor;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource _actionCts = new();
    private IReadOnlyList<HintTarget> _targets = Array.Empty<HintTarget>();
    private IReadOnlyList<string> _labels = Array.Empty<string>();
    private HintMatcher? _matcher;
    private IReadOnlyList<GridCell> _gridCells = Array.Empty<GridCell>();
    private HintMatcher? _gridMatcher;
    private IReadOnlyList<GridCell> _subgridCells = Array.Empty<GridCell>();
    private HintMatcher? _subgridMatcher;
    private GridCell _selectedCell;
    private int _nudgeMonitorNumber = 1;
    private int _nudgeX;
    private int _nudgeY;
    private bool _fallbackNoticeRaised;

    public HintController(
        UiDispatcher dispatcher,
        IntPtr timerWindow,
        UiaScanner scanner,
        ActionExecutor executor,
        OverlayManager overlays,
        MouseHook mouseHook,
        Func<AppSettings> getSettings)
    {
        _dispatcher = dispatcher;
        _timerWindow = timerWindow;
        _scanner = scanner;
        _executor = executor;
        _overlays = overlays;
        _mouseHook = mouseHook;
        _getSettings = getSettings;
        _mouseHook.CancelRequested = () => _dispatcher.Post(Cancel);
    }

    public bool IsActive => _session.IsActive;

    public bool IsPaused => _paused;

    public OverlayMode Mode => _session.Phase switch
    {
        HintPhase.Scanning => OverlayMode.Scanning,
        HintPhase.Hints => OverlayMode.Hints,
        HintPhase.Grid => OverlayMode.Grid,
        HintPhase.Nudge => OverlayMode.Nudge,
        _ when Volatile.Read(ref _startPending) != 0 && !_paused => OverlayMode.Scanning,
        _ => OverlayMode.None,
    };

    public Action? ForegroundChanged { get; set; }

    public Func<long>? GetContextVersion { get; set; }

    public Func<bool, ContextDecision>? GetContextDecision { get; set; }

    public event Action<string>? StatusNotice;

    private AppSettings _settings => _getSettings();

    public void RequestHintMode(IntPtr originHwnd, long contextVersion)
    {
        if (_paused || _session.IsActive)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _startPending, 1, 0) != 0)
        {
            return;
        }

        _hintOriginHwnd = originHwnd;
        _hintOriginVersion = contextVersion;
        try
        {
            _dispatcher.Post(StartHintMode);
        }
        catch
        {
            Interlocked.Exchange(ref _startPending, 0);
            _hintOriginHwnd = IntPtr.Zero;
            _hintOriginVersion = 0;
            throw;
        }
    }

    public void RequestCancel()
    {
        _dispatcher.Post(Cancel);
    }

    public void RequestScroll(bool down, bool center, IntPtr origin)
    {
        _dispatcher.Post(() =>
        {
            if (!_session.IsActive
                && !_paused
                && origin != IntPtr.Zero
                && NativeMethods.GetForegroundWindow() == origin)
            {
                _executor.Scroll(down, center, origin);
            }
        });
    }

    public void RequestNavigate(bool back, IntPtr originHwnd, long contextVersion)
    {
        _dispatcher.Post(() =>
        {
            if (!_session.IsActive && IsActionOriginValid(originHwnd, contextVersion))
            {
                _executor.Navigate(back);
            }
        });
    }

    public void RequestFocusInput(IntPtr originHwnd, long contextVersion)
    {
        _dispatcher.Post(() =>
        {
            if (!_session.IsActive && IsActionOriginValid(originHwnd, contextVersion))
            {
                _ = _executor.FocusFirstInputAsync(originHwnd, _actionCts.Token);
            }
        });
    }

    public void HandleHookKey(int vkCode, bool shift, bool alt)
    {
        if (IsActive || (Volatile.Read(ref _startPending) != 0 && !_paused))
        {
            _dispatcher.Post(() =>
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"HandleHookKey vk=0x{vkCode:X2} phase={_session.Phase}");
                }

                ProcessKey(vkCode, shift, alt);
            });
        }
    }

    public void TogglePause()
    {
        _paused = !_paused;
        if (_paused)
        {
            Cancel();
        }
    }

    public void OnForegroundTimer()
    {
        var current = NativeMethods.GetForegroundWindow();
        if (_session.IsActive && current != _foregroundHwnd)
        {
            DebugLog.Write($"Foreground changed 0x{_foregroundHwnd.ToInt64():X} -> 0x{current.ToInt64():X}; cancelling");
            Cancel();
            try
            {
                ForegroundChanged?.Invoke();
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        SetInactive();
        InvalidatePendingActions();
        _actionCts.Dispose();
        _mouseHook.CancelRequested = null;
    }

    private void InvalidatePendingActions()
    {
        _executor.InvalidatePendingActions();
        var previous = _actionCts;
        _actionCts = new CancellationTokenSource();
        try
        {
            previous.Cancel();
        }
        catch
        {
        }

        previous.Dispose();
    }

    private void StartHintMode()
    {
        if (Interlocked.Exchange(ref _startPending, 0) == 0)
        {
            return;
        }

        var originHwnd = _hintOriginHwnd;
        var contextVersion = _hintOriginVersion;
        _hintOriginHwnd = IntPtr.Zero;
        _hintOriginVersion = 0;
        try
        {
            if (_paused || _session.IsActive)
            {
                DebugLog.Write($"StartHintMode ignored paused={_paused} active={IsActive}");
                return;
            }

            if (!IsHintOriginValid(originHwnd, contextVersion))
            {
                DebugLog.Write("StartHintMode ignored: origin changed or context invalid");
                return;
            }

            InvalidatePendingActions();
            var foregroundHwnd = originHwnd;
            if (foregroundHwnd == IntPtr.Zero)
            {
                DebugLog.Write("StartHintMode ignored: no foreground window");
                return;
            }

            _sessionKeymap = new Keymap(
                _getSettings(),
                WindowsKeyboardLayout.ForWindow(foregroundHwnd),
                UsKeyboardLayout.Instance);
            var generation = _session.TryStart();
            if (generation == 0)
            {
                return;
            }

            _fallbackNoticeRaised = false;
            var activeMonitor = _overlays.GetMonitorForWindow(foregroundHwnd);
            _foregroundHwnd = foregroundHwnd;
            _sessionContextVersion = contextVersion;
            _activeMonitor = activeMonitor;
            DebugLog.Write($"StartHintMode foreground=0x{foregroundHwnd.ToInt64():X} monitor={activeMonitor.Bounds}");
            _scanCts?.Cancel();
            _scanCts = new CancellationTokenSource();
            _mouseHook.Install();
            NativeMethods.SetTimer(_timerWindow, new UIntPtr(ForegroundTimerId), 150, IntPtr.Zero);

            var cts = _scanCts;
            _ = RunScanAsync(generation, foregroundHwnd, cts);
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("StartHintMode", ex);
            SetInactive();
        }
    }

    private async Task RunScanAsync(int generation, IntPtr foregroundHwnd, CancellationTokenSource cts)
    {
        try
        {
            long scanWindow = 0;
            var scanTask = _scanner.ScanAsync(
                foregroundHwnd,
                cts.Token,
                hwnd => Volatile.Write(ref scanWindow, hwnd.ToInt64()));
            var completed = await Task.WhenAny(scanTask, Task.Delay(ScanTimeoutMilliseconds, cts.Token)).ConfigureAwait(false);
            if (!_session.IsCurrent(generation, HintPhase.Scanning))
            {
                Observe(scanTask);
                return;
            }

            if (completed != scanTask)
            {
                if (completed.IsCanceled || cts.IsCancellationRequested)
                {
                    Observe(scanTask);
                    return;
                }

                cts.Cancel();
                Observe(scanTask);
                _scanner.Quarantine(foregroundHwnd);
                var activeWindow = new IntPtr(Volatile.Read(ref scanWindow));
                if (activeWindow != IntPtr.Zero && activeWindow != foregroundHwnd)
                {
                    _scanner.Quarantine(activeWindow);
                }

                DebugLog.Write($"Scan timed out; quarantined foreground and window 0x{activeWindow.ToInt64():X} and falling back to grid");
                PostGridFallback(generation, foregroundHwnd);
                return;
            }

            IReadOnlyList<HintTarget>? targets;
            try
            {
                targets = await scanTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                targets = Array.Empty<HintTarget>();
            }

            if (targets == null)
            {
                DebugLog.Write("Scan busy; falling back to grid");
                PostGridFallback(generation, foregroundHwnd);
                return;
            }

            _dispatcher.Post(() => OnScanCompleted(generation, foregroundHwnd, targets));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            PostGridFallback(generation, foregroundHwnd);
        }
    }

    private void PostGridFallback(int generation, IntPtr foregroundHwnd)
    {
        _dispatcher.Post(() =>
        {
            if (!_session.IsCurrent(generation, HintPhase.Scanning))
            {
                return;
            }

            if (!_session.CanShowScanResult(generation, NativeMethods.GetForegroundWindow().ToInt64(), foregroundHwnd.ToInt64())
                || !IsHintOriginValid(foregroundHwnd, _sessionContextVersion))
            {
                DebugLog.Write("Scan fallback dropped: foreground or context changed");
                Cancel();
                return;
            }

            RaiseFallbackNotice();
            EnterGrid(generation);
        });
    }

    private void RaiseFallbackNotice()
    {
        if (_fallbackNoticeRaised)
        {
            return;
        }

        _fallbackNoticeRaised = true;
        DebugLog.Write("Automatic grid fallback");
        try
        {
            StatusNotice?.Invoke(FallbackNoticeMessage);
        }
        catch
        {
        }
    }

    private void OnScanCompleted(int generation, IntPtr foregroundHwnd, IReadOnlyList<HintTarget> targets)
    {
        if (!_session.IsCurrent(generation, HintPhase.Scanning))
        {
            return;
        }

        if (!_session.CanShowScanResult(generation, NativeMethods.GetForegroundWindow().ToInt64(), foregroundHwnd.ToInt64())
            || !IsHintOriginValid(foregroundHwnd, _sessionContextVersion))
        {
            DebugLog.Write("Scan result dropped: foreground or context changed");
            Cancel();
            return;
        }

        DebugLog.Write($"Scan complete targets={targets.Count}");
        if (targets.Count == 0)
        {
            RaiseFallbackNotice();
            EnterGrid(generation);
            return;
        }

        _targets = targets;
        _labels = HintLabels.Generate(targets.Count);
        _matcher = new HintMatcher(_labels);
        _session.SetPhase(generation, HintPhase.Hints);
        if (DebugLog.Enabled)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                DebugLog.Write($"Target {i} label={_labels[i]} type={target.ControlTypeName} fg={target.IsForeground} window=0x{target.WindowHandle.ToInt64():X} point={target.ClickX},{target.ClickY}");
            }
        }

        try
        {
            if (!_overlays.ShowHints(_targets, _labels, _matcher.Prefix, badgeScale: _settings.BadgeScale))
            {
                DebugLog.Write("ShowHints returned false");
                Cancel();
            }
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("ShowHints failed: " + ex.GetType().Name);
            }

            Cancel();
        }
    }

    private void EnterGrid(int generation)
    {
        if (!_session.IsActive || generation != _session.Generation || _activeMonitor == null)
        {
            Cancel();
            return;
        }

        _gridCells = GridLayout.Create(_activeMonitor.Bounds);
        _gridMatcher = new HintMatcher(_gridCells.Select(cell => cell.Label).ToList());
        ClearNudgeState();
        _session.SetPhase(generation, HintPhase.Grid);
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"EnterGrid cells={_gridCells.Count}");
        }

        try
        {
            if (!_overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix, badgeScale: _settings.BadgeScale))
            {
                DebugLog.Write("ShowGrid returned false");
                Cancel();
            }
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("ShowGrid failed: " + ex.GetType().Name);
            }

            Cancel();
        }
    }

    private void ProcessKey(int vk, bool shift, bool alt)
    {
        if (vk == NativeMethods.VK_ESCAPE)
        {
            Cancel();
            return;
        }

        var phase = _session.Phase;
        if (phase == HintPhase.Idle)
        {
            return;
        }

        if (DebugLog.Enabled)
        {
            DebugLog.Write($"ProcessKey vk=0x{vk:X2} phase={phase}");
        }

        switch (phase)
        {
            case HintPhase.Scanning:
                if (_sessionKeymap.MatchesGridKey(vk, ModifiersFromShiftAlt(shift, alt)))
                {
                    _scanCts?.Cancel();
                    EnterGrid(_session.Generation);
                }

                break;

            case HintPhase.Hints:
                ProcessHintsKey(vk, shift, alt);
                break;

            case HintPhase.Grid:
                ProcessGridKey(vk, alt);
                break;

            case HintPhase.Nudge:
                ProcessNudgeKey(vk, shift, alt);
                break;
        }
    }

    private static ModifierKeys ModifiersFromShiftAlt(bool shift, bool alt) =>
        (shift ? ModifierKeys.Shift : ModifierKeys.None)
        | (alt ? ModifierKeys.Alt : ModifierKeys.None);

    private void ProcessHintsKey(int vk, bool shift, bool alt)
    {
        if (_matcher == null)
        {
            Cancel();
            return;
        }

        if (vk == NativeMethods.VK_BACK)
        {
            if (_matcher.Backspace())
            {
                ShowHintMatches();
            }
            else
            {
                Cancel();
            }

            return;
        }

        if (_sessionKeymap.MatchesGridKey(vk, ModifiersFromShiftAlt(shift, alt)))
        {
            EnterGrid(_session.Generation);
            return;
        }

        if (!_sessionKeymap.TryGetLabelCharacter(vk, out var label))
        {
            return;
        }

        switch (_matcher.Type(char.ToUpperInvariant(label)))
        {
            case HintKeyResult.Ignored:
                return;
            case HintKeyResult.NoMatch:
                Cancel();
                return;
            case HintKeyResult.Updated:
                ShowHintMatches();
                return;
            case HintKeyResult.Completed:
                var rightClick = shift;
                var singleClick = !shift && alt;
                CompleteHint(_matcher.CompletedIndex ?? -1, rightClick, singleClick);
                return;
        }
    }

    private void ShowHintMatches()
    {
        if (_matcher == null)
        {
            return;
        }

        var visible = new HashSet<int>(_matcher.VisibleIndices);
        try
        {
            if (!_overlays.ShowHints(_targets, _labels, _matcher.Prefix, visible, _settings.BadgeScale))
            {
                DebugLog.Write("ShowHints returned false");
                Cancel();
            }
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("ShowHints failed: " + ex.GetType().Name);
            }

            Cancel();
        }
    }

    private void ProcessGridKey(int vk, bool alt)
    {
        if (_gridMatcher == null || _activeMonitor == null)
        {
            Cancel();
            return;
        }

        if (vk == NativeMethods.VK_BACK)
        {
            if (_gridMatcher.Backspace())
            {
                ShowGridMatches();
            }
            else
            {
                Cancel();
            }

            return;
        }

        if (!_sessionKeymap.TryGetLabelCharacter(vk, out var label))
        {
            return;
        }

        // n is absent from HintLabels.Alphabet, so it cannot shadow any grid label; m stays typeable.
        if (label == 'n' && !alt)
        {
            CycleMonitorToGrid();
            return;
        }

        switch (_gridMatcher.Type(char.ToUpperInvariant(label)))
        {
            case HintKeyResult.Ignored:
                return;
            case HintKeyResult.NoMatch:
                Cancel();
                return;
            case HintKeyResult.Updated:
                ShowGridMatches();
                return;
            case HintKeyResult.Completed:
                StartNudge(_gridMatcher.CompletedIndex ?? -1);
                return;
        }
    }

    private void ShowGridMatches()
    {
        if (_gridMatcher == null || _activeMonitor == null)
        {
            return;
        }

        var visible = new HashSet<int>(_gridMatcher.VisibleIndices);
        try
        {
            if (!_overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix, visible, _settings.BadgeScale))
            {
                DebugLog.Write("ShowGrid returned false");
                Cancel();
            }
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("ShowGrid failed: " + ex.GetType().Name);
            }

            Cancel();
        }
    }

    private void StartNudge(int cellIndex)
    {
        if (cellIndex < 0 || cellIndex >= _gridCells.Count || _activeMonitor == null)
        {
            Cancel();
            return;
        }

        var cell = _gridCells[cellIndex];
        _selectedCell = cell;
        _nudgeMonitorNumber = GetMonitorNumber(_activeMonitor);
        (_nudgeX, _nudgeY) = GridLayout.CenterOf(cell.Bounds);
        NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
        if (_settings.SubgridInNudge)
        {
            _subgridCells = GridLayout.CreateSubgrid(cell.Bounds);
            _subgridMatcher = new HintMatcher(_subgridCells.Select(subgridCell => subgridCell.Label).ToList());
        }
        else
        {
            _subgridCells = Array.Empty<GridCell>();
            _subgridMatcher = null;
        }

        _session.SetPhase(_session.Generation, HintPhase.Nudge);
        RenderNudge();
    }

    private void RenderNudge()
    {
        if (_activeMonitor == null)
        {
            Cancel();
            return;
        }

        var hud = NudgeHudLayout.Create(
            _activeMonitor.Bounds,
            _selectedCell.Bounds,
            _nudgeX,
            _nudgeY,
            _selectedCell.Label,
            _nudgeMonitorNumber,
            _activeMonitor.DpiScaleX,
            _activeMonitor.DpiScaleY,
            _settings.BadgeScale);
        var prefix = _subgridMatcher?.Prefix ?? string.Empty;
        var visible = _subgridMatcher != null ? new HashSet<int>(_subgridMatcher.VisibleIndices) : null;
        try
        {
            if (!_overlays.ShowNudge(_activeMonitor, _selectedCell.Bounds, _subgridCells, prefix, visible, hud, _settings.BadgeScale))
            {
                DebugLog.Write("ShowNudge returned false");
                Cancel();
            }
        }
        catch (Exception ex)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("ShowNudge failed: " + ex.GetType().Name);
            }

            Cancel();
        }
    }

    private void ProcessNudgeKey(int vk, bool shift, bool alt)
    {
        if (_activeMonitor == null)
        {
            Cancel();
            return;
        }

        if (vk == NativeMethods.VK_BACK)
        {
            EnterGrid(_session.Generation);
            return;
        }

        if (vk == 0x52 || ((vk is NativeMethods.VK_RETURN or NativeMethods.VK_SPACE) && shift))
        {
            var x = _nudgeX;
            var y = _nudgeY;
            var token = _actionCts.Token;
            SetInactive();
            var root = NativeMethods.ResolveClickRoot(x, y);
            _ = _executor.ClickAtAsync(x, y, rightClick: true, root, token);
            return;
        }

        if (vk is NativeMethods.VK_RETURN or NativeMethods.VK_SPACE)
        {
            var x = _nudgeX;
            var y = _nudgeY;
            var token = _actionCts.Token;
            SetInactive();
            var root = NativeMethods.ResolveClickRoot(x, y);
            _ = _executor.ClickAtAsync(x, y, rightClick: false, root, token);
            return;
        }

        // n cycles in every mode; m remains a Nudge-only alias because subgrid labels exclude both.
        if (_sessionKeymap.TryGetLabelCharacter(vk, out var ch) && (ch == 'n' || ch == 'm') && !alt)
        {
            CycleMonitorToGrid();
            return;
        }

        if (_sessionKeymap.MatchesNudgeKey(vk, ModifiersFromShiftAlt(shift, alt), out var direction))
        {
            (_nudgeX, _nudgeY) = PointerNudge.Move(_nudgeX, _nudgeY, direction, shift, alt, _activeMonitor.Bounds);
            NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
            RenderNudge();
            return;
        }

        if (_subgridMatcher != null && _sessionKeymap.TryGetLabelCharacter(vk, out ch))
        {
            switch (_subgridMatcher.Type(char.ToUpperInvariant(ch)))
            {
                case HintKeyResult.Updated:
                    RenderNudge();
                    return;
                case HintKeyResult.Completed:
                    var completed = _subgridMatcher.CompletedIndex ?? -1;
                    if (completed >= 0 && completed < _subgridCells.Count)
                    {
                        (_nudgeX, _nudgeY) = GridLayout.CenterOf(_subgridCells[completed].Bounds);
                        NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
                    }

                    _subgridMatcher = new HintMatcher(_subgridCells.Select(subgridCell => subgridCell.Label).ToList());
                    RenderNudge();
                    return;
                default:
                    return;
            }
        }
    }

    private void CycleMonitorToGrid()
    {
        if (_activeMonitor == null)
        {
            Cancel();
            return;
        }

        var next = _overlays.NextMonitor(_activeMonitor.Handle);
        if (next == null)
        {
            return;
        }

        _activeMonitor = next;
        EnterGrid(_session.Generation);
    }

    private int GetMonitorNumber(MonitorInfo monitor)
    {
        var ordered = _overlays.GetOrderedMonitors();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Handle == monitor.Handle)
            {
                return i + 1;
            }
        }

        return 1;
    }

    private void ClearNudgeState()
    {
        _subgridCells = Array.Empty<GridCell>();
        _subgridMatcher = null;
        _selectedCell = default;
        _nudgeMonitorNumber = 1;
    }

    private void CompleteHint(int index, bool rightClick, bool singleClick)
    {
        if (index < 0 || index >= _targets.Count)
        {
            Cancel();
            return;
        }

        var target = _targets[index];
        var isForeground = target.IsForeground;
        var expectedForeground = _foregroundHwnd != IntPtr.Zero
            ? _foregroundHwnd
            : NativeMethods.GetForegroundWindow();
        var token = _actionCts.Token;
        SetInactive();
        _ = ExecuteAfterDelayAsync(target, isForeground, expectedForeground, rightClick, singleClick, token);
    }

    private async Task ExecuteAfterDelayAsync(
        HintTarget target,
        bool isForeground,
        IntPtr expectedForeground,
        bool rightClick,
        bool singleClick,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(ActionDelayMilliseconds, cancellationToken).ConfigureAwait(false);
            await _executor.ExecuteAsync(
                target,
                isForeground,
                expectedForeground,
                rightClick,
                singleClick,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private bool IsHintOriginValid(IntPtr originHwnd, long contextVersion)
    {
        if (_paused || originHwnd == IntPtr.Zero || NativeMethods.GetForegroundWindow() != originHwnd)
        {
            return false;
        }

        if (GetContextVersion?.Invoke() is { } version && version != contextVersion)
        {
            return false;
        }

        if (GetContextDecision?.Invoke(_paused) is { } decision
            && (decision.Action == ContextAction.AutoPaused || !decision.AllowExplicitTrigger))
        {
            return false;
        }

        return true;
    }

    private bool IsActionOriginValid(IntPtr originHwnd, long contextVersion)
    {
        if (_paused || originHwnd == IntPtr.Zero || NativeMethods.GetForegroundWindow() != originHwnd)
        {
            return false;
        }

        if (GetContextVersion?.Invoke() is { } version && version != contextVersion)
        {
            return false;
        }

        if (GetContextDecision?.Invoke(_paused) is { } decision
            && decision.Action != ContextAction.AllowAll)
        {
            return false;
        }

        return true;
    }

    private void Cancel()
    {
        SetInactive();
        InvalidatePendingActions();
    }

    private void SetInactive()
    {
        Interlocked.Exchange(ref _startPending, 0);
        _hintOriginHwnd = IntPtr.Zero;
        _hintOriginVersion = 0;
        _sessionContextVersion = 0;
        var previous = _session.Phase;
        _session.Cancel();
        if (previous != HintPhase.Idle)
        {
            DebugLog.Write($"SetInactive from={previous}");
        }

        var scanCts = _scanCts;
        _scanCts = null;
        scanCts?.Cancel();
        NativeMethods.KillTimer(_timerWindow, new UIntPtr(ForegroundTimerId));
        _mouseHook.Uninstall();
        _overlays.HideAll();
        _activeMonitor = null;
        _foregroundHwnd = IntPtr.Zero;
        _sessionKeymap = Keymap.UsDefault;
        _targets = Array.Empty<HintTarget>();
        _labels = Array.Empty<string>();
        _matcher = null;
        _gridMatcher = null;
        _gridCells = Array.Empty<GridCell>();
        _fallbackNoticeRaised = false;
        ClearNudgeState();
    }

    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
