using VimiumDesktop.Native;

namespace VimiumDesktop;

internal static class Program
{
    private const string MutexName = "Local\\VimiumDesktop.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            NativeMethods.MessageBoxW(
                IntPtr.Zero,
                "Vimium Desktop is already running. Look for the yellow \"f\" in the notification area.",
                "Vimium Desktop",
                NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_SETFOREGROUND);
            return 0;
        }

        using var app = new App();
        return app.Run(args.Any(arg => arg.Equals("--settings", StringComparison.OrdinalIgnoreCase)));
    }
}
