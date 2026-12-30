using KeyPeck.Core;

namespace KeyPeck.Windows.Tests;

[Collection("Desktop")]
public sealed class ActionExecutionTests
{
    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ClickAt_CancelledOrZeroRoot_SendsNoClicksToEitherWindow()
    {
        using var first = new WindowFixture();
        using var second = new WindowFixture();
        var executor = new ActionExecutor();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await executor.ClickAtAsync(first.CenterX, first.CenterY, false, first.Handle, cancelled.Token);
        await executor.ClickAtAsync(first.CenterX, first.CenterY, false, IntPtr.Zero, CancellationToken.None);
        await executor.ClickAtAsync(first.CenterX, first.CenterY, true, first.Handle, cancelled.Token);
        await Task.Delay(50);

        Assert.Equal(0, first.LeftClicks);
        Assert.Equal(0, first.RightClicks);
        Assert.Equal(0, second.LeftClicks);
        Assert.Equal(0, second.RightClicks);
        Assert.True(first.IsAlive);
        Assert.True(second.IsAlive);
    }

    [Fact]
    public async Task Execute_CancelledToken_SendsNoClicksToEitherWindow()
    {
        using var first = new WindowFixture();
        using var second = new WindowFixture();
        var executor = new ActionExecutor();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var target = new HintTarget(
            first.Handle,
            new PixelRect(first.X, first.Y, first.Width, first.Height),
            first.CenterX,
            first.CenterY,
            IntPtr.Zero,
            IsForeground: true,
            ControlTypeName: "Button",
            Name: "sentinel-control-name");

        await executor.ExecuteAsync(target, true, first.Handle, cancellationToken: cancelled.Token);
        await Task.Delay(50);

        Assert.Equal(0, first.LeftClicks);
        Assert.Equal(0, second.LeftClicks);
        Assert.True(first.IsAlive);
        Assert.True(second.IsAlive);
    }

