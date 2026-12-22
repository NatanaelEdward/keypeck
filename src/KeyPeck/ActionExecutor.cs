using KeyPeck.Core;
using KeyPeck.Native;

namespace KeyPeck;

internal sealed class ActionExecutor
{
    private const int CursorRestoreDelayMs = 250;
    private readonly object _scrollLock = new();
    private bool _cursorParked;
    private IntPtr _parkedForeground;
    private NativeMethods.POINT _originalCursor;
    private NativeMethods.POINT _parkedCursor;
    private long _lastScrollTicks;
    private int _parkGeneration;

    public Task ExecuteAsync(HintTarget target, bool isForeground, bool rightClick = false, bool singleClick = false) =>
        Task.Factory.StartNew(
            () => Execute(target, isForeground, rightClick, singleClick),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    public void Scroll(bool down, bool center = false)
    {
        lock (_scrollLock)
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
                            ParkCursor(foreground, cursor, parked);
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
    }

    private void ParkCursor(IntPtr foreground, NativeMethods.POINT original, NativeMethods.POINT parked)
    {
        _cursorParked = true;
        _parkedForeground = foreground;
        _originalCursor = original;
        _parkedCursor = parked;
        _lastScrollTicks = Environment.TickCount64;
        var generation = ++_parkGeneration;
        _ = Task.Run(() => RestoreCursorWhenIdle(generation));
    }

    private void RestoreCursorWhenIdle(int generation)
    {
        while (true)
        {
            int wait;
            lock (_scrollLock)
            {
                if (!_cursorParked || generation != _parkGeneration)
                {
                    return;
                }

                var remaining = CursorRestoreDelayMs - (Environment.TickCount64 - _lastScrollTicks);
                if (remaining <= 0)
                {
                    NativeMethods.GetCursorPos(out var current);
                    if (current.X == _parkedCursor.X && current.Y == _parkedCursor.Y)
                    {
                        NativeMethods.SetCursorPos(_originalCursor.X, _originalCursor.Y);
                    }

                    _cursorParked = false;
                    return;
                }

                wait = (int)Math.Min(remaining, 50);
            }

            Thread.Sleep(wait);
        }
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
            WaitForModifierRelease(rightClick ? NativeMethods.VK_SHIFT : singleClick ? NativeMethods.VK_MENU : 0);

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
                return;
            }

            if (rightClick)
            {
                NativeMethods.RightClick(target.ClickX, target.ClickY);
                return;
            }

            if (singleClick)
            {
                NativeMethods.LeftClick(target.ClickX, target.ClickY);
                return;
            }

            if ((target.ControlTypeName is "ListItem" or "DataItem") && IsExplorerWindow(target.WindowHandle))
            {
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

    private static bool WaitForModifierRelease(int vk)
    {
        if (vk == 0)
        {
            return true;
        }

        var deadline = Environment.TickCount64 + 400;
        while (Environment.TickCount64 < deadline)
        {
            if (!IsModifierDown(vk))
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    private static bool IsModifierDown(int vk) => vk switch
    {
        NativeMethods.VK_SHIFT => IsKeyDown(NativeMethods.VK_LSHIFT) || IsKeyDown(NativeMethods.VK_RSHIFT) || IsKeyDown(NativeMethods.VK_SHIFT),
        NativeMethods.VK_MENU => IsKeyDown(NativeMethods.VK_LMENU) || IsKeyDown(NativeMethods.VK_RMENU) || IsKeyDown(NativeMethods.VK_MENU),
        _ => IsKeyDown(vk),
    };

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
