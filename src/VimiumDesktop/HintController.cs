using System.Windows.Threading;
using VimiumDesktop.Core;
using VimiumDesktop.Native;

namespace VimiumDesktop;

internal sealed class HintController : IDisposable
{
    private const int ScanTimeoutMilliseconds = 2500;
    private const int ActionDelayMilliseconds = 40;

    private enum State
    {
        Idle,
        Scanning,
        Hints,
        Grid,
        Nudge,
    }

    private readonly Dispatcher _dispatcher;
    private readonly Func<AppSettings> _getSettings;
    private readonly UiaScanner _scanner;
    private readonly ActionExecutor _executor;
    private readonly OverlayManager _overlays;
    private readonly MouseHook _mouseHook;
    private readonly DispatcherTimer _foregroundTimer;

    private State _state = State.Idle;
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
        Dispatcher dispatcher,
        Func<AppSettings> getSettings,
        UiaScanner scanner,
        ActionExecutor executor,
        OverlayManager overlays,
        MouseHook mouseHook)
    {
        _dispatcher = dispatcher;
        _getSettings = getSettings;
        _scanner = scanner;
        _executor = executor;
        _overlays = overlays;
        _mouseHook = mouseHook;
        _mouseHook.CancelRequested = () => _dispatcher.BeginInvoke(Cancel);
        _foregroundTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _foregroundTimer.Tick += (_, _) =>
        {
            var current = NativeMethods.GetForegroundWindow();
            if (_state != State.Idle && current != _foregroundHwnd)
            {
                DebugLog.Write($"Foreground changed 0x{_foregroundHwnd.ToInt64():X} -> 0x{current.ToInt64():X}; cancelling");
                Cancel();
            }
        };
    }

    public bool IsActive => Volatile.Read(ref _activeFlag) != 0;

    public bool IsPaused => _paused;

    public void RequestHintMode()
    {
        if (_paused || Interlocked.CompareExchange(ref _activeFlag, 1, 0) != 0)
        {
            DebugLog.Write($"RequestHintMode ignored paused={_paused} active={IsActive}");
            return;
        }

        DebugLog.Write("RequestHintMode accepted");
        _dispatcher.BeginInvoke(StartHintMode);
    }

    public void RequestCancel()
    {
        _dispatcher.BeginInvoke(Cancel);
    }

    public void HandleHookKey(int vkCode)
    {
        if (IsActive)
        {
            DebugLog.Write($"HandleHookKey vk=0x{vkCode:X2} state={_state}");
            _dispatcher.BeginInvoke(() => ProcessKey(vkCode));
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

    public void Dispose()
    {
        void Cleanup()
        {
            SetInactive();
            _foregroundTimer.Stop();
            _mouseHook.CancelRequested = null;
        }

        if (_dispatcher.CheckAccess())
        {
            Cleanup();
        }
        else
        {
            _dispatcher.Invoke(Cleanup);
        }
    }

    private void StartHintMode()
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
        _foregroundTimer.Start();

        var generation = _generation;
        var cts = _scanCts;
        _ = RunScanAsync(generation, _foregroundHwnd, cts);
    }

    private async Task RunScanAsync(int generation, IntPtr foregroundHwnd, CancellationTokenSource cts)
    {
        try
        {
            var scanTask = _scanner.ScanAsync(foregroundHwnd, cts.Token);
            var completed = await Task.WhenAny(scanTask, Task.Delay(ScanTimeoutMilliseconds, cts.Token)).ConfigureAwait(true);
            if (generation != _generation || _state != State.Scanning)
            {
                Observe(scanTask);
                return;
            }

            if (completed != scanTask)
            {
                cts.Cancel();
                Observe(scanTask);
                EnterGrid();
                return;
            }

            IReadOnlyList<HintTarget> targets;
            try
            {
                targets = await scanTask.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                targets = Array.Empty<HintTarget>();
            }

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
            _overlays.ShowHints(_targets, _labels, _matcher.Prefix);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (generation == _generation && _state == State.Scanning)
            {
                EnterGrid();
            }
        }
    }

    private void EnterGrid()
    {
        if (_activeMonitor == null)
        {
            Cancel();
            return;
        }

        _gridCells = GridLayout.Create(_activeMonitor.Bounds);
        _gridMatcher = new HintMatcher(_gridCells.Select(cell => cell.Label).ToList());
        _state = State.Grid;
        DebugLog.Write($"EnterGrid cells={_gridCells.Count}");
        _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix);
    }

    private void ProcessKey(int vk)
    {
        if (_state == State.Idle)
        {
            return;
        }

        DebugLog.Write($"ProcessKey vk=0x{vk:X2} state={_state}");

        if (vk == NativeMethods.VK_ESCAPE)
        {
            Cancel();
            return;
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
                ProcessHintsKey(vk);
                break;

            case State.Grid:
                ProcessGridKey(vk);
                break;

            case State.Nudge:
                ProcessNudgeKey(vk);
                break;
        }
    }

    private void ProcessHintsKey(int vk)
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
                CompleteHint(_matcher.CompletedIndex ?? -1);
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
        _overlays.ShowHints(_targets, _labels, _matcher.Prefix, visible);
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
        _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix, visible);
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

    private void ProcessNudgeKey(int vk)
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
            _overlays.ShowGrid(_activeMonitor, _gridCells, _gridMatcher.Prefix);
            return;
        }

        if (vk is NativeMethods.VK_RETURN or NativeMethods.VK_SPACE)
        {
            var x = _nudgeX;
            var y = _nudgeY;
            SetInactive();
            NativeMethods.LeftClick(x, y);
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

        var shift = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
        var alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
        (_nudgeX, _nudgeY) = PointerNudge.Move(_nudgeX, _nudgeY, direction.Value, shift, alt, _activeMonitor.Bounds);
        NativeMethods.SetCursorPos(_nudgeX, _nudgeY);
    }

    private void CompleteHint(int index)
    {
        if (index < 0 || index >= _targets.Count)
        {
            Cancel();
            return;
        }

        var target = _targets[index];
        var isForeground = target.IsForeground;
        SetInactive();
        _ = ExecuteAfterDelayAsync(target, isForeground);
    }

    private async Task ExecuteAfterDelayAsync(HintTarget target, bool isForeground)
    {
        try
        {
            await Task.Delay(ActionDelayMilliseconds).ConfigureAwait(false);
            await _executor.ExecuteAsync(target, isForeground).ConfigureAwait(false);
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
        _foregroundTimer.Stop();
        _mouseHook.Uninstall();
        _overlays.HideAll();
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