    [Fact]
    public async Task ClickAt_MismatchedRoot_SendsNoClicksToEitherWindow()
    {
        using var first = new WindowFixture();
        using var second = new WindowFixture();
        var executor = new ActionExecutor();

        await executor.ClickAtAsync(first.CenterX, first.CenterY, false, second.Handle, CancellationToken.None);
        await Task.Delay(50);

        Assert.Equal(0, first.LeftClicks);
        Assert.Equal(0, second.LeftClicks);
        Assert.True(first.IsAlive);
        Assert.True(second.IsAlive);
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task ClickAt_VisibleWindow_DeliversLeftAndRightClicks()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        try
        {
            using var first = new WindowFixture(visible: true, x: 160, y: 160, width: 320, height: 240);
            using var second = new WindowFixture(visible: true, x: 560, y: 160, width: 240, height: 200);
            Assert.True(first.TryBringToForeground(), "Could not bring the controlled test window to the foreground.");
            var executor = new ActionExecutor();

            await executor.ClickAtAsync(first.CenterX, first.CenterY, rightClick: false, first.Handle, CancellationToken.None);
            await WaitUntilAsync(() => first.LeftClicks >= 1);
            Assert.Equal(1, first.LeftClicks);
            Assert.Equal(0, second.LeftClicks);

            await executor.ClickAtAsync(first.CenterX, first.CenterY, rightClick: true, first.Handle, CancellationToken.None);
            await WaitUntilAsync(() => first.RightClicks >= 1);
            Assert.Equal(1, first.RightClicks);
            Assert.Equal(0, second.RightClicks);
        }
        finally
        {
            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task DelayedClick_ShiftThenCoveredRoot_ClicksNeitherWindow()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        var shiftHeld = false;
        try
        {
            using var first = new WindowFixture(visible: true, x: 180, y: 160, width: 320, height: 240);
            using var cover = new WindowFixture(visible: false, x: 260, y: 220, width: 160, height: 120);
            Assert.True(first.TryBringToForeground(), "Could not bring the controlled test window to the foreground.");
            WindowFixture.MoveCursor(first.CenterX, first.CenterY);
            WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: true);
            shiftHeld = true;
            var executor = new ActionExecutor();
            var task = executor.ClickAtAsync(first.CenterX, first.CenterY, false, first.Handle, CancellationToken.None);
            await Task.Delay(150);
            cover.Move(first.CenterX - 80, first.CenterY - 60, 160, 120, topmost: true);
            await Task.Delay(100);
            WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: false);
            shiftHeld = false;
            await task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(100);

            Assert.Equal(0, first.LeftClicks);
            Assert.Equal(0, cover.LeftClicks);
        }
        finally
        {
            if (shiftHeld)
            {
                WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: false);
            }

            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task ClickAt_InvalidatedPendingAction_ClicksNothing()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        var shiftHeld = false;
        try
        {
            using var window = new WindowFixture(visible: true, x: 180, y: 160, width: 320, height: 240);
            Assert.True(window.TryBringToForeground(), "Could not bring the controlled test window to the foreground.");
            WindowFixture.MoveCursor(window.CenterX, window.CenterY);
            WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: true);
            shiftHeld = true;
            var executor = new ActionExecutor();
            var task = executor.ClickAtAsync(window.CenterX, window.CenterY, false, window.Handle, CancellationToken.None);
            await Task.Delay(100);
            executor.InvalidatePendingActions();
            WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: false);
            shiftHeld = false;
            await task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(80);

            Assert.Equal(0, window.LeftClicks);
        }
        finally
        {
            if (shiftHeld)
            {
                WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: false);
            }

            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task ClickAt_HeldShiftPastTimeout_ClicksNothing()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        var shiftHeld = false;
        try
        {
            using var window = new WindowFixture(visible: true, x: 180, y: 160, width: 320, height: 240);
            Assert.True(window.TryBringToForeground(), "Could not bring the controlled test window to the foreground.");
            WindowFixture.MoveCursor(window.CenterX, window.CenterY);
            WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: true);
            shiftHeld = true;
            var executor = new ActionExecutor();
            var task = executor.ClickAtAsync(window.CenterX, window.CenterY, false, window.Handle, CancellationToken.None);
            await task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(80);

            Assert.Equal(0, window.LeftClicks);
        }
        finally
        {
            if (shiftHeld)
            {
                WindowFixture.SendKey((ushort)VirtualKeys.LShift, down: false);
            }

            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task Execute_VisibleBackgroundTarget_AllowsClick()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        try
        {
            using var foreground = new WindowFixture(visible: true, x: 80, y: 100, width: 280, height: 200);
            using var background = new WindowFixture(visible: true, x: 560, y: 100, width: 280, height: 200);
            Assert.True(foreground.TryBringToForeground(), "Could not bring the foreground test window up.");
            var executor = new ActionExecutor();
            var target = new HintTarget(
                background.Handle,
                new PixelRect(background.X, background.Y, background.Width, background.Height),
                background.CenterX,
                background.CenterY,
                IntPtr.Zero,
                IsForeground: false,
                ControlTypeName: "Button",
                Name: "background-target");

            await executor.ExecuteAsync(target, false, foreground.Handle);
            await WaitUntilAsync(() => background.LeftClicks >= 1);

            Assert.Equal(1, background.LeftClicks);
            Assert.Equal(0, foreground.LeftClicks);
        }
        finally
        {
            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }

    [InteractiveFact]
    [Trait("Category", "Interactive")]
    public async Task Execute_HandledUiaPattern_DoesNotSendSecondClick()
    {
        var savedCursor = WindowFixture.CaptureCursor();
        var savedForeground = WindowFixture.GetForeground();
        try
        {
            using var window = new WindowFixture(visible: true, x: 180, y: 160, width: 360, height: 240);
            var button = window.CreateButton("InvokeMe", 40, 40, 140, 36);
            Assert.NotEqual(IntPtr.Zero, button);
            Assert.True(window.TryBringToForeground(), "Could not bring the controlled test window to the foreground.");
            var (left, top, right, bottom) = WindowFixture.GetScreenBounds(button);
            var target = new HintTarget(
                window.Handle,
                new PixelRect(left, top, right - left, bottom - top),
                left + ((right - left) / 2),
                top + ((bottom - top) / 2),
                IntPtr.Zero,
                IsForeground: true,
                ControlTypeName: "Button",
                Name: "InvokeMe");
            var executor = new ActionExecutor();

            await executor.ExecuteAsync(target, true, window.Handle);
            await WaitUntilAsync(() => window.CommandClicks >= 1, 3000);
            await Task.Delay(100);

            Assert.Equal(1, window.CommandClicks);
            Assert.Equal(0, window.LeftClicks);
        }
        finally
        {
            WindowFixture.RestoreCursor(savedCursor);
            WindowFixture.RestoreForeground(savedForeground);
        }
    }
}
