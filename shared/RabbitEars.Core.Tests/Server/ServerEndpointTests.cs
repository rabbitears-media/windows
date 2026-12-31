using RabbitEars.Core.Server;

namespace RabbitEars.Core.Tests.Server;

public class ServerEndpointTests
{
    [Theory]
    [InlineData("media.example.com", "https://media.example.com/")]
    [InlineData("  Media.Example.COM  ", "https://media.example.com/")]
    [InlineData("http://media.example.com:8477/web/?x=1#y", "https://media.example.com:8477/")]
    [InlineData("https://user:pw@media.example.com:443", "https://media.example.com/")]
    [InlineData("192.168.1.20:8477", "https://192.168.1.20:8477/")]
    [InlineData("[fd00::1]:9000", "https://[fd00::1]:9000/")]
    public void FromInputTidiesToAnHttpsOrigin(string input, string expected) =>
        Assert.Equal(expected, ServerEndpoint.FromInput(input)!.BaseUri.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("media example.com")]
    [InlineData("ftp://media.example.com")]
    [InlineData(".example.com")]
    [InlineData("example.com.")]
    public void FromInputRefusesWhatIsNoAddress(string input) => Assert.Null(ServerEndpoint.FromInput(input));

    [Fact]
    public void PlainFallsBackToTheServersOwnPortUnlessOneWasTyped()
    {
        Assert.Equal("http://nas.local:8477/", ServerEndpoint.FromInput("nas.local")!.Plain.BaseUri.ToString());
        Assert.Equal("http://nas.local:9000/", ServerEndpoint.FromInput("nas.local:9000")!.Plain.BaseUri.ToString());
    }

    [Fact]
    public void APinnedEndpointIsTlsAtThePlainPortAndPlaysMediaOverPlainHttp()
    {
        var pinned = ServerEndpoint.FromInput("192.168.1.20")!.Plain.Pinned("ab");
        Assert.Equal("https://192.168.1.20:8477/", pinned.BaseUri.ToString());
        Assert.True(pinned.Encrypted);
        Assert.Equal("http://192.168.1.20:8477/", pinned.MediaBase.ToString());
        Assert.Equal("192.168.1.20", pinned.Display);
    }

    [Fact]
    public void DisplayShowsOnlyAPortThatIsNotTheDefault()
    {
        Assert.Equal("media.example.com", ServerEndpoint.FromInput("media.example.com")!.Display);
        Assert.Equal("media.example.com:8443", ServerEndpoint.FromInput("media.example.com:8443")!.Display);
        Assert.Equal("nas.local", ServerEndpoint.FromInput("nas.local")!.Plain.Display);
        Assert.Equal("nas.local:80", ServerEndpoint.FromInput("http://nas.local:80")!.Plain.Display);
    }

    [Theory]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.0.9", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("[fd12::1]", true)]
    [InlineData("[fe80::1]", true)]
    [InlineData("[2001:db8::1]", false)]
    [InlineData("nas.local", true)]
    [InlineData("localhost", true)]
    [InlineData("media.example.com", false)]
    public void IsLocalNetwork(string host, bool local) =>
        Assert.Equal(local, ServerEndpoint.FromInput(host)!.IsLocalNetwork);
}
