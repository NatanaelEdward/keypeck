namespace KeyPeck.Core;

public readonly record struct InputFocusCandidate(int ControlTypeOrder, int Y, int X, int Width, int Height);

public static class InputFocusPicker
{
    public static int Choose(IReadOnlyList<InputFocusCandidate> candidates)
    {
        var best = -1;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (best < 0 || IsBetter(candidates[i], candidates[best]))
            {
                best = i;
            }
        }

        return best;
    }

    private static bool IsBetter(InputFocusCandidate candidate, InputFocusCandidate current)
    {
        if (candidate.ControlTypeOrder != current.ControlTypeOrder)
        {
            return candidate.ControlTypeOrder < current.ControlTypeOrder;
        }

        if (candidate.Y != current.Y)
        {
            return candidate.Y < current.Y;
        }

        return candidate.X < current.X;
    }
}
