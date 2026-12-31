namespace RabbitEars.Core.Tests;

/// <summary>Each recorded set reads through the generated client: unknown fields and values are passed over.</summary>
public class ContractReadTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task MeAndHealthRead(string set)
    {
        var api = Contract.Server(set).Connect().Api;
        var cancel = TestContext.Current.CancellationToken;
        var me = await api.Me.GetAsync(cancellationToken: cancel);
        Assert.NotNull(me?.ActiveProfileId);
        Assert.NotEmpty(me!.Profiles!);
        Assert.Contains(me.Profiles!, p => p.Id == me.ActiveProfileId);
        var health = await api.Health.GetAsync(cancellationToken: cancel);
        Assert.False(string.IsNullOrEmpty(health?.Version));
    }
}
