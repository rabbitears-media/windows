using System.Text.Json;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Tests.Format;

public class WordsTests
{
    public static TheoryData<string, string, string> PossessiveCases()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var c in JsonDocument.Parse(Contract.Resource("possessive.json")).RootElement.GetProperty("cases").EnumerateArray())
            data.Add(c.GetProperty("case").GetString()!, c.GetProperty("name").GetString()!, c.GetProperty("possessive").GetString()!);
        return data;
    }

    [Theory]
    [MemberData(nameof(PossessiveCases))]
    public void FormsAPossessiveAsTheServerDoes(string description, string name, string possessive)
    {
        Assert.NotEmpty(description);
        Assert.Equal(possessive, Words.Possessive(name));
    }

    [Theory]
    [InlineData("Ada", "Ada’s household")]
    [InlineData("Chris", "Chris’ household")]
    public void NamesAnUnnamedHouseholdByItsOwner(string owner, string label) =>
        Assert.Equal(label, Words.HouseholdLabel(null, owner));

    [Fact]
    public void NamesAHouseholdByItsOwnNameElseYours()
    {
        Assert.Equal("The Riveras", Words.HouseholdLabel("The Riveras", "Ada"));
        Assert.Equal("your household", Words.HouseholdLabel(null, null));
    }

    [Theory]
    [InlineData(0, "0 titles")]
    [InlineData(1, "1 title")]
    [InlineData(2, "2 titles")]
    [InlineData(1234, "1234 titles")]
    public void CountsANoun(int n, string text) => Assert.Equal(text, Words.Count(n, "title"));

    [Fact]
    public void CountsAnIrregularNoun()
    {
        Assert.Equal("1 library", Words.Count(1, "library", "libraries"));
        Assert.Equal("3 libraries", Words.Count(3, "library", "libraries"));
    }

    [Fact]
    public void JoinsPartsThatExist()
    {
        Assert.Equal("a · b", Words.Join("a", null, "", "b"));
        Assert.Equal("", Words.Join(null, ""));
        Assert.Equal("Action, Drama", Words.List(["Action", null, "", "Drama"]));
        Assert.Equal("", Words.List([]));
    }
}
