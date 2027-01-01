using RabbitEars.Api.Models;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;

namespace RabbitEars.Core.Playback;

/// <summary>Asks the server how an item would play on this device, for the verdict a details page says.</summary>
internal static class PlayabilityCheck
{
    /// <summary>
    /// The verdict for the capabilities the player would send; null when the server does not give one:
    /// unreachable, refused, or unreadable. Only a failure nothing expected is reported.
    /// </summary>
    public static async Task<Verdict?> AskAsync(SignedIn signedIn, Guid item, Func<Task<CapabilitySnapshot>> snapshot)
    {
        try
        {
            return (await signedIn.Api.Items[item].Playability.PostAsync(await snapshot()))?.Verdict;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (e is not (ApiFailure or HttpRequestException or TimeoutException)) signedIn.Reporter.Report("playability", e);
            return null;
        }
    }
}
