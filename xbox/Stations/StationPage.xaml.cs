using RabbitEars.Core.Stations;
using RabbitEars.Ui;
using Windows.UI.Xaml;

namespace RabbitEars.Xbox;

/// <summary>A station: what is on, today's schedule and Tune in. The schedule's marks follow the clock while it is shown.</summary>
public sealed partial class StationPage : ScreenPage
{
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };

    public StationPage()
    {
        InitializeComponent();
        clock.Tick += OnTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public StationViewModel ViewModel => (StationViewModel)Screen!;

    private void OnLoaded(object sender, RoutedEventArgs e) => clock.Start();

    private void OnUnloaded(object sender, RoutedEventArgs e) => clock.Stop();

    private void OnTick(object? sender, object e) => ViewModel.Tick();
}
