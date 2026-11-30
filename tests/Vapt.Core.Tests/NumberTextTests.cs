namespace Vapt.Core.Tests;

public class NumberTextTests
{
    [Theory]
    [InlineData("1,09 GB", "1|,|09 GB")]
    [InlineData("12.345,6", "12|.|345|,|6")]
    [InlineData("48 °C", "48 °C")]
    [InlineData(",5", ",|5")]
    [InlineData("fim...", "fim|...")]
    [InlineData("", "")]
    public void Splits_punctuation_and_keeps_the_text(string value, string parts)
    {
        var split = NumberText.Split(value).ToList();
        Assert.Equal(parts, string.Join('|', split.Select(p => p.Text)));
        Assert.All(split, p => Assert.Equal(p.Text[0] is ',' or '.', p.Punctuation));
    }
}
