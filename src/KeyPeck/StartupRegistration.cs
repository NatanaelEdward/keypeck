using KeyPeck.Core;
using Microsoft.Win32;

namespace KeyPeck;

internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KeyPeck";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) is string value
                && StartupPolicy.IsCurrentCommand(value, Environment.ProcessPath ?? string.Empty);
        }
        catch
        {
            return false;
        }
    }

    public static bool HasValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string? error)
    {
        error = null;
        try
        {
            var path = enabled ? Environment.ProcessPath : null;
            if (enabled && string.IsNullOrEmpty(path))
            {
                error = "Could not determine the KeyPeck executable path.";
                return false;
            }

            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true);
            if (key == null)
            {
                error = "Could not open the Windows startup registry key.";
                return false;
            }

            if (enabled)
            {
                key.SetValue(ValueName, "\"" + path + "\"");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            error = "Windows denied access to the startup setting.";
            return false;
        }
        catch (System.Security.SecurityException)
        {
            error = "Windows denied access to the startup setting.";
            return false;
        }
        catch (Exception ex)
        {
            error = "Could not update the startup setting: " + ex.Message;
            return false;
        }
    }
}
