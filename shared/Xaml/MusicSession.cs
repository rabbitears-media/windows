using RabbitEars.Core;
using RabbitEars.Core.Music;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Windows.Media;
using RabbitEars.Windows.Music;

namespace RabbitEars.Ui;

/// <summary>The signed-in profile's music player on the platform's media player, while its shell is open.</summary>
public sealed class MusicSession
{
    private readonly WindowsAudioPlayer output = new();

    public MusicSession(SignedIn signedIn, ClientInfo client)
    {
        Task<DecoderSupport>? decoders = null;
        // Music shows no picture, so any display stands in for the screen.
        var device = new DeviceFacts(client.Name, 1920, 1080);
        Player = new MusicPlayer(signedIn, output, async _ =>
            Capabilities.Snapshot(await (decoders ??= MediaPlayerAdapter.ProbeAsync()), device, signedIn.Server.Endpoint.IsLocalNetwork, QualityChoice.Auto));
        output.Attach(Player, signedIn.Server.GetBytesAsync);
    }

    public MusicPlayer Player { get; }

    /// <summary>Ends what plays, as at sign-out or a change of profile.</summary>
    public async Task CloseAsync()
    {
        await Player.StopAsync();
        Player.Dispose();
        output.Dispose();
    }
}
