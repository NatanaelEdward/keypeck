namespace KeyPeck.Core;

public static class LifecyclePolicy
{
    public const int WmDisplayChange = 0x007E;
    public const int WmPowerBroadcast = 0x0218;
    public const int WmWtsSessionChange = 0x02B1;
    public const int WtsSessionUnlock = 0x8;
    public const int PbtApmResumeAutomatic = 0x12;

    public static bool IsResume(int message, long wParam) =>
        (message == WmWtsSessionChange && wParam == WtsSessionUnlock)
        || (message == WmPowerBroadcast && wParam == PbtApmResumeAutomatic)
        || message == WmDisplayChange;
}
