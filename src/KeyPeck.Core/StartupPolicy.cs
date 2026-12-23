namespace KeyPeck.Core;

public static class StartupPolicy
{
    public static bool IsCurrentCommand(string? value, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var command = value.Trim();
        string path;
        if (command.StartsWith('"'))
        {
            var closingQuote = command.IndexOf('"', 1);
            if (closingQuote < 0)
            {
                return false;
            }

            if (command[(closingQuote + 1)..].Trim().Length != 0)
            {
                return false;
            }

            path = command[1..closingQuote].Trim();
        }
        else
        {
            path = command;
        }

        if (path.Length == 0)
        {
            return false;
        }

        return string.Equals(Normalize(path), Normalize(executablePath), StringComparison.OrdinalIgnoreCase);
    }

    // Unchecking must also remove a stale KeyPeck Run value that points at an old exe path.
    public static bool NeedsUpdate(bool requestedEnabled, bool currentMatches, bool valueExists) =>
        requestedEnabled != currentMatches || (!requestedEnabled && valueExists);

    private static string Normalize(string path)
    {
        var trimmed = path.Trim();
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return trimmed;
        }
    }
}
