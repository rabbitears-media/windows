using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Session;
using Windows.System;
using Windows.UI;

namespace RabbitEars.Desktop;

/// <summary>Who's watching: the household's profiles, and the PIN sheet of one that has a PIN.</summary>
public sealed partial class WhoPage : SessionPage
{
    private static readonly Brush Empty = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));

    public WhoPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += OnChanged;
            FocusStep();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnChanged;
    }

    public WhoViewModel ViewModel => (WhoViewModel)Parameter!;

    public string Heading => WhoViewModel.Title;

    // One dot per PIN digit; the entered ones are gold.
    private Brush Dot(int entered, int position) => entered >= position ? (Brush)Application.Current.Resources["GoldBrush"] : Empty;

    private void OnChoose(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ProfileRow row) Submit.Run(ViewModel.ChooseCommand, row);
    }

    private void OnForgot(object sender, RoutedEventArgs e) => ForgotButton.Content = "An adult in your household can reset it.";

    // The keyboard types the PIN, wherever focus is on the sheet.
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ViewModel.PinProfile is null) return;
        if (Digit(e.Key) is { } digit) Submit.Run(ViewModel.TypeDigitCommand, digit);
        else if (e.Key == VirtualKey.Back) Submit.Run(ViewModel.DeleteDigitCommand);
        else if (e.Key == VirtualKey.Escape) Submit.Run(ViewModel.CancelPinCommand);
        else return;
        e.Handled = true;
    }

    private static string? Digit(VirtualKey key) =>
        key is >= VirtualKey.Number0 and <= VirtualKey.Number9 ? (key - VirtualKey.Number0).ToString()
        : key is >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9 ? (key - VirtualKey.NumberPad0).ToString()
        : null;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WhoViewModel.PinProfile)) DispatcherQueue.TryEnqueue(FocusStep);
    }

    private void FocusStep()
    {
        if (ViewModel.PinProfile is null) ProfilesView.Focus(FocusState.Programmatic);
        else
        {
            ForgotButton.Content = "Forgot PIN?";
            CancelButton.Focus(FocusState.Programmatic);
        }
    }
}
