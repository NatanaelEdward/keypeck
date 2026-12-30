using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class ActionExecutor
{
    private const int CursorRestoreDelayMs = 250;
    private const int ModifierReleaseTimeoutMs = 800;
    private const int UiActionTimeoutMs = 2500;
    private const int MaxActiveUiActions = 3;
    private static readonly object UiActionLock = new();
    private static int _activeUiActions;
    private readonly object _scrollLock = new();
    private readonly Queue<ScrollRequest> _scrollQueue = new();
    private readonly AutoResetEvent _scrollSignal = new(false);
    private long _scrollGeneration;
    private long _actionGeneration;
    private Thread? _scrollThread;
    private bool _cursorParked;
    private IntPtr _parkedForeground;
    private NativeMethods.POINT _originalCursor;
    private NativeMethods.POINT _parkedCursor;
    private long _lastScrollTicks;

    public void InvalidatePendingActions() => Interlocked.Increment(ref _actionGeneration);

    public Task ExecuteAsync(
        HintTarget target,
        bool isForeground,
        IntPtr expectedForeground,
        bool rightClick = false,
        bool singleClick = false,
        CancellationToken cancellationToken = default)
    {
        var generation = Volatile.Read(ref _actionGeneration);
        return Task.Factory.StartNew(
            () => Execute(target, isForeground, expectedForeground, rightClick, singleClick, generation, cancellationToken),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public Task ClickAtAsync(
        int x,
        int y,
        bool rightClick,
        IntPtr expectedRoot,
        CancellationToken cancellationToken)
    {
        var expectedForeground = NativeMethods.GetForegroundWindow();
        var generation = Volatile.Read(ref _actionGeneration);
        return Task.Factory.StartNew(
            () =>
            {
                try
                {
                    if (!WaitForModifiersReleased(cancellationToken)
                        || !ValidateDispatch(
                            expectedForeground,
                            expectedRoot,
                            null,
                            x,
                            y,
                            generation,
                            cancellationToken,
                            deadline: 0))
                    {
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("ClickAt aborted: stale or unsafe");
                        }

                        return;
                    }

                    if (rightClick)
                    {
                        NativeMethods.RightClick(x, y);
                    }
                    else
                    {
                        NativeMethods.LeftClick(x, y);
                    }
                }
                catch (Exception ex)
                {
                    DebugLog.WriteFailure("ClickAt", ex);
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public Func<IntPtr, bool, bool>? ScrollAllowed { get; set; }

    public void InvalidateScroll()
    {
        lock (_scrollLock)
        {
            _scrollGeneration++;
            _scrollQueue.Clear();
        }

        _scrollSignal.Set();
    }

    // Queue scroll notches so cursor parking and its settle delay never block the UI or hook thread.
    public void Scroll(bool down, bool center, IntPtr expectedForeground)
    {
        if (expectedForeground == IntPtr.Zero)
        {
            return;
        }

        lock (_scrollLock)
        {
            _scrollQueue.Enqueue(new ScrollRequest(down, center, expectedForeground, _scrollGeneration));
            if (_scrollThread == null)
            {
                _scrollThread = new Thread(ScrollThreadMain)
                {
                    IsBackground = true,
                    Name = "KeyPeck Scroll",
                };
                _scrollThread.Start();
            }
        }

        _scrollSignal.Set();
    }

    private void ScrollThreadMain()
    {
        while (true)
        {
            ScrollRequest? request = null;
            lock (_scrollLock)
            {
                if (_scrollQueue.Count > 0)
                {
                    request = _scrollQueue.Dequeue();
                }
            }

            if (request.HasValue)
            {
                ScrollCore(request.Value);
                continue;
            }

            if (_cursorParked)
            {
                var remaining = CursorRestoreDelayMs - (Environment.TickCount64 - _lastScrollTicks);
                if (remaining <= 0)
                {
                    RestoreParkedCursor();
                    continue;
                }

                _scrollSignal.WaitOne((int)Math.Min(remaining, 50));
            }
            else
            {
                _scrollSignal.WaitOne();
            }
        }
    }

    private void ScrollCore(ScrollRequest request)
    {
        try
        {
            if (!IsScrollStillAllowed(request))
            {
                return;
            }

            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return;
            }

            NativeMethods.GetCursorPos(out var cursor);
            if (_cursorParked && (cursor.X != _parkedCursor.X || cursor.Y != _parkedCursor.Y))
            {
                _cursorParked = false;
            }
            else if (_cursorParked && foreground != _parkedForeground)
            {
                NativeMethods.SetCursorPos(_originalCursor.X, _originalCursor.Y);
                NativeMethods.GetCursorPos(out cursor);
                _cursorParked = false;
            }

            if (NativeMethods.GetWindowRect(foreground, out var rect))
            {
                var inside = cursor.X >= rect.Left && cursor.X < rect.Right && cursor.Y >= rect.Top && cursor.Y < rect.Bottom;
                if (request.Center || !inside)
                {
                    if (!_cursorParked)
                    {
                        var parked = new NativeMethods.POINT
                        {
                            X = rect.Left + (rect.Right - rect.Left) / 2,
                            Y = rect.Top + (rect.Bottom - rect.Top) / 2,
                        };
                        _cursorParked = true;
                        _parkedForeground = foreground;
                        _originalCursor = cursor;
                        _parkedCursor = parked;
                        _lastScrollTicks = Environment.TickCount64;
                        NativeMethods.SetCursorPos(parked.X, parked.Y);
                        Thread.Sleep(20);
                        if (!IsScrollStillAllowed(request))
                        {
                            RestoreParkedCursor();
                            return;
                        }
                    }
                }
            }

            if (_cursorParked)
            {
                _lastScrollTicks = Environment.TickCount64;
            }

            if (!IsScrollStillAllowed(request))
            {
                RestoreParkedCursor();
                return;
            }

            NativeMethods.MouseWheel(request.Down ? -120 : 120);
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("Scroll", ex);
        }
    }

    private bool IsScrollStillAllowed(ScrollRequest request)
    {
        if (request.Foreground == IntPtr.Zero)
        {
            return false;
        }

        lock (_scrollLock)
        {
            if (request.Generation != _scrollGeneration)
            {
                return false;
            }
        }

        return NativeMethods.GetForegroundWindow() == request.Foreground
            && (ScrollAllowed?.Invoke(request.Foreground, request.Center) ?? false);
    }

    private void RestoreParkedCursor()
    {
        if (!_cursorParked)
        {
            return;
        }

        NativeMethods.GetCursorPos(out var current);
        if (current.X == _parkedCursor.X && current.Y == _parkedCursor.Y)
        {
            NativeMethods.SetCursorPos(_originalCursor.X, _originalCursor.Y);
        }

        _cursorParked = false;
    }

    private readonly record struct ScrollRequest(
        bool Down,
        bool Center,
        IntPtr Foreground,
        long Generation);

    public void Navigate(bool back)
    {
        try
        {
            NativeMethods.SendKeyCombo(
                (ushort)NativeMethods.VK_MENU,
                (ushort)(back ? NativeMethods.VK_LEFT : NativeMethods.VK_RIGHT));
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("Navigate", ex);
        }
    }

    public Task FocusFirstInputAsync(IntPtr expectedForeground, CancellationToken cancellationToken = default)
    {
        if (expectedForeground == IntPtr.Zero)
        {
            return Task.CompletedTask;
        }

        var generation = Volatile.Read(ref _actionGeneration);
        return TrackUiAction(() => FocusFirstInput(expectedForeground, generation, cancellationToken));
    }

    private void FocusFirstInput(IntPtr foreground, long generation, CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + UiActionTimeoutMs;
        if (!WaitForModifiersReleased(cancellationToken))
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("FocusFirstInput aborted: modifier still held or cancelled");
            }

            return;
        }

        if (cancellationToken.IsCancellationRequested
            || !IsActionCurrent(generation)
            || NativeMethods.GetForegroundWindow() != foreground)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("FocusFirstInput aborted: stale or foreground changed");
            }

            return;
        }

        var virtualScreen = Monitors.GetVirtualScreen();
        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            return;
        }

        IntPtr root = IntPtr.Zero;
        IntPtr cache = IntPtr.Zero;
        IntPtr condition = IntPtr.Zero;
        IntPtr elements = IntPtr.Zero;
        try
        {
            root = uia.ElementFromHandle(foreground);
            if (root == IntPtr.Zero)
            {
                return;
            }

            cache = uia.CreateCacheRequest();
            if (cache == IntPtr.Zero)
            {
                return;
            }

            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_ControlTypePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_BoundingRectanglePropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsEnabledPropertyId);
            UiaClient.CacheAddProperty(cache, UIA_PropertyIds.UIA_IsOffscreenPropertyId);
            UiaClient.CacheSetElementMode(cache, AutomationElementMode.AutomationElementMode_Full);

            var candidates = new List<InputFocusCandidate>();
            var clickPoints = new List<(int X, int Y, PixelRect Bounds)>();
            var controlTypeOrder = 0;
            foreach (var controlTypeId in new[]
            {
                UIA_ControlTypeIds.UIA_EditControlTypeId,
                UIA_ControlTypeIds.UIA_ComboBoxControlTypeId,
                UIA_ControlTypeIds.UIA_DocumentControlTypeId,
            })
            {
                var order = controlTypeOrder++;
                condition = uia.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, controlTypeId);
                elements = condition == IntPtr.Zero
                    ? IntPtr.Zero
                    : UiaClient.FindAllBuildCache(root, TreeScope.TreeScope_Descendants, condition, cache);
                if (elements == IntPtr.Zero)
                {
                    ComRelease.Release(condition);
                    condition = IntPtr.Zero;
                    continue;
                }

                var count = UiaClient.GetArrayLength(elements);
                for (var i = 0; i < count; i++)
                {
                    IntPtr element = IntPtr.Zero;
                    try
                    {
                        element = UiaClient.GetArrayElement(elements, i);
                        if (element == IntPtr.Zero
                            || UiaClient.GetCachedIsEnabled(element) == 0
                            || UiaClient.GetCachedIsOffscreen(element) != 0)
                        {
                            continue;
                        }

                        if (controlTypeId == UIA_ControlTypeIds.UIA_DocumentControlTypeId
                            && !UiaEditor.IsEditableDocument(element))
                        {
                            continue;
                        }

                        var rect = UiaClient.GetCachedBoundingRectangle(element);
                        var bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                        if (bounds.Width < 4 || bounds.Height < 4 || !bounds.Intersects(virtualScreen))
                        {
                            continue;
                        }

                        var clickPoint = UiaScanner.FindVisibleClickPoint(foreground, bounds, virtualScreen);
                        if (clickPoint == null)
                        {
                            continue;
                        }

                        candidates.Add(new InputFocusCandidate(order, bounds.Y, bounds.X, bounds.Width, bounds.Height));
                        clickPoints.Add((clickPoint.Value.X, clickPoint.Value.Y, bounds));
                    }
                    catch (Exception ex)
                    {
                        DebugLog.WriteFailure("FocusFirstInput.candidate", ex);
                    }
                    finally
                    {
                        ComRelease.Release(element);
                    }
                }

                ComRelease.Release(elements);
                elements = IntPtr.Zero;
                ComRelease.Release(condition);
                condition = IntPtr.Zero;
            }

            var chosen = InputFocusPicker.Choose(candidates);
            if (chosen < 0)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("FocusFirstInput aborted: no visible input candidate");
                }

                return;
            }

            var (clickX, clickY, clickBounds) = clickPoints[chosen];
            if (!ValidateDispatch(
                foreground,
                foreground,
                clickBounds,
                clickX,
                clickY,
                generation,
                cancellationToken,
                deadline))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("FocusFirstInput aborted: stale, unsafe or target no longer under point");
                }

                return;
            }

            NativeMethods.LeftClick(clickX, clickY);
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("FocusFirstInput", ex);
        }
        finally
        {
            ComRelease.Release(elements);
            ComRelease.Release(condition);
            ComRelease.Release(cache);
            ComRelease.Release(root);
        }
    }

    private static Task? StartUiAction(Action action)
    {
        lock (UiActionLock)
        {
            if (_activeUiActions >= MaxActiveUiActions)
            {
                return null;
            }

            _activeUiActions++;
        }

        return Task.Factory.StartNew(
            () =>
            {
                try
                {
                    action();
                }
                finally
                {
                    lock (UiActionLock)
                    {
                        _activeUiActions--;
                    }
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private static async Task TrackUiAction(Action action)
    {
        var work = StartUiAction(action);
        if (work == null)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("FocusFirstInput aborted: UI task cap reached");
            }

            return;
        }

        var completed = await Task.WhenAny(work, Task.Delay(UiActionTimeoutMs)).ConfigureAwait(false);
        if (completed != work && DebugLog.Enabled)
        {
            DebugLog.Write("FocusFirstInput aborted: UI task timeout");
        }
    }

    private void Execute(
        HintTarget target,
        bool isForeground,
        IntPtr expectedForeground,
        bool rightClick,
        bool singleClick,
        long generation,
        CancellationToken cancellationToken)
    {
        try
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"Execute type={target.ControlTypeName} fg={isForeground} right={rightClick} single={singleClick} window=0x{target.WindowHandle.ToInt64():X} point={target.ClickX},{target.ClickY}");
            }

            if (!WaitForModifiersReleased(cancellationToken)
                || !ValidateDispatch(
                    expectedForeground,
                    target.WindowHandle,
                    target.Bounds,
                    target.ClickX,
                    target.ClickY,
                    generation,
                    cancellationToken,
                    deadline: 0))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute aborted: stale or unsafe");
                }

                return;
            }

            if (target.ControlTypeName == "DesktopIcon")
            {
                if (rightClick)
                {
                    NativeMethods.RightClick(target.ClickX, target.ClickY);
                }
                else if (singleClick)
                {
                    NativeMethods.LeftClick(target.ClickX, target.ClickY);
                }
                else
                {
                    NativeMethods.DoubleClick(target.ClickX, target.ClickY);
                }

                return;
            }

            if (rightClick)
            {
                NativeMethods.RightClick(target.ClickX, target.ClickY);
                return;
            }

            if (singleClick)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute single click");
                }

                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if ((target.ControlTypeName is "ListItem" or "DataItem") && IsExplorerWindow(target.WindowHandle))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute explorer double click");
                }

                NativeMethods.DoubleClick(target.ClickX, target.ClickY);
                return;
            }

            if (!isForeground)
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if (target.ControlTypeName is "Edit" or "ComboBox")
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            var outcome = TryPatternAction(target, expectedForeground, generation, cancellationToken);
            if (outcome != PatternActionOutcome.Click)
            {
                return;
            }

            if (!ValidateDispatch(
                expectedForeground,
                target.WindowHandle,
                target.Bounds,
                target.ClickX,
                target.ClickY,
                generation,
                cancellationToken,
                deadline: 0))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute physical fallback aborted: stale or unsafe");
                }

                return;
            }

            NativeMethods.LeftClick(target.ClickX, target.ClickY);
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("Execute", ex);
        }
    }

    private bool IsActionCurrent(long generation) =>
        Volatile.Read(ref _actionGeneration) == generation;

    private bool ValidateDispatch(
        IntPtr expectedForeground,
        IntPtr expectedRoot,
        PixelRect? bounds,
        int x,
        int y,
        long generation,
        CancellationToken cancellationToken,
        long deadline)
    {
        var expired = deadline > 0 && Environment.TickCount64 > deadline;
        var foregroundMatches = expectedForeground != IntPtr.Zero
            && NativeMethods.GetForegroundWindow() == expectedForeground;
        var expectedRootPresent = expectedRoot != IntPtr.Zero;
        var pointInBounds = bounds == null || bounds.Value.Contains(x, y);
        var rootMatches = expectedRootPresent
            && pointInBounds
            && NativeMethods.RootWindowFromPoint(x, y) == expectedRoot;
        return TargetPolicy.CanDispatchClick(
            cancellationToken.IsCancellationRequested,
            expired,
            IsActionCurrent(generation),
            IsAnyModifierDown(),
            foregroundMatches,
            pointInBounds,
            expectedRootPresent,
            rootMatches);
    }

    private static bool WaitForModifiersReleased(CancellationToken cancellationToken)
    {
        var deadline = Environment.TickCount64 + ModifierReleaseTimeoutMs;
        while (IsAnyModifierDown())
        {
            if (cancellationToken.IsCancellationRequested || Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(5);
        }

        return !cancellationToken.IsCancellationRequested;
    }

    private static bool IsAnyModifierDown() =>
        IsKeyDown(NativeMethods.VK_LSHIFT)
        || IsKeyDown(NativeMethods.VK_RSHIFT)
        || IsKeyDown(NativeMethods.VK_SHIFT)
        || IsKeyDown(NativeMethods.VK_LCONTROL)
        || IsKeyDown(NativeMethods.VK_RCONTROL)
        || IsKeyDown(NativeMethods.VK_CONTROL)
        || IsKeyDown(NativeMethods.VK_LMENU)
        || IsKeyDown(NativeMethods.VK_RMENU)
        || IsKeyDown(NativeMethods.VK_MENU)
        || IsKeyDown(NativeMethods.VK_LWIN)
        || IsKeyDown(NativeMethods.VK_RWIN);

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsExplorerWindow(IntPtr hwnd)
    {
        var className = NativeMethods.GetClassName(hwnd);
        return className is "CabinetWClass" or "ExploreWClass";
    }

    private PatternActionOutcome TryPatternAction(
        HintTarget target,
        IntPtr expectedForeground,
        long generation,
        CancellationToken cancellationToken)
    {
        var outcome = PatternActionOutcome.Aborted;
        var deadline = Environment.TickCount64 + UiActionTimeoutMs;
        var work = StartUiAction(() => outcome = TryPatternActionCore(
            target,
            expectedForeground,
            generation,
            cancellationToken,
            deadline));
        if (work == null)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("Pattern action aborted: task cap");
            }

            return PatternActionOutcome.Aborted;
        }

        try
        {
            if (!work.Wait(UiActionTimeoutMs, cancellationToken))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Pattern action aborted: UI timeout");
                }

                return PatternActionOutcome.Aborted;
            }
        }
        catch (OperationCanceledException)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("Pattern action aborted: cancelled");
            }

            return PatternActionOutcome.Aborted;
        }

        return outcome;
    }

    private bool IsPatternCallStillValid(
        IntPtr expectedForeground,
        long generation,
        CancellationToken cancellationToken,
        long deadline) =>
        !cancellationToken.IsCancellationRequested
        && IsActionCurrent(generation)
        && Environment.TickCount64 <= deadline
        && !IsAnyModifierDown()
        && NativeMethods.GetForegroundWindow() == expectedForeground;

    private PatternActionOutcome TryPatternActionCore(
        HintTarget target,
        IntPtr expectedForeground,
        long generation,
        CancellationToken cancellationToken,
        long deadline)
    {
        if (!IsPatternCallStillValid(expectedForeground, generation, cancellationToken, deadline))
        {
            return PatternActionOutcome.Aborted;
        }

        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("Pattern action aborted: UIA unavailable");
            }

            return PatternActionOutcome.Aborted;
        }

        IntPtr element = IntPtr.Zero;
        try
        {
            element = uia.ElementFromPoint(target.ClickX, target.ClickY);
            if (element == IntPtr.Zero || UiaClient.GetCurrentIsEnabled(element) == 0)
            {
                return PatternActionOutcome.Aborted;
            }

            PixelRect bounds;
            string controlTypeName;
            string name;
            try
            {
                var rect = UiaClient.GetCurrentBoundingRectangle(element);
                bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                controlTypeName = UiaScanner.ControlTypeName(UiaClient.GetCurrentControlType(element));
                name = UiaClient.GetCurrentName(element);
            }
            catch (Exception ex)
            {
                DebugLog.WriteFailure("PatternAction.validate", ex);
                return PatternActionOutcome.Aborted;
            }

            if (controlTypeName != target.ControlTypeName
                || !string.Equals(name, target.Name ?? string.Empty, StringComparison.Ordinal)
                || bounds != target.Bounds
                || !bounds.Contains(target.ClickX, target.ClickY))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Pattern action aborted: target changed");
                }

                return PatternActionOutcome.Aborted;
            }

            var pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_InvokePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    if (!IsPatternCallStillValid(expectedForeground, generation, cancellationToken, deadline))
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Invoke(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Aborted;
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_TogglePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    if (!IsPatternCallStillValid(expectedForeground, generation, cancellationToken, deadline))
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Toggle(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Aborted;
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_SelectionItemPatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    if (!IsPatternCallStillValid(expectedForeground, generation, cancellationToken, deadline))
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Select(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Aborted;
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_ExpandCollapsePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    var state = UiaClient.GetExpandCollapseState(pattern);
                    if (!IsPatternCallStillValid(expectedForeground, generation, cancellationToken, deadline))
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Collapsed)
                    {
                        return UiaClient.Expand(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Aborted;
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Expanded)
                    {
                        return UiaClient.Collapse(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Aborted;
                    }
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            return PatternActionOutcome.Click;
        }
        catch (Exception ex)
        {
            DebugLog.WriteFailure("PatternAction", ex);
            return PatternActionOutcome.Aborted;
        }
        finally
        {
            ComRelease.Release(element);
        }
    }

    private enum PatternActionOutcome
    {
        Click,
        Handled,
        Aborted,
    }
}
