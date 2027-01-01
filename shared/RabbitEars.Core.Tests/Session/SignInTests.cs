using System.Net.Http.Headers;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Tests.Session;

public class SignInTests
{
    public static TheoryData<string> Sets => [.. Contract.Sets];

    private static async Task<SignInViewModel> SignInPage(AppSession session)
    {
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        Assert.Equal(Phase.SignIn, session.Phase);
        var page = session.SignIn!;
        page.Email = " admin@example.test ";
        page.Password = "correct horse";
        return page;
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public async Task ASignInReadsEverySetAndKeepsTheSession(string set)
    {
        var server = Kit.Server(set).Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me(set)), 201);
        var store = new MemoryStore();
        var session = Kit.Session(new Network().Serve(Kit.Https, server), store);
        var page = await SignInPage(session);
        await page.SignInCommand.ExecuteAsync(null);

        Assert.Null(page.Error);
        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal("new-token", store.GetSecret("token"));
        Assert.Equal("https://media.example.com/", store.Get("server"));
        Assert.Equal("Test", store.Get("server-name"));
        Assert.Equal(set == "0.60.0" ? "0.60.0" : "0.64.0", store.Get("server-version"));
        var body = Assert.Single(server.Sent("POST", "/auth/sign-in")).Json;
        Assert.Equal("admin@example.test", body.GetProperty("email").GetString());
        Assert.Equal("Test Device", body.GetProperty("deviceName").GetString());
        Assert.Equal("web", body.GetProperty("platform").GetString());
        Assert.Equal("Bearer new-token", server.Sent("POST", "/me/lock")[0].Authorization()!.ToString());
    }

    [Fact]
    public async Task ARefusedSignInSaysWhyInWords()
    {
        var server = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        var page = await SignInPage(session);

        server.On("POST", "/auth/sign-in", _ => FakeServer.Refusal(401, "unauthorized", "Bad credentials."));
        await page.SignInCommand.ExecuteAsync(null);
        Assert.Equal("Email or password is wrong.", page.Error);

        server.On("POST", "/auth/sign-in", _ =>
        {
            var many = FakeServer.Refusal(429, "too_many_requests");
            many.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return many;
        });
        await page.SignInCommand.ExecuteAsync(null);
        Assert.Equal("Too many attempts. Try again in 2 minutes.", page.Error);

        server.On("POST", "/auth/sign-in", _ => Kit.TooOld());
        await page.SignInCommand.ExecuteAsync(null);
        Assert.Equal("This app needs an update. media.example.com no longer supports this version. Update Rabbit Ears to continue.", page.Error);

        server.On("POST", "/auth/sign-in", _ => FakeServer.Refusal(400, "bad_request", "Email is required."));
        await page.SignInCommand.ExecuteAsync(null);
        Assert.Equal("Email is required.", page.Error);
        Assert.Equal(Phase.SignIn, session.Phase);
    }

    [Fact]
    public async Task ATokenTheStoreDoesNotKeepIsSignedOut()
    {
        var server = Kit.Server().Json("POST", "/auth/sign-in", Kit.SignInResult(Kit.Me()), 201);
        var session = Kit.Session(new Network().Serve(Kit.Https, server), new Forgetful());
        var page = await SignInPage(session);
        await page.SignInCommand.ExecuteAsync(null);

        Assert.Equal("This device couldn’t keep the sign-in. Try again.", page.Error);
        Assert.Equal(Phase.SignIn, session.Phase);
        Assert.Single(server.Sent("POST", "/auth/sign-out"));
    }

    [Fact]
    public async Task AForgottenPasswordIsOfferedOnlyWhereTheServerEmailsResetLinks()
    {
        var server = Kit.Server();
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        var page = await SignInPage(session);
        await Kit.Until(() => page.ServerName == "Test");
        Assert.False(page.OffersPasswordReset);

        server.Json("GET", "/health", Kit.Health(passwordReset: true)).On("POST", "/auth/password-resets", _ => FakeServer.Answer(202));
        page.ChangeServerCommand.Execute(null);
        var offered = await SignInPage(Kit.Session(new Network().Serve(Kit.Https, server)));
        await Kit.Until(() => offered.OffersPasswordReset);
        offered.ForgotPasswordCommand.Execute(null);
        Assert.Equal(SignInStep.Forgot, offered.Step);
        await offered.SendResetCommand.ExecuteAsync(null);
        Assert.Equal(SignInStep.Sent, offered.Step);
        Assert.Equal("admin@example.test", server.Sent("POST", "/auth/password-resets")[0].Json.GetProperty("email").GetString());
    }

    [Fact]
    public async Task AnAdultInSeveralHouseholdsPicksThisDevicesBeforeWhosWatching()
    {
        var own = Guid.CreateVersion7();
        var visiting = Guid.CreateVersion7();
        var server = Kit.Server().Json("POST", "/auth/sign-in",
            Kit.SignInResult(Kit.Me(), households: $$"""[{"id":"{{own}}","name":"Home"},{"id":"{{visiting}}","name":"The Riveras"}]"""), 201)
            .On("PUT", "/me/household", _ => FakeServer.Answer(204));
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        var page = await SignInPage(session);
        await page.SignInCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Household, session.Phase);
        var household = session.Household!;
        Assert.Equal("Which household is this PC in?", household.Title);
        Assert.Equal([new HouseholdRow(own, "Home", "Yours"), new HouseholdRow(visiting, "The Riveras", "Visiting")], household.Households);
        Assert.Equal(["Home · Yours", "The Riveras · Visiting"], household.Households.Select(h => h.Label));
        await household.ChooseCommand.ExecuteAsync(household.Households[1]);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Equal(visiting.ToString(), Assert.Single(server.Sent("PUT", "/me/household")).Json.GetProperty("householdId").GetString());
    }

    [Fact]
    public async Task ChoosingTheAdultsOwnHouseholdMovesNothing()
    {
        var own = Guid.CreateVersion7();
        var server = Kit.Server().Json("POST", "/auth/sign-in",
            Kit.SignInResult(Kit.Me(), households: $$"""[{"id":"{{own}}","name":"Home"},{"id":"{{Guid.CreateVersion7()}}","name":"Away"}]"""), 201);
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        var page = await SignInPage(session);
        await page.SignInCommand.ExecuteAsync(null);
        await session.Household!.ChooseCommand.ExecuteAsync(session.Household.Households[0]);

        Assert.Equal(Phase.Who, session.Phase);
        Assert.Empty(server.Sent("PUT", "/me/household"));
    }

    private sealed class Forgetful : IAppStore
    {
        private readonly MemoryStore store = new();

        public string? Get(string key) => store.Get(key);

        public void Set(string key, string? value) => store.Set(key, value);

        public string? GetSecret(string key) => null;

        public void SetSecret(string key, string? value)
        {
        }

        public void Clear() => store.Clear();
    }
}

