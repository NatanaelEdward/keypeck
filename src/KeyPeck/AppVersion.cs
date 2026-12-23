using System.Reflection;

namespace KeyPeck;

internal static class AppVersion
{
    public const string ReleasesUrl = "https://github.com/NatanaelEdward/keypeck/releases";

    public static string Display { get; } = GetDisplay();

    private static string GetDisplay()
    {
        var assembly = typeof(App).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Trim();
        if (!string.IsNullOrEmpty(informational))
        {
            var metadata = informational.IndexOf('+');
            if (metadata >= 0)
            {
                informational = informational[..metadata].Trim();
            }

            if (!string.IsNullOrEmpty(informational))
            {
                return informational;
            }
        }

        var version = assembly.GetName().Version?.ToString().Trim();
        return string.IsNullOrEmpty(version) ? "0.0.0" : version;
    }
}
