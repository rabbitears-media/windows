using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RabbitEars.Core.Session;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary>
/// The Server field of the sign-in and join cards: a host behind a fixed scheme, checked when the
/// field is left or Enter is pressed, the mark of what the check found, and the servers found on this
/// network while none is.
/// </summary>
public sealed partial class ServerField : UserControl
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(ServerViewModel), typeof(ServerField), new PropertyMetadata(null, OnChanged));

    /// <summary>The address of the server the page is at, once checked; null before any is.</summary>
    public static readonly DependencyProperty CurrentProperty = DependencyProperty.Register(
        nameof(Current), typeof(string), typeof(ServerField), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty EncryptedProperty = DependencyProperty.Register(
        nameof(Encrypted), typeof(bool), typeof(ServerField), new PropertyMetadata(true, OnChanged));

    private string? last;

    public ServerField()
    {
        InitializeComponent();
    }

    public ServerViewModel? Model
    {
        get => (ServerViewModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public string? Current
    {
        get => (string?)GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    public bool Encrypted
    {
        get => (bool)GetValue(EncryptedProperty);
        set => SetValue(EncryptedProperty, value);
    }

    public bool FocusAddress() => AddressBox.Focus(FocusState.Programmatic);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ServerField)d).Bindings?.Update();

    private string Prefix(string? current, bool encrypted) => current is not null && !encrypted ? "http://" : "https://";

    private Brush PrefixBrush(string? current, bool encrypted) => current is not null && !encrypted ? Red() : Secondary();

    private static Brush Red() => (Brush)Application.Current.Resources["AccountRedBrush"];

    private static Brush Secondary() => (Brush)Application.Current.Resources["AccountSecondaryBrush"];

    private bool Checking(string? checking) => checking is not null;

    private Visibility ShowMark(string? current, string? checking) => current is not null && checking is null ? Visibility.Visible : Visibility.Collapsed;

    private string MarkGlyph(bool encrypted) => encrypted ? "\uE72E" : "\uE785";

    private string MarkName(bool encrypted) => encrypted ? "Encrypted" : "Not encrypted";

    private Brush MarkBrush(bool encrypted) => encrypted ? (Brush)Application.Current.Resources["AccountGreenBrush"] : Red();

    private string? Note(string? error, string? current, bool encrypted) =>
        error ?? (current is not null && !encrypted ? "Not encrypted. Use it only on a network you trust." : null);

    private Visibility ShowNote(string? error, string? current, bool encrypted) =>
        Note(error, current, encrypted) is null ? Visibility.Collapsed : Visibility.Visible;

    private Visibility ShowFound(string? current, int count) => current is null && count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        Check(false);
    }

    private void OnLostFocus(object sender, RoutedEventArgs e) => Check(true);

    // A field left as it was checked asks the server nothing; Enter asks again what a failure left.
    private void Check(bool once)
    {
        if (Model is not { } model) return;
        var text = model.Address.Trim();
        if (text.Length == 0 || string.Equals(text, Current, StringComparison.OrdinalIgnoreCase) || (once && text == last)) return;
        last = text;
        Submit.Run(model.CheckCommand);
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (Model is { } model && ((FrameworkElement)sender).Tag is FoundServerRow row) Submit.Run(model.PickCommand, row);
    }
}
