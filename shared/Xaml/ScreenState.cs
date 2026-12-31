#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using RabbitEars.Core;

namespace RabbitEars.Ui;

/// <summary>
/// What a screen shows by its load state, for x:Bind functions:
/// <c>Visibility="{x:Bind ui:ScreenState.Ready(ViewModel.IsLoading, ViewModel.Error), Mode=OneWay}"</c>.
/// </summary>
public static class ScreenState
{
    /// <summary>Shown once the first load has succeeded.</summary>
    public static Visibility Ready(bool loading, string? error) => loading || error is not null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shown once the first load has succeeded and found nothing.</summary>
    public static Visibility Empty(bool loading, string? error, int count) => !loading && error is null && count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shown once the first load has succeeded and every one of four lists is empty.</summary>
    public static Visibility Empty(bool loading, string? error, int first, int second, int third, int fourth) =>
        Empty(loading, error, first + second + third + fourth);

    /// <summary>A Retry button's command: loads the screen again.</summary>
    public static ICommand Retry(ScreenViewModel screen) => new AsyncRelayCommand(screen.ReloadAsync);
}
