using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class HintController : IDisposable
{
    private const int ScanTimeoutMilliseconds = 2500;
    private const int ActionDelayMilliseconds = 40;
    private const uint ForegroundTimerId = 1;

    private enum State
    {
        Idle,
        Scanning,
        Hints,
        Grid,
        Nudge,
    }

    private readonly UiDispatcher _dispatcher;
    private readonly IntPtr _timerWindow;
    private readonly UiaScanner _scanner;
    private readonly ActionExecutor _executor;
    private readonly OverlayManager _overlays;
    private readonly MouseHook _mouseHook;

    private volatile State _state = State.Idle;
    private int _activeFlag;
    private volatile bool _paused;
    private IntPtr _foregroundHwnd;
    private MonitorInfo? _activeMonitor;
    private CancellationTokenSource? _scanCts;
    private int _generation;
    private IReadOnlyList<HintTarget> _targets = Array.Empty<HintTarget>();
    private IReadOnlyList<string> _labels = Array.Empty<string>();
    private HintMatcher? _matcher;
    private IReadOnlyList<GridCell> _gridCells = Array.Empty<GridCell>();
    private HintMatcher? _gridMatcher;
    private int _nudgeX;
    private int _nudgeY;

    public HintController(
        UiDispatcher dispatcher,
        IntPtr timerWindow,
        UiaScanner scanner,
        ActionExecutor executor,
        OverlayManager overlays,
        MouseHook mouseHook)
    {
        _dispatcher = dispatcher;
        _timerWindow = timerWindow;
        _scanner = scanner;
        _executor = executor;
        _overlays = overlays;
        _mouseHook = mouseHook;
        _mouseHook.CancelRequested = () => _dispatcher.Post(Cancel);
    }

    public bool IsActive => Volatile.Read(ref _activeFlag) != 0;

    public bool IsPaused => _paused;

    public OverlayMode Mode => _state switch
    {
        State.Scanning => OverlayMode.Scanning,
        State.Hints => OverlayMode.Hints,
        State.Grid => OverlayMode.Grid,
        State.Nudge => OverlayMode.Nudge,
        _ => IsActive ? OverlayMode.Scanning : OverlayMode.None,
    };

    public Action? ForegroundChanged { get; set; }

    public void RequestHintMode()
    {
        if (_paused || Interlocked.CompareExchange(ref _activeFlag, 1, 0) != 0)
        {
            DebugLog.Write($"RequestHintMode ignored paused={_paused} active={IsActive}");
            return;
        }

        DebugLog.Write("RequestHintMode accepted");
        _dispatcher.Post(StartHintMode);
    }

    public void RequestCancel()
    {
        _dispatcher.Post(Cancel);
    }

    public void RequestScroll(bool down, bool center = false)
    {
        _dispatcher.Post(() =>
        {
            if (_state == State.Idle && !_paused)
            {
                _executor.Scroll(down, center);
            }
        });
    }

    public void RequestNavigate(bool back)
    {
        _dispatcher.Post(() =>
        {
            if (_state == State.Idle && !_paused)
            {
                _executor.Navigate(back);
            }
        });
    }

    public void RequestFocusInput()
    {
        _dispatcher.Post(() =>
        {
            if (_state == State.Idle && !_paused)
            {
                _ = _executor.FocusFirstInputAsync();
            }
        });
    }

    public void HandleHookKey(int vkCode, bool shift, bool alt)
    {
        if (IsActive)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"HandleHookKey vk=0x{vkCode:X2} state={_state}");
            }

            _dispatcher.Post(() => ProcessKey(vkCode, shift, alt));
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
        if (_state != State.Idle && current != _foregroundHwnd)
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
        _mouseHook.CancelRequested = null;
    }

    private void StartHintMode()
    {
        try
        {
            if (Volatile.Read(ref _activeFlag) == 0)
            {
                return;
            }

            if (_paused)
            {
                SetInactive();
                return;
            }

            _foregroundHwnd = NativeMethods.GetForegroundWindow();
            if (_foregroundHwnd == IntPtr.Zero)
            {
                SetInactive();
                return;
            }

            _activeMonitor = _overlays.GetMonitorForWindow(_foregroundHwnd);
            DebugLog.Write($"StartHintMode foreground=0x{_foregroundHwnd.ToInt64():X} monitor={_activeMonitor.Bounds}");
            _generation++;
            _scanCts?.Cancel();
            _scanCts = new CancellationTokenSource();
            _state = State.Scanning;
            _mouseHook.Install();
            NativeMethods.SetTimer(_timerWindow, new UIntPtr(ForegroundTimerId), 150, IntPtr.Zero);

            var generation = _generation;
            var cts = _scanCts;
            _ = RunScanAsync(generation, _foregroundHwnd, cts);
        }
        catch (Exception ex)
        {
            DebugLog.Write("StartHintMode failed: " + ex);
            SetInactive();
        }
    }

    private async Task RunScanAsync(int generation, IntPtr foregroundHwnd, CancellationTokenSource cts)
    {
        try
        {
            var scanTask = _scanner.ScanAsync(foregroundHwnd, cts.Token);
            var completed = await Task.WhenAny(scanTask, Task.Delay(ScanTimeoutMilliseconds, cts.Token)).ConfigureAwait(false);
            if (generation != _generation || _state != State.Scanning)
            {
                Observe(scanTask);
                return;
            }

            if (completed != scanTask)
            {
                cts.Cancel();
                Observe(scanTask);
                _dispatcher.Post(() =>
                {
                    if (generation == _generation && _state == State.Scanning && IsActive)
                    {
                        EnterGrid();
                    }
                });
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
                _dispatcher.Post(() =>
                {
                    if (generation == _generation && _state == State.Scanning && IsActive)
                    {
                        EnterGrid();
                    }
                });
                return;
            }

            _dispatcher.Post(() => OnScanCompleted(generation, targets));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            _dispatcher.Post(() =>
            {
                if (generation == _generation && _state == State.Scanning && IsActive)
                {
                    EnterGrid();
                }
            });
        }
    }

    private void OnScanCompleted(int generation, IReadOnlyList<HintTarget> targets)
    {
        if (generation != _generation || _state != State.Scanning)
        {
            return;
        }

        DebugLog.Write($"Scan complete targets={targets.Count}");
        if (targets.Count == 0)
        {
            EnterGrid();
            return;
        }

        _targets = targets;
        _labels = HintLabels.Generate(targets.Count);
        _matcher = new HintMatcher(_labels);
        _state = State.Hints;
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
            _overlays.ShowHints(_targets, _labels, _matcher.Prefix);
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

    private void EnterGrid()
    {
        if (!IsActive || _activeMonitor == null)
        {
            Cancel();
            return;
        }

        _gridCells = GridLayout.Create(_activeMonitor.Bounds);
        _gridMatcher = new HintMatcher(_gridCells.Select(cell => cell.Label).ToList());
        _state = State.Grid;
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"EnterGrid cells={_gridCells.Count}");
        }

        try
        {
            _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix);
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

        if (_state == State.Idle)
        {
            return;
        }

        if (DebugLog.Enabled)
        {
            DebugLog.Write($"ProcessKey vk=0x{vk:X2} state={_state}");
        }

        switch (_state)
        {
            case State.Scanning:
                if (vk == NativeMethods.VK_OEM_1)
                {
                    _generation++;
                    _scanCts?.Cancel();
                    EnterGrid();
                }

                break;

            case State.Hints:
                ProcessHintsKey(vk, shift, alt);
                break;

            case State.Grid:
                ProcessGridKey(vk);
                break;

            case State.Nudge:
                ProcessNudgeKey(vk, shift, alt);
                break;
        }
    }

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

        if (vk == NativeMethods.VK_OEM_1)
        {
            EnterGrid();
            return;
        }

        if (vk is < 0x41 or > 0x5A)
        {
            return;
        }

        switch (_matcher.Type((char)vk))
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
            _overlays.ShowHints(_targets, _labels, _matcher.Prefix, visible);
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

    private void ProcessGridKey(int vk)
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

        if (vk is < 0x41 or > 0x5A)
        {
            return;
        }

        switch (_gridMatcher.Type((char)vk))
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
            _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix, visible);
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
        if (cellIndex < 0 || cellIndex >= _gridCells.Count)
        {
            Cancel();
            return;
        }

        var cell = _gridCells[cellIndex];
        _nudgeX = cell.Bounds.X + cell.Bounds.Width / 2;
        _nudgeY = cell.Bounds.Y + cell.Bounds.Height / 2;
        NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
        _overlays.HideAll();
        _state = State.Nudge;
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
            _gridMatcher = new HintMatcher(_gridCells.Select(cell => cell.Label).ToList());
            _state = State.Grid;
            try
            {
                _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix);
            }
            catch (Exception ex)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("ShowGrid failed: " + ex.GetType().Name);
                }

                Cancel();
            }

            return;
        }

        if (vk == 0x52 || ((vk is NativeMethods.VK_RETURN or NativeMethods.VK_SPACE) && shift))
        {
            var x = _nudgeX;
            var y = _nudgeY;
            SetInactive();
            _ = _executor.ClickAtAsync(x, y, rightClick: true);
            return;
        }

        if (vk is NativeMethods.VK_RETURN or NativeMethods.VK_SPACE)
        {
            var x = _nudgeX;
            var y = _nudgeY;
            SetInactive();
            _ = _executor.ClickAtAsync(x, y, rightClick: false);
            return;
        }

        var direction = vk switch
        {
            NativeMethods.VK_LEFT or 0x48 => NudgeDirection.Left,
            NativeMethods.VK_RIGHT or 0x4C => NudgeDirection.Right,
            NativeMethods.VK_UP or 0x4B => NudgeDirection.Up,
            NativeMethods.VK_DOWN or 0x4A => NudgeDirection.Down,
            _ => (NudgeDirection?)null,
        };
        if (direction == null)
        {
            return;
        }

        (_nudgeX, _nudgeY) = PointerNudge.Move(_nudgeX, _nudgeY, direction.Value, shift, alt, _activeMonitor.Bounds);
        NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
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
        SetInactive();
        _ = ExecuteAfterDelayAsync(target, isForeground, rightClick, singleClick);
    }

    private async Task ExecuteAfterDelayAsync(HintTarget target, bool isForeground, bool rightClick, bool singleClick)
    {
        try
        {
            await Task.Delay(ActionDelayMilliseconds).ConfigureAwait(false);
            await _executor.ExecuteAsync(target, isForeground, rightClick, singleClick).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private void Cancel()
    {
        SetInactive();
    }

    private void SetInactive()
    {
        if (_state != State.Idle)
        {
            DebugLog.Write($"SetInactive from={_state}");
        }

        _generation++;
        _scanCts?.Cancel();
        _scanCts = null;
        _state = State.Idle;
        Volatile.Write(ref _activeFlag, 0);
        NativeMethods.KillTimer(_timerWindow, new UIntPtr(ForegroundTimerId));
        _mouseHook.Uninstall();
        _overlays.HideAll();
        _activeMonitor = null;
        _targets = Array.Empty<HintTarget>();
        _labels = Array.Empty<string>();
        _matcher = null;
        _gridMatcher = null;
        _gridCells = Array.Empty<GridCell>();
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
