using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class NudgeHudLayoutTests
{
    [Fact]
    public void Create_FormatsTextWithMonitorCellAndPointer()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 150, 273, "s", 2);

        Assert.Equal("M2 s 150,273", hud.Text);
        Assert.Equal(150, hud.PointerX);
        Assert.Equal(273, hud.PointerY);
        Assert.Equal(22, NudgeHudLayout.HudHeight);
        Assert.Equal(22, hud.BadgeRect.Height);
        Assert.Equal(96, hud.BadgeRect.Width);
    }

    [Fact]
    public void Create_UsesMinimumBadgeWidthOf80()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 1, 2, "s", 1);

        Assert.Equal("M1 s 1,2", hud.Text);
        Assert.Equal(80, hud.BadgeRect.Width);
        Assert.Equal(22, hud.BadgeRect.Height);
    }

    [Fact]
    public void Create_ScalesBadgeWidthWithTextLength()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 400, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 1234, 5678, "abc", 12);

        Assert.Equal("M12 abc 1234,5678", hud.Text);
        Assert.Equal(131, hud.BadgeRect.Width);
        Assert.Equal(22, hud.BadgeRect.Height);
    }

    [Fact]
    public void Create_PrefersAboveCell()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(100, 174, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_UsesBelowCellWhenAboveWouldLeaveMonitor()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 0, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(100, 104, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_UsesBelowCellWhenItFitsExactlyAtMonitorBottom()
    {
        var monitor = new PixelRect(0, 0, 500, 126);
        var cell = new PixelRect(100, 0, 200, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(100, 104, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_FallsBackInsideCellTopLeftWhenNeitherAboveNorBelowFits()
    {
        var monitor = new PixelRect(100, 50, 1920, 1080);
        var cell = new PixelRect(200, 50, 300, 1080);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(204, 54, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_ClampsBadgeXToMonitorRightEdge()
    {
        var monitor = new PixelRect(0, 0, 500, 400);
        var cell = new PixelRect(460, 200, 40, 50);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(420, 174, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_ClampsBadgeInsideMonitorForNegativeOriginCell()
    {
        var monitor = new PixelRect(0, 0, 500, 300);
        var cell = new PixelRect(-10, -50, 40, 400);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(0, 0, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_ClampsInsideNegativeOriginMonitor()
    {
        var monitor = new PixelRect(-1920, 0, 1920, 1080);
        var cell = new PixelRect(-70, 0, 70, 100);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(-80, 104, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_NarrowMonitorSmallerThanBadge_KeepsMonitorOrigin()
    {
        var monitor = new PixelRect(10, 10, 60, 100);
        var cell = new PixelRect(10, 40, 60, 50);

        var hud = NudgeHudLayout.Create(monitor, cell, 5, 6, "s", 1);

        Assert.Equal(new PixelRect(10, 14, 80, 22), hud.BadgeRect);
    }

    [Fact]
    public void Create_ScalesGeometryWithDpi()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(
            monitor,
            cell,
            150,
            273,
            "s",
            2,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25);

        Assert.Equal(new PixelRect(100, 168, 120, 28), hud.BadgeRect);
    }

    [Fact]
    public void Create_ScalesGeometryWithDpiAndBadgeScale()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(
            monitor,
            cell,
            150,
            273,
            "s",
            2,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25,
            badgeScale: 2.0);

        Assert.Equal(new PixelRect(100, 141, 240, 55), hud.BadgeRect);
    }

    [Fact]
    public void Create_MinimumWidthScalesAndBadgeScaleIsNormalized()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var cell = new PixelRect(100, 200, 200, 100);

        var hud = NudgeHudLayout.Create(
            monitor,
            cell,
            1,
            2,
            "s",
            1,
            dpiScaleX: 2.0,
            dpiScaleY: 2.0,
            badgeScale: 0.5);

        Assert.Equal(new PixelRect(100, 160, 128, 36), hud.BadgeRect);
    }

    [Fact]
    public void Create_ClampsScaledBadgeToMonitorRightEdge()
    {
        var monitor = new PixelRect(0, 0, 500, 400);
        var cell = new PixelRect(460, 200, 40, 50);

        var hud = NudgeHudLayout.Create(
            monitor,
            cell,
            5,
            6,
            "s",
            1,
            dpiScaleX: 1.25,
            dpiScaleY: 1.25,
            badgeScale: 2.0);

        Assert.Equal(new PixelRect(300, 141, 200, 55), hud.BadgeRect);
    }

    [Fact]
    public void OverlayBounds_IsUnionOfCellAndBadge()
    {
        var cell = new PixelRect(100, 200, 200, 100);

        Assert.Equal(
            new PixelRect(50, 150, 250, 150),
            NudgeHudLayout.OverlayBounds(cell, new PixelRect(50, 150, 80, 22)));
        Assert.Equal(
            cell,
            NudgeHudLayout.OverlayBounds(cell, new PixelRect(120, 220, 80, 22)));
        Assert.Equal(
            new PixelRect(100, 200, 230, 100),
            NudgeHudLayout.OverlayBounds(cell, new PixelRect(250, 250, 80, 22)));
    }
}
