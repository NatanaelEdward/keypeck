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
    private readonly Queue<(bool Down, bool Center)> _scrollQueue = new();
    private readonly AutoResetEvent _scrollSignal = new(false);
    private Thread? _scrollThread;
    private bool _cursorParked;
    private IntPtr _parkedForeground;
    private NativeMethods.POINT _originalCursor;
    private NativeMethods.POINT _parkedCursor;
    private long _lastScrollTicks;

    public Task ExecuteAsync(HintTarget target, bool isForeground, bool rightClick = false, bool singleClick = false) =>
        Task.Factory.StartNew(
            () => Execute(target, isForeground, rightClick, singleClick),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    public Task ClickAtAsync(int x, int y, bool rightClick) =>
        Task.Factory.StartNew(
            () =>
            {
                try
                {
                    if (!WaitForModifiersReleased())
                    {
                        if (DebugLog.Enabled)
                        {
                            DebugLog.Write("ClickAt aborted: modifier still held");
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
                catch
                {
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    // Queue scroll notches so cursor parking and its settle delay never block the UI or hook thread.
    public void Scroll(bool down, bool center = false)
    {
        lock (_scrollLock)
        {
            _scrollQueue.Enqueue((down, center));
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
            (bool Down, bool Center)? request = null;
            lock (_scrollLock)
            {
                if (_scrollQueue.Count > 0)
                {
                    request = _scrollQueue.Dequeue();
                }
            }

            if (request.HasValue)
            {
                ScrollCore(request.Value.Down, request.Value.Center);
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

    private void ScrollCore(bool down, bool center)
    {
        try
        {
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
                if (center || !inside)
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
                    }
                }
            }

            if (_cursorParked)
            {
                _lastScrollTicks = Environment.TickCount64;
            }

            NativeMethods.MouseWheel(down ? -120 : 120);
        }
        catch
        {
        }
    }

    private void RestoreParkedCursor()
    {
        NativeMethods.GetCursorPos(out var current);
        if (current.X == _parkedCursor.X && current.Y == _parkedCursor.Y)
        {
            NativeMethods.SetCursorPos(_originalCursor.X, _originalCursor.Y);
        }

        _cursorParked = false;
    }

    public void Navigate(bool back)
    {
        try
        {
            NativeMethods.SendKeyCombo(
                (ushort)NativeMethods.VK_MENU,
                (ushort)(back ? NativeMethods.VK_LEFT : NativeMethods.VK_RIGHT));
        }
        catch
        {
        }
    }

    public Task FocusFirstInputAsync()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return Task.CompletedTask;
        }

        return TrackUiAction(() => FocusFirstInput(foreground));
    }

    private static void FocusFirstInput(IntPtr foreground)
    {
        var deadline = Environment.TickCount64 + UiActionTimeoutMs;
        if (!WaitForModifiersReleased())
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("FocusFirstInput aborted: modifier still held");
            }

            return;
        }

        if (NativeMethods.GetForegroundWindow() != foreground)
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("FocusFirstInput aborted: foreground changed");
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
            var clickPoints = new List<(int X, int Y)>();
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
                            && !IsEditableDocument(element))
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
                        clickPoints.Add((clickPoint.Value.X, clickPoint.Value.Y));
                    }
                    catch
                    {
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

            var (clickX, clickY) = clickPoints[chosen];
            if (Environment.TickCount64 > deadline)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("FocusFirstInput aborted: UI timeout");
                }

                return;
            }

            if (NativeMethods.GetForegroundWindow() != foreground)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("FocusFirstInput aborted: foreground changed");
                }

                return;
            }

            var hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = clickX, Y = clickY });
            if (hit == IntPtr.Zero || NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) != foreground)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"FocusFirstInput aborted: target no longer under point hit={hit}");
                }

                return;
            }

            NativeMethods.LeftClick(clickX, clickY);
        }
        catch
        {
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
        catch
        {
            return false;
        }
        finally
        {
            ComRelease.Release(pattern);
        }
    }

    private static void Execute(HintTarget target, bool isForeground, bool rightClick, bool singleClick)
    {
        try
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"Execute type={target.ControlTypeName} fg={isForeground} right={rightClick} single={singleClick} window=0x{target.WindowHandle.ToInt64():X} point={target.ClickX},{target.ClickY}");
            }

            if (!WaitForModifiersReleased())
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute aborted: modifier still held");
                }

                return;
            }

            if (!target.Bounds.Contains(target.ClickX, target.ClickY))
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Execute aborted: point outside cached bounds");
                }

                return;
            }

            if (target.ControlTypeName == "DesktopIcon")
            {
                var desktopHit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = target.ClickX, Y = target.ClickY });
                if (desktopHit == IntPtr.Zero || NativeMethods.GetAncestor(desktopHit, NativeMethods.GA_ROOT) != target.WindowHandle)
                {
                    return;
                }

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

            var hit = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = target.ClickX, Y = target.ClickY });
            if (hit == IntPtr.Zero || NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT) != target.WindowHandle)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"Execute target no longer under point hit={hit}");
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

            if (TryPatternAction(target) != PatternActionOutcome.Click)
            {
                return;
            }

            NativeMethods.LeftClick(target.ClickX, target.ClickY);
        }
        catch
        {
        }
    }

    private static bool WaitForModifiersReleased()
    {
        var deadline = Environment.TickCount64 + ModifierReleaseTimeoutMs;
        while (IsAnyModifierDown())
        {
            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(5);
        }

        return true;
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

    private static PatternActionOutcome TryPatternAction(HintTarget target)
    {
        var outcome = PatternActionOutcome.Aborted;
        var deadline = Environment.TickCount64 + UiActionTimeoutMs;
        var work = StartUiAction(() => outcome = TryPatternActionCore(target, deadline));
        if (work == null || !work.Wait(UiActionTimeoutMs))
        {
            if (DebugLog.Enabled)
            {
                DebugLog.Write("Pattern action aborted: UI timeout or task cap");
            }

            return PatternActionOutcome.Aborted;
        }

        return outcome;
    }

    private static PatternActionOutcome TryPatternActionCore(HintTarget target, long deadline)
    {
        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            return PatternActionOutcome.Click;
        }

        IntPtr element = IntPtr.Zero;
        try
        {
            element = uia.ElementFromPoint(target.ClickX, target.ClickY);
            if (element == IntPtr.Zero || UiaClient.GetCurrentIsEnabled(element) == 0)
            {
                return PatternActionOutcome.Click;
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
            catch
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write("Pattern action aborted: target validation failed");
                }

                return PatternActionOutcome.Aborted;
            }

            if (controlTypeName != target.ControlTypeName
                || !string.Equals(name, target.Name ?? string.Empty, StringComparison.Ordinal)
                || bounds != target.Bounds)
            {
                if (DebugLog.Enabled)
                {
                    DebugLog.Write($"Pattern action aborted: target changed type={target.ControlTypeName} name={target.Name}");
                }

                return PatternActionOutcome.Aborted;
            }

            if (Environment.TickCount64 > deadline)
            {
                return PatternActionOutcome.Aborted;
            }

            var pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_InvokePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    if (Environment.TickCount64 > deadline)
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Invoke(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Click;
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
                    if (Environment.TickCount64 > deadline)
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Toggle(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Click;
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
                    if (Environment.TickCount64 > deadline)
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    return UiaClient.Select(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Click;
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
                    if (Environment.TickCount64 > deadline)
                    {
                        return PatternActionOutcome.Aborted;
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Collapsed)
                    {
                        return UiaClient.Expand(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Click;
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Expanded)
                    {
                        return UiaClient.Collapse(pattern) ? PatternActionOutcome.Handled : PatternActionOutcome.Click;
                    }
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            return PatternActionOutcome.Click;
        }
        catch
        {
            return PatternActionOutcome.Click;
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
