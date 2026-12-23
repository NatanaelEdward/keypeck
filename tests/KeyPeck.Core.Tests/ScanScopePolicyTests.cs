using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ScanScopePolicyTests
{
    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("progman", true)]
    [InlineData("WORKERW", true)]
    [InlineData("wOrKeRw", true)]
    [InlineData(" Progman ", true)]
    [InlineData(" WorkerW ", true)]
    [InlineData("ProgmanX", false)]
    [InlineData("Worker", false)]
    [InlineData("Shell_TrayWnd", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsDesktopShellClass_MatchesProgmanAndWorkerWCaseInsensitively(string? className, bool expected)
    {
        Assert.Equal(expected, TargetPolicy.IsDesktopShellClass(className));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void IsInForegroundOnlyScope_RequiresForegroundOnlyWhenEnabled(
        bool isForeground,
        bool onlyForeground,
        bool expected)
    {
        Assert.Equal(expected, TargetPolicy.IsInForegroundOnlyScope(isForeground, onlyForeground));
    }
}
