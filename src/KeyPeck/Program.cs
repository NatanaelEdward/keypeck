using KeyPeck.Native;

namespace KeyPeck;

internal static class Program
{
    private const string MutexName = "Local\\KeyPeck.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            var hwnd = NativeMethods.FindWindowW("KeyPeckHidden", null);
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.PostMessageW(hwnd, App.WmShowSettings, IntPtr.Zero, IntPtr.Zero);
            }
            else
            {
                NativeMethods.MessageBoxW(
                    IntPtr.Zero,
                    "KeyPeck is already running. Look for the yellow \"f\" in the notification area.",
                    "KeyPeck",
                    NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_SETFOREGROUND);
            }

            return 0;
        }

        using var app = new App();
        return app.Run(args.Any(arg => arg.Equals("--settings", StringComparison.OrdinalIgnoreCase)));
    }
}
