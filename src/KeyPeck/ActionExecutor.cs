using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class ActionExecutor
{
    private const int CursorRestoreDelayMs = 250;
    private const int ModifierReleaseTimeoutMs = 800;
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

    public Task FocusFirstInputAsync() =>
        Task.Factory.StartNew(
            FocusFirstInput,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    private static void FocusFirstInput()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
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

            foreach (var controlTypeId in new[]
            {
                UIA_ControlTypeIds.UIA_EditControlTypeId,
                UIA_ControlTypeIds.UIA_ComboBoxControlTypeId,
                UIA_ControlTypeIds.UIA_DocumentControlTypeId,
            })
            {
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

                var bestScore = int.MaxValue;
                var clickX = 0;
                var clickY = 0;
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

                        var score = bounds.Y * 10000 + bounds.X;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            clickX = clickPoint.Value.X;
                            clickY = clickPoint.Value.Y;
                        }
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

                if (bestScore != int.MaxValue)
                {
                    NativeMethods.LeftClick(clickX, clickY);
                    return;
                }
            }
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

            if (TryPatternAction(target.ClickX, target.ClickY))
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

    private static bool TryPatternAction(int x, int y)
    {
        using var uia = UiaClient.TryCreate();
        if (uia == null)
        {
            return false;
        }

        IntPtr element = IntPtr.Zero;
        try
        {
            element = uia.ElementFromPoint(x, y);
            if (element == IntPtr.Zero || UiaClient.GetCurrentIsEnabled(element) == 0)
            {
                return false;
            }

            var pattern = UiaClient.GetCurrentPattern(element, UIA_PatternIds.UIA_InvokePatternId);
            if (pattern != IntPtr.Zero)
            {
                try
                {
                    return UiaClient.Invoke(pattern);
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
                    return UiaClient.Toggle(pattern);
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
                    return UiaClient.Select(pattern);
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
                    if (state == ExpandCollapseState.ExpandCollapseState_Collapsed)
                    {
                        return UiaClient.Expand(pattern);
                    }

                    if (state == ExpandCollapseState.ExpandCollapseState_Expanded)
                    {
                        return UiaClient.Collapse(pattern);
                    }
                }
                finally
                {
                    ComRelease.Release(pattern);
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            ComRelease.Release(element);
        }
    }
}
