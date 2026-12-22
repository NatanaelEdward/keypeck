namespace VimiumDesktop.Core;

public enum HintKeyResult
{
    Ignored,
    Updated,
    Completed,
    NoMatch,
}

public sealed class HintMatcher
{
    private readonly string[] _labels;
    private readonly List<int> _visible = new();

    public HintMatcher(IReadOnlyList<string> labels)
    {
        if (labels.Count == 0)
        {
            throw new ArgumentException("At least one label is required.", nameof(labels));
        }

        _labels = labels.Select(label => label.ToLowerInvariant()).ToArray();
        Prefix = string.Empty;
        RebuildVisible();
    }

    public string Prefix { get; private set; }

    public IReadOnlyList<int> VisibleIndices => _visible;

    public int? CompletedIndex { get; private set; }

    public HintKeyResult Type(char key)
    {
        var lower = char.ToLowerInvariant(key);
        if (!HintLabels.Alphabet.Contains(lower))
        {
            return HintKeyResult.Ignored;
        }

        var candidate = Prefix + lower;
        var hasMatch = false;
        for (var i = 0; i < _labels.Length; i++)
        {
            if (_labels[i].StartsWith(candidate, StringComparison.Ordinal))
            {
                hasMatch = true;
                if (_labels[i].Length == candidate.Length)
                {
                    Prefix = candidate;
                    RebuildVisible();
                    CompletedIndex = i;
                    return HintKeyResult.Completed;
                }
            }
        }

        if (!hasMatch)
        {
            return HintKeyResult.NoMatch;
        }

        Prefix = candidate;
        RebuildVisible();
        return HintKeyResult.Updated;
    }

    public bool Backspace()
    {
        if (Prefix.Length == 0)
        {
            return false;
        }

        Prefix = Prefix[..^1];
        CompletedIndex = null;
        RebuildVisible();
        return true;
    }

    private void RebuildVisible()
    {
        CompletedIndex = null;
        _visible.Clear();
        for (var i = 0; i < _labels.Length; i++)
        {
            if (_labels[i].StartsWith(Prefix, StringComparison.Ordinal))
            {
                _visible.Add(i);
            }
        }
    }
}
