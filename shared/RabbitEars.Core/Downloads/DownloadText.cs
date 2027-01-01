using RabbitEars.Api.Models;
using RabbitEars.Core.Format;

namespace RabbitEars.Core.Downloads;

/// <summary>What the Download entries, their prompt and the Downloads page say.</summary>
public static class DownloadText
{
    public const string Download = "Download";
    public const string BigTitle = "This is a lot";
    public const string DontAskAgain = "Download, don’t ask again";
    public const string Cancel = "Cancel";
    public const string Failed = "Can’t download";

    public static string Label(DownloadQuality quality) => quality switch
    {
        DownloadQuality.Original => "Original",
        DownloadQuality.OneZeroEightZerop => "1080p",
        DownloadQuality.SevenTwoZerop => "720p",
        DownloadQuality.FourEightZerop => "480p",
        DownloadQuality.ThreeSixZerop => "360p",
        _ => "AAC 256",
    };

    /// <summary>"Downloaded (720p)" for a copy at a picture size; "Downloaded" for the original, audio or many titles.</summary>
    public static string Downloaded(DownloadQuality? quality) =>
        quality is DownloadQuality.OneZeroEightZerop or DownloadQuality.SevenTwoZerop or DownloadQuality.FourEightZerop or DownloadQuality.ThreeSixZerop
            ? $"Downloaded ({Label(quality.Value)})" : "Downloaded";

    /// <summary>What a library's Quality offers: Original or AAC 256 for music, else the picture sizes.</summary>
    public static IReadOnlyList<DownloadQuality> Choices(bool music) => music
        ? [DownloadQuality.Original, DownloadQuality.Aac256]
        : [DownloadQuality.Original, DownloadQuality.OneZeroEightZerop, DownloadQuality.SevenTwoZerop, DownloadQuality.FourEightZerop, DownloadQuality.ThreeSixZerop];

    /// <summary>"51 titles, about 12.3 GB, on this device."</summary>
    public static string Message(DownloadPlan plan) => $"{Words.Count(plan.Count, "title")}, about {MediaText.FileSize(plan.SizeBytes)}, on this device.";
}
