using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class StartupPolicyTests
{
    private const string Exe = @"C:\Program Files\KeyPeck\KeyPeck.exe";

    [Fact]
    public void QuotedCurrentPath_Matches()
    {
        Assert.True(StartupPolicy.IsCurrentCommand("\"" + Exe + "\"", Exe));
    }

    [Fact]
    public void UnquotedCurrentPath_Matches()
    {
        Assert.True(StartupPolicy.IsCurrentCommand(Exe, Exe));
    }

    [Fact]
    public void DifferentPath_DoesNotMatch()
    {
        Assert.False(StartupPolicy.IsCurrentCommand("\"C:\\Other\\KeyPeck.exe\"", Exe));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NullOrEmptyValue_DoesNotMatch(string? value)
    {
        Assert.False(StartupPolicy.IsCurrentCommand(value, Exe));
    }

    [Fact]
    public void CaseInsensitivePath_Matches()
    {
        Assert.True(StartupPolicy.IsCurrentCommand("\"c:\\PROGRAM FILES\\keypeck\\KeyPeck.EXE\"", Exe));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\KeyPeck\\KeyPeck.exe\" --minimized")]
    [InlineData("\"C:\\Program Files\\KeyPeck\\KeyPeck.exe\" /background")]
    [InlineData("C:\\Program Files\\KeyPeck\\KeyPeck.exe --minimized")]
    public void ExtraArguments_DoNotMatch(string value)
    {
        Assert.False(StartupPolicy.IsCurrentCommand(value, Exe));
    }

    [Fact]
    public void TrailingWhitespace_IsTrimmed()
    {
        Assert.True(StartupPolicy.IsCurrentCommand("  \"C:\\Program Files\\KeyPeck\\KeyPeck.exe\"  \t", Exe));
        Assert.True(StartupPolicy.IsCurrentCommand("C:\\Program Files\\KeyPeck\\KeyPeck.exe   ", Exe));
    }

    [Fact]
    public void EmptyExecutablePath_DoesNotMatch()
    {
        Assert.False(StartupPolicy.IsCurrentCommand("\"" + Exe + "\"", ""));
        Assert.False(StartupPolicy.IsCurrentCommand("\"" + Exe + "\"", "   "));
    }

    [Fact]
    public void UnbalancedQuote_DoesNotMatch()
    {
        Assert.False(StartupPolicy.IsCurrentCommand("\"C:\\Program Files\\KeyPeck\\KeyPeck.exe", Exe));
        Assert.False(StartupPolicy.IsCurrentCommand("\"\"", Exe));
    }

    [Fact]
    public void DotSegments_AreNormalized()
    {
        Assert.True(StartupPolicy.IsCurrentCommand("\"C:\\Program Files\\KeyPeck\\.\\KeyPeck.exe\"", Exe));
    }

    [Fact]
    public void InvalidPathCharacters_DoNotThrow()
    {
        Assert.False(StartupPolicy.IsCurrentCommand("bad\0path", Exe));
        Assert.False(StartupPolicy.IsCurrentCommand("\"bad\0path\"", Exe));
    }
}
