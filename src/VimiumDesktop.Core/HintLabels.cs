namespace VimiumDesktop.Core;

public static class HintLabels
{
    public const string Alphabet = "sadfjklewcmpgh";

    public static IReadOnlyList<string> Generate(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (count == 0)
        {
            return Array.Empty<string>();
        }

        var length = 1;
        var capacity = Alphabet.Length;
        while (capacity < count)
        {
            length++;
            capacity *= Alphabet.Length;
        }

        var labels = new string[count];
        for (var i = 0; i < count; i++)
        {
            var chars = new char[length];
            var value = i;
            for (var pos = length - 1; pos >= 0; pos--)
            {
                chars[pos] = Alphabet[value % Alphabet.Length];
                value /= Alphabet.Length;
            }

            labels[i] = new string(chars);
        }

        return labels;
    }
}
