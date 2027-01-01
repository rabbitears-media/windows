using RabbitEars.Api.Models;
using RabbitEars.Core.Playback;
using RabbitEars.Core.Session;
using RabbitEars.Windows.Media;

namespace RabbitEars.Ui;

/// <summary>The capabilities the platform's player would send, for a page that asks the server how a title would play.</summary>
public static class DeviceSnapshot
{
    private static Task<DecoderSupport>? decoders;

    /// <summary>Probes the decoders once per launch; Auto quality, as the player starts.</summary>
    public static Func<Task<CapabilitySnapshot>> For(SignedIn signedIn, DeviceFacts facts) =>
        async () => Capabilities.Snapshot(await Decoders(), facts, signedIn.Server.Endpoint.IsLocalNetwork, QualityChoice.Auto);

    /// <summary>The platform's decoders, probed once per launch.</summary>
    public static Task<DecoderSupport> Decoders() => decoders ??= MediaPlayerAdapter.ProbeAsync();
}
