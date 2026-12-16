using Conbase.Application.Construction;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V069 WBS_CODE_PATTERN: validation of the company pattern and the next code it suggests.</summary>
public class WbsCodePatternTests
{
    private static WbsNode N(long id, long? parent, string code, int level) =>
        new(id, parent, code, code, null, null, level, (int)id, null, null, 1m, 0m, "ACTIVE", false);

    [Theory]
    [InlineData("{L1}")]
    [InlineData("{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}")]
    [InlineData("HM{L1:0}.{L2}/{L3:000000}")]
    [InlineData("{PROJECT}{L1}_{L2}")]
    public void Valid_patterns_pass(string pattern) => Assert.Null(WbsCodePattern.Validate(pattern));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("ABC")]                     // no level
    [InlineData("{L2}")]                    // not in order
    [InlineData("{L1}{L2}")]                // no separator between levels
    [InlineData("{L1}-{L3}")]               // skips a level
    [InlineData("{L1}-{PROJECT}")]          // project after a level
    [InlineData("{L1:0a}")]                 // width not zeros
    [InlineData("{L1:0000000}")]            // width > 6
    [InlineData("{L1:00:00}")]
    [InlineData("{L1}-")]                   // text after the last level
    [InlineData("{X1}")]
    [InlineData("{L1")]                     // unclosed
    [InlineData("A B{L1}")]                 // space
    [InlineData("{L1}-<{L2}")]              // markup character
    public void Invalid_patterns_are_refused_with_a_reason(string? pattern) => Assert.NotNull(WbsCodePattern.Validate(pattern));

    [Fact]
    public void Pattern_longer_than_100_characters_is_refused() =>
        Assert.NotNull(WbsCodePattern.Validate(new string('A', 98) + "{L1}"));

    [Fact]
    public void Suggests_codes_level_by_level_and_skips_codes_already_taken()
    {
        const string pattern = "{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}";
        Assert.Equal("DA1-GD01", WbsCodePattern.Suggest(pattern, "DA1", [], null));
        var nodes = new List<WbsNode> { N(1, null, "DA1-GD01", 1), N(2, null, "DA1-GD03", 1), N(3, 1, "DA1-GD01-01", 2), N(4, 3, "DA1-GD01-01-007", 3) };
        Assert.Equal("DA1-GD04", WbsCodePattern.Suggest(pattern, "DA1", nodes, null));             // after the highest number
        Assert.Equal("DA1-GD01-02", WbsCodePattern.Suggest(pattern, "DA1", nodes, 1));
        Assert.Equal("DA1-GD03-01", WbsCodePattern.Suggest(pattern, "DA1", nodes, 2));
        Assert.Equal("DA1-GD01-01-008", WbsCodePattern.Suggest(pattern, "DA1", nodes, 3));
        // deeper than the pattern, unknown parent, invalid pattern → no suggestion (the caller falls back to "parent.NN")
        Assert.Null(WbsCodePattern.Suggest(pattern, "DA1", nodes, 4));
        Assert.Null(WbsCodePattern.Suggest(pattern, "DA1", nodes, 99));
        Assert.Null(WbsCodePattern.Suggest("{L2}", "DA1", nodes, null));
        // a code typed by hand that does not follow the pattern is ignored when numbering, but never suggested twice
        var manual = new List<WbsNode> { N(1, null, "MONG", 1), N(2, null, "01", 1) };
        Assert.Equal("02", WbsCodePattern.Suggest("{L1}", "X", manual, null));
    }
}
