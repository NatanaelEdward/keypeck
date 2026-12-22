using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class HintMatcherTests
{
    private static HintMatcher Create15() => new(HintLabels.Generate(15));

    [Fact]
    public void Constructor_ShowsAllLabelsInitially()
    {
        var matcher = Create15();
        Assert.Equal("", matcher.Prefix);
        Assert.Equal(Enumerable.Range(0, 15), matcher.VisibleIndices);
        Assert.Null(matcher.CompletedIndex);
    }

    [Fact]
    public void Type_PrefixFiltersAndPreservesOrder()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa", "sd", "as", "aa" });

        var result = matcher.Type('s');

        Assert.Equal(HintKeyResult.Updated, result);
        Assert.Equal("s", matcher.Prefix);
        Assert.Equal(new[] { 0, 1, 2 }, matcher.VisibleIndices);
        Assert.Null(matcher.CompletedIndex);
    }

    [Fact]
    public void Type_CompletingLabelSetsCompletedIndex()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa", "sd" });

        Assert.Equal(HintKeyResult.Updated, matcher.Type('s'));
        Assert.Equal(HintKeyResult.Completed, matcher.Type('a'));
        Assert.Equal(1, matcher.CompletedIndex);
        Assert.Equal("sa", matcher.Prefix);
    }

    [Fact]
    public void Type_SaOnGeneratedFifteenCompletesIndexOne()
    {
        var matcher = Create15();
        Assert.Equal(HintKeyResult.Updated, matcher.Type('s'));
        Assert.Equal(HintKeyResult.Completed, matcher.Type('a'));
        Assert.Equal(1, matcher.CompletedIndex);
    }

    [Fact]
    public void Type_IsCaseInsensitive()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa" });
        Assert.Equal(HintKeyResult.Updated, matcher.Type('S'));
        Assert.Equal("s", matcher.Prefix);
        Assert.Equal(HintKeyResult.Completed, matcher.Type('A'));
        Assert.Equal(1, matcher.CompletedIndex);
    }

    [Fact]
    public void Type_NonAlphabetCharIsIgnored()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa" });
        Assert.Equal(HintKeyResult.Ignored, matcher.Type('z'));
        Assert.Equal("", matcher.Prefix);
        Assert.Equal(new[] { 0, 1 }, matcher.VisibleIndices);
    }

    [Fact]
    public void Type_CharWithNoMatchReturnsNoMatch()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa" });
        Assert.Equal(HintKeyResult.NoMatch, matcher.Type('d'));
        Assert.Equal("", matcher.Prefix);
    }

    [Fact]
    public void Type_FixedLengthLabelsNeverCompleteEarly()
    {
        var matcher = Create15();
        Assert.Equal(HintKeyResult.Updated, matcher.Type('s'));
        Assert.Null(matcher.CompletedIndex);
    }

    [Fact]
    public void Backspace_RemovesLastCharAndRestoresMatches()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa", "sd", "as" });
        matcher.Type('s');

        Assert.True(matcher.Backspace());
        Assert.Equal("", matcher.Prefix);
        Assert.Equal(new[] { 0, 1, 2, 3 }, matcher.VisibleIndices);
    }

    [Fact]
    public void Backspace_EmptyPrefixReturnsFalse()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa" });
        Assert.False(matcher.Backspace());
    }

    [Fact]
    public void Backspace_AfterCompletedLabel_ClearsCompletionAndRestoresPrefix()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa", "sd" });
        matcher.Type('s');
        matcher.Type('a');
        Assert.Equal(1, matcher.CompletedIndex);

        Assert.True(matcher.Backspace());
        Assert.Equal("s", matcher.Prefix);
        Assert.Null(matcher.CompletedIndex);
        Assert.Equal(new[] { 0, 1, 2 }, matcher.VisibleIndices);
    }

    [Fact]
    public void Type_NoMatchAfterPrefix_LeavesPrefixAndMatchesUnchanged()
    {
        var matcher = new HintMatcher(new[] { "ss", "sa", "as" });
        matcher.Type('s');
        Assert.Equal(HintKeyResult.NoMatch, matcher.Type('d'));
        Assert.Equal("s", matcher.Prefix);
        Assert.Equal(new[] { 0, 1 }, matcher.VisibleIndices);
    }

    [Fact]
    public void Constructor_RejectsEmptyLabelList()
    {
        Assert.Throws<ArgumentException>(() => new HintMatcher(Array.Empty<string>()));
    }

    [Fact]
    public void Type_ThreeCharacterLabel_UpdatesTwiceThenCompletes()
    {
        var matcher = new HintMatcher(new[] { "sss", "ssa", "sas" });

        Assert.Equal(HintKeyResult.Updated, matcher.Type('s'));
        Assert.Equal(new[] { 0, 1, 2 }, matcher.VisibleIndices);
        Assert.Equal(HintKeyResult.Updated, matcher.Type('s'));
        Assert.Equal(new[] { 0, 1 }, matcher.VisibleIndices);
        Assert.Equal(HintKeyResult.Completed, matcher.Type('a'));
        Assert.Equal(1, matcher.CompletedIndex);
    }

    [Fact]
    public void Type_ThreeCharacterWrongLastChar_NoMatch()
    {
        var matcher = new HintMatcher(new[] { "sss", "ssa" });
        matcher.Type('s');
        matcher.Type('s');
        Assert.Equal(HintKeyResult.NoMatch, matcher.Type('d'));
        Assert.Null(matcher.CompletedIndex);
    }
}
