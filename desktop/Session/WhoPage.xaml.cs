using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RabbitEars.Core.Session;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>Who's watching: the household's profiles, and the PIN pad of one that has a PIN.</summary>
public sealed partial class WhoPage : SessionPage
{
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

    public string PinHelp => WhoViewModel.PinHelp;

    private Visibility ShowProfiles(ProfileRow? pin) => pin is null ? Visibility.Visible : Visibility.Collapsed;

    // One dot per PIN digit; the entered ones are solid.
    private double Dot(int entered, int position) => entered >= position ? 1 : 0.25;

    private void OnChoose(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ProfileRow row) Submit.Run(ViewModel.ChooseCommand, row);
    }

    // The keyboard types the PIN, wherever focus is on the pad.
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

    private void FocusStep() =>
        (ViewModel.PinProfile is null ? (Control)ProfilesView : FirstKey).Focus(FocusState.Programmatic);
}