public class JoinTests
{
    [Theory]
    [InlineData("7kq4mnp2", "7KQ4-MNP2")]
    [InlineData(" 7KQ4 - MNP2 ", "7KQ4-MNP2")]
    [InlineData("7KQ4-MNP", null)]
    [InlineData("7KQ4-MNP0", null)]
    [InlineData("7KQ4-MNPI", null)]
    public void ACodeIsEightSymbolsWithoutLookalikes(string typed, string? code) => Assert.Equal(code, JoinCode.Normalize(typed));

    [Theory]
    [InlineData("https://media.example.com/join/7kq4-mnp2", "https://media.example.com/", "7KQ4-MNP2")]
    [InlineData("http://192.168.1.5:8477/join/7KQ4MNP2?x=1", "https://192.168.1.5:8477/", "7KQ4-MNP2")]
    [InlineData("https://media.example.com/joinx/7KQ4-MNP2", null, null)]
    [InlineData("https://media.example.com/join/7KQ4-MNP2/more", null, null)]
    [InlineData("media.example.com/join/7KQ4-MNP2", null, null)]
    public void AnInviteLinkNamesItsServerAndCode(string link, string? server, string? code)
    {
        var parsed = JoinCode.ParseLink(link);
        Assert.Equal(server, parsed?.Server.BaseUri.ToString());
        Assert.Equal(code, parsed?.Code);
    }

