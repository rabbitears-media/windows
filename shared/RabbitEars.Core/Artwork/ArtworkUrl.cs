using RabbitEars.Core.Server;

namespace RabbitEars.Core.Artwork;

public static class ArtworkUrl
{
    /// <summary>The widths getArtwork makes a narrower copy at.</summary>
    public static readonly IReadOnlyList<int> Widths = [185, 342, 780];

    /// <summary>
    /// The address to fetch for an image shown <paramref name="pixels"/> device pixels wide: the
    /// narrowest copy at least that wide when the server lists <see cref="ServerFeatures.ArtworkWidth"/>,
    /// else <paramref name="url"/> itself (also past the widest copy, for an unknown size
    /// (pixels &lt;= 0), and for any address that is not getArtwork's). Null for a missing url.
    /// </summary>
    public static string? At(string? url, int pixels, ServerFeatures features)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (pixels <= 0 || !features.Has(ServerFeatures.ArtworkWidth) || !url.Contains("/artwork/", StringComparison.Ordinal)
            || url.Contains('?', StringComparison.Ordinal)) return url;
        foreach (var width in Widths)
            if (width >= pixels) return $"{url}?width={width}";
        return url;
    }
}
