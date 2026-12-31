#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif

namespace RabbitEars.Ui;

/// <summary>Visibility from view-model state, for x:Bind functions: <c>Visibility="{x:Bind ui:Show.Text(ViewModel.Error), Mode=OneWay}"</c>.</summary>
public static class Show
{
    public static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Unless(bool hidden) => hidden ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shown while there is text, as an error or a note.</summary>
    public static Visibility Text(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shown while the value is set, as an optional row.</summary>
    public static Visibility Some(object? value) => value is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Shown while a count is above zero, as a list's header.</summary>
    public static Visibility Any(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;
}
