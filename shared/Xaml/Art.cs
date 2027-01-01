#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
#endif
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using RabbitEars.Core.Artwork;
using RabbitEars.Core.Server;
using RabbitEars.Core.Session;
using Windows.Storage.Streams;

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:Art.Url</c> on an Image shows a server image (a Card's Artwork, an avatar) at the width the
/// image is drawn, fetched with the device's token through a cache of the session's current server
/// connection, kept on the session's shelf for when the server can't send it, and decoded at that
/// width. A new address, as a recycled list container gets, cancels
/// the load it replaces.
/// </summary>
public static class Art
{
    private static AppSession? session;
    private static ServerConnection? cachedFor;
    private static ArtworkCache? cache;
    private static readonly ConditionalWeakTable<Image, CancellationTokenSource> Loads = new();

    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(Art), new PropertyMetadata(null, (o, _) => Show((Image)o)));

    public static string? GetUrl(Image image) => (string?)image.GetValue(UrlProperty);

    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);

    /// <summary>The app's session, set once at launch.</summary>
    public static void Use(AppSession appSession) => session = appSession;

    // A new connection (another server, sign-in, sign-out) starts a new cache.
    private static ArtworkCache? Cache()
    {
        var connection = session?.Connection;
        if (connection != cachedFor) (cachedFor, cache) = (connection, connection is null ? null : new ArtworkCache(connection, session!.Shelf, downloaded: session.Downloads is { } downloads ? downloads.KeptArt : null));
        return cache;
    }

    private static void Show(Image image)
    {
        if (Loads.TryGetValue(image, out var previous))
        {
            previous.Cancel();
            Loads.Remove(image);
        }
        image.Source = null;
        image.SizeChanged -= WhenSized;
        if (GetUrl(image) is not { Length: > 0 } || Cache() is not { } from) return;
        if (image.ActualWidth > 0) _ = LoadAsync(image, from);
        else image.SizeChanged += WhenSized;
    }

    private static void WhenSized(object sender, SizeChangedEventArgs e)
    {
        var image = (Image)sender;
        image.SizeChanged -= WhenSized;
        if (Cache() is { } from && GetUrl(image) is { Length: > 0 }) _ = LoadAsync(image, from);
    }

    private static async Task LoadAsync(Image image, ArtworkCache from)
    {
        var cancel = new CancellationTokenSource();
        Loads.AddOrUpdate(image, cancel);
        var pixels = (int)Math.Ceiling(image.ActualWidth * (image.XamlRoot?.RasterizationScale ?? 1));
        var features = session?.SignedIn?.Features ?? ServerFeatures.None;
        if (ArtworkUrl.At(GetUrl(image), pixels, features) is not { } url) return;
        try
        {
            var bytes = await from.GetAsync(url, cancel.Token);
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage { DecodePixelWidth = pixels };
            await bitmap.SetSourceAsync(stream);
            if (!cancel.IsCancellationRequested) image.Source = bitmap;
        }
        // A cancelled load, or an image that cannot load, leaves the card's own background showing.
        catch (Exception)
        {
        }
    }
}
