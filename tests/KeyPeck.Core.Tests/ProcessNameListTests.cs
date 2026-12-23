using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class ProcessNameListTests
{
    [Fact]
    public void NormalizeSorted_Null_ReturnsEmpty()
    {
        Assert.Empty(ProcessNameList.NormalizeSorted(null));
    }

    [Fact]
    public void NormalizeSorted_NormalizesDedupesAndSortsOrdinal()
    {
        var names = new List<string?>
        {
            "Notepad.EXE",
            null,
            "notepad",
            "   ",
            " .exe ",
            " Chrome ",
            "calc",
            "ALPHA",
            "alpha.exe",
            "  Paint.Exe  ",
            "7zip",
            "mspaint",
        };

        var result = ProcessNameList.NormalizeSorted(names);

        Assert.Equal(new[] { "7zip", "alpha", "calc", "chrome", "mspaint", "notepad", "paint" }, result);
    }

    [Fact]
    public void NormalizeSorted_AllEmptyOrNull_ReturnsEmpty()
    {
        Assert.Empty(ProcessNameList.NormalizeSorted(new string?[] { null, "", "   ", ".exe", "  .EXE  " }));
    }

    [Fact]
    public void NormalizeSorted_DoesNotMutateInput()
    {
        var names = new List<string?> { " Notepad.EXE ", "notepad" };

        ProcessNameList.NormalizeSorted(names);

        Assert.Equal(new string?[] { " Notepad.EXE ", "notepad" }, names);
    }
}
