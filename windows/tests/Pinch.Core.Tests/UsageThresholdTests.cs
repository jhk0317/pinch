namespace Pinch.Core.Tests;

/// <summary>The Settings window's threshold field (Mac <c>ThresholdEditor.parsed</c>).</summary>
public class UsageThresholdTests
{
    [Theory]
    [InlineData("80", 80)]
    [InlineData(" 80 ", 80)]
    [InlineData("80%", 80)]
    [InlineData(" 95 % ", 95)]
    [InlineData("1", 1)]
    [InlineData("100%", 100)]
    [InlineData("007", 7)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("%", null)]
    [InlineData("0", null)]
    [InlineData("101", null)]
    [InlineData("-5", null)]
    [InlineData("+5", null)]
    [InlineData("8 0", null)]
    [InlineData("80%%", null)]
    [InlineData("%80", null)]
    [InlineData("12.5", null)]
    [InlineData("abc", null)]
    [InlineData("99999999999999999999", null)]
    [InlineData("٨٠", null)]
    public void ThresholdInputParses(string text, int? expected) => Assert.Equal(expected, UsageThresholds.Parse(text));

    [Fact]
    public void AddingKeepsTheListNormalized() =>
        Assert.Equal([10, 80, 100], UsageThresholds.Normalized([80, 100, .. new[] { UsageThresholds.Parse("10%")!.Value, 80 }]));
}
