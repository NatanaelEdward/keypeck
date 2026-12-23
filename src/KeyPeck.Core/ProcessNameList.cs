namespace KeyPeck.Core;

public static class ProcessNameList
{
    public static List<string> NormalizeSorted(IEnumerable<string?>? names)
    {
        var result = new List<string>();
        if (names is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var normalized = AppSettings.NormalizeProcessName(name);
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }
}
