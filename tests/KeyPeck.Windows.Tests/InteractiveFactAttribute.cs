namespace KeyPeck.Windows.Tests;

public sealed class InteractiveFactAttribute : FactAttribute
{
    public const string OptInVariable = "KEYPECK_INTERACTIVE_TESTS";

    public InteractiveFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(OptInVariable), "1", StringComparison.Ordinal))
        {
            Skip = $"Set {OptInVariable}=1 in an isolated disposable Windows session to run real-input tests.";
        }
    }
}
