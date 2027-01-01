using RabbitEars.Api.Models;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class DeepLinkTests
{
    private static readonly Guid Id = Guid.Parse("01a2c383-0000-7000-8000-000000000007");
    private static readonly Guid Profile = Guid.Parse("01a2c383-0000-7000-8000-000000000001");

    public static TheoryData<string, bool, bool> Links => new()
    {
        { $"rabbit-ears://item/{Id}", false, false },
        { $"rabbit-ears://play/{Id}", true, false },
        { $"rabbit-ears://item/{Id}?profile={Profile}", false, true },
        { $"rabbit-ears://play/{Id}?profile={Profile}", true, true },
        { $"rabbit-ears://play/{Id}/", true, false },
        { $"RABBIT-EARS://play/{Id}", true, false },
        { $"rabbit-ears://item/{Id.ToString().ToUpperInvariant()}", false, false },
        { $"rabbit-ears://item/{Id}?profile={Profile}&from=shelf", false, true },
    };

    [Theory]
    [MemberData(nameof(Links))]
    public void ParsesEachRouteWithAndWithoutAProfile(string text, bool play, bool named) =>
        Assert.Equal(new DeepLink(play, Id, named ? Profile : null), DeepLink.Parse(text));

    [Theory]
    [InlineData("https://item/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears://show/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears://item")]
    [InlineData("rabbit-ears://item/")]
    [InlineData("rabbit-ears://item/not-an-id")]
    [InlineData("rabbit-ears://item/0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("rabbit-ears://item/01a2c383-0000-7000-8000-000000000007/extra")]
    [InlineData("rabbit-ears:item/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears:///item/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears://someone@item/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears://item:80/01a2c383-0000-7000-8000-000000000007")]
    [InlineData("rabbit-ears://item/01a2c383-0000-7000-8000-000000000007?profile=")]
    [InlineData("rabbit-ears://item/01a2c383-0000-7000-8000-000000000007?profile=nobody")]
    [InlineData("rabbit-ears://item/01a2c383-0000-7000-8000-000000000007?profile=01a2c383-0000-7000-8000-000000000001&profile=01a2c383-0000-7000-8000-000000000002")]
    [InlineData("")]
    [InlineData(null)]
    public void IgnoresWhatIsNotOneOfOurLinks(string? text) => Assert.Null(DeepLink.Parse(text));

    [Fact]
    public void PicksTheLinkedProfileOnlyWithoutAPin()
    {
        var kid = Guid.Parse("01a2c383-0000-7000-8000-000000000002");
        Account[] profiles = [new() { Id = Profile, Name = "Ada" }, new() { Id = kid, Name = "Kit", HasPin = true }];
        Assert.Equal(Profile, new DeepLink(false, Id, Profile).Profile(profiles)?.Id);
        Assert.Null(new DeepLink(false, Id, kid).Profile(profiles));
        Assert.Null(new DeepLink(false, Id, Guid.Parse("01a2c383-0000-7000-8000-000000000003")).Profile(profiles));
        Assert.Null(new DeepLink(false, Id, null).Profile(profiles));
    }

    [Theory]
    [InlineData("movie", true)]
    [InlineData("episode", true)]
    [InlineData("show", false)]
    [InlineData("season", false)]
    public async Task TheItemDecidesWhetherPlayPlays(string kind, bool plays)
    {
        var server = new FakeServer().Json("GET", $"/items/{Id}", $$"""{"id":"{{Id}}","kind":"{{kind}}","title":"T"}""");
        var signedIn = server.SignIn(new Me { ActiveProfileId = Profile });
        Assert.Equal(new ItemRoute(Id), await new DeepLink(false, Id, null).RouteAsync(signedIn, default));
        Assert.Equal(plays ? new PlayerRoute(new PlayRequest(Id)) : new ItemRoute(Id), await new DeepLink(true, Id, null).RouteAsync(signedIn, default));
    }

    [Fact]
    public async Task AnItemTheServerDoesNotShowIsUnavailable()
    {
        var signedIn = new FakeServer().SignIn(new Me { ActiveProfileId = Profile });
        Assert.Null(await new DeepLink(true, Id, null).RouteAsync(signedIn, default));
    }
}
