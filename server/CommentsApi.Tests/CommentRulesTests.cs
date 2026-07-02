using CommentsApi;

namespace CommentsApi.Tests;

public class CommentRulesTests
{
    private static readonly DateTime Created = new(2026, 7, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CanModify_JustInsideWindow_IsTrue()
        => Assert.True(CommentRules.CanModify(Created, Created.AddMinutes(5).AddSeconds(-1)));

    [Fact]
    public void CanModify_ExactlyAtBoundary_IsTrue()
        => Assert.True(CommentRules.CanModify(Created, Created.AddMinutes(5)));

    [Fact]
    public void CanModify_JustPastWindow_IsFalse()
        => Assert.False(CommentRules.CanModify(Created, Created.AddMinutes(5).AddMilliseconds(1)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeContent_Empty_ReturnsError(string? raw)
        => Assert.NotNull(CommentRules.NormalizeContent(raw, out _));

    [Fact]
    public void NormalizeContent_Exactly1000Chars_IsValid()
    {
        Assert.Null(CommentRules.NormalizeContent(new string('a', 1000), out var content));
        Assert.Equal(1000, content.Length);
    }

    [Fact]
    public void NormalizeContent_1001Chars_ReturnsError()
        => Assert.NotNull(CommentRules.NormalizeContent(new string('a', 1001), out _));

    [Fact]
    public void NormalizeContent_TrimsWhitespace()
    {
        Assert.Null(CommentRules.NormalizeContent("  hello  ", out var content));
        Assert.Equal("hello", content);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeName_Empty_ReturnsError(string? raw)
        => Assert.NotNull(CommentRules.NormalizeName(raw, out _));

    [Fact]
    public void NormalizeName_Exactly100Chars_IsValid()
        => Assert.Null(CommentRules.NormalizeName(new string('n', 100), out _));

    [Fact]
    public void NormalizeName_101Chars_ReturnsError()
        => Assert.NotNull(CommentRules.NormalizeName(new string('n', 101), out _));

    [Fact]
    public void NormalizeName_TrimsWhitespace()
    {
        Assert.Null(CommentRules.NormalizeName(" Ada ", out var name));
        Assert.Equal("Ada", name);
    }
}