    [Theory]
    [InlineData("abcd", "ABCD")]
    [InlineData("abcd2", "ABCD-2")]
    [InlineData("ab-cd 2345 67", "ABCD-2345")]
    public void ATypedCodeTakesItsDash(string typed, string shown) => Assert.Equal(shown, JoinCode.Dashed(typed));

    private static async Task<(AppSession, JoinViewModel)> JoinPage(FakeServer server)
    {
        var session = Kit.Session(new Network().Serve(Kit.Https, server));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.JoinCommand.Execute(null);
        Assert.Equal(Phase.Join, session.Phase);
        return (session, session.Join!);
    }

    [Fact]
    public async Task ACodeIsLookedUpThenTheAccountIsCreatedAndSignedIn()
    {
        var server = Kit.Server()
            .Json("GET", "/join/7KQ4-MNP2", """{"name":"Sam","expiresAt":"2027-01-07T00:00:00Z"}""")
            .Json("POST", "/join/7KQ4-MNP2", Kit.SignInResult(Kit.Me()), 201);
        var (session, page) = await JoinPage(server);
        page.Code = "7kq4 mnp2";
        await page.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(JoinStep.Account, page.Step);
        Assert.Equal("Someone invited you to Test", page.Invited);
        Assert.False(page.CreateCommand.CanExecute(null));
        page.Password = "short";
        Assert.Equal("Use at least 12 characters.", page.PasswordError);
        page.Password = "a long enough password";
        page.Confirmation = "a long enough passworx";
        Assert.Equal("Passwords don’t match.", page.ConfirmationError);
        page.Confirmation = "a long enough password";
        Assert.True(page.CreateCommand.CanExecute(null));
        await page.CreateCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Who, session.Phase);
        var body = Assert.Single(server.Sent("POST", "/join/7KQ4-MNP2")).Json;
        Assert.Equal("Sam", body.GetProperty("name").GetString());
        Assert.Equal("web", body.GetProperty("platform").GetString());
    }

    [Fact]
    public async Task AnInviteLinkForAnotherServerChecksThatServerAndJoinsThere()
    {
        const string other = "https://other.example.com";
        var there = Kit.Server().Json("GET", "/join/7KQ4-MNP2", """{"name":"Sam","invitedBy":"Alex"}""");
        var session = Kit.Session(new Network().Serve(Kit.Https, Kit.Server()).Serve(other, there));
        await session.LaunchAsync(Kit.Cancel);
        session.Server.Address = "media.example.com";
        await session.Server.CheckAsync();
        session.SignIn!.JoinCommand.Execute(null);
        var page = session.Join!;
        page.Code = $"{other}/join/7kq4-mnp2";
        await page.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(Phase.Join, session.Phase);
        Assert.NotSame(page, session.Join);
        await Kit.Until(() => session.Join!.Step == JoinStep.Account);
        Assert.Equal("Alex invited you to Test", session.Join!.Invited);
        Assert.Single(there.Sent("GET", "/join/7KQ4-MNP2"));
    }

    [Fact]
    public async Task AnInviteLinkForThisServerIsLookedUpHere()
    {
        var server = Kit.Server().Json("GET", "/join/7KQ4-MNP2", """{"name":"Sam"}""");
        var (session, page) = await JoinPage(server);
        page.Code = "https://media.example.com/join/7kq4-mnp2";
        await page.LookUpCommand.ExecuteAsync(null);
        Assert.Same(page, session.Join);
        Assert.Equal(JoinStep.Account, page.Step);
    }

    [Fact]
    public async Task AnUnknownOrMalformedCodeSaysSo()
    {
        var (_, page) = await JoinPage(Kit.Server());
        page.Code = "7KQ4";
        await page.LookUpCommand.ExecuteAsync(null);
        Assert.Equal("Enter all eight characters.", page.Error);

        page.Code = "7KQ4-MNP2";
        await page.LookUpCommand.ExecuteAsync(null);
        Assert.Equal(JoinStep.Invalid, page.Step);
    }
}
