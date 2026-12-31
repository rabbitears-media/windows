using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using RabbitEars.Core.Session;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace RabbitEars.Xbox;

/// <summary>The Xbox's sign-in: a code and its QR code, which an adult approves on another device.</summary>
public sealed partial class LinkPage : Page
{
    public LinkPage()
    {
        InitializeComponent();
    }

    public LinkViewModel ViewModel { get; private set; } = null!;

    public string LinkTitle => LinkViewModel.Title;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel = (LinkViewModel)e.Parameter;
        base.OnNavigatedTo(e);
        ViewModel.PropertyChanged += OnViewModelChanged;
        _ = ShowQrAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        base.OnNavigatedFrom(e);
    }

    public static Visibility GettingCode(LinkState state) => state == LinkState.Starting ? Visibility.Visible : Visibility.Collapsed;

    // The code dims once it is done with, as on tvOS.
    public static double QrOpacity(LinkState state) => state == LinkState.Waiting ? 1 : 0.2;

    private void OnLoaded(object sender, RoutedEventArgs e) => TvFocus.Later(UsePasswordButton);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinkViewModel.QrPng)) _ = ShowQrAsync();
    }

    private async Task ShowQrAsync()
    {
        var png = ViewModel.QrPng;
        if (png is null)
        {
            QrImage.Source = null;
            return;
        }
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.AsBuffer());
        stream.Seek(0);
        var bitmap = new BitmapImage();
        await bitmap.SetSourceAsync(stream);
        if (ReferenceEquals(ViewModel.QrPng, png)) QrImage.Source = bitmap;
    }
}
