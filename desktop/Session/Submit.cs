using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace RabbitEars.Desktop;

/// <summary><c>local:Submit.To</c> on a field: Enter runs the command when it can run, as a form's default button.</summary>
public static class Submit
{
    public static readonly DependencyProperty ToProperty = DependencyProperty.RegisterAttached(
        "To", typeof(ICommand), typeof(Submit), new PropertyMetadata(null, OnToChanged));

    public static ICommand? GetTo(UIElement field) => (ICommand?)field.GetValue(ToProperty);

    public static void SetTo(UIElement field, ICommand? value) => field.SetValue(ToProperty, value);

    /// <summary>Runs command with parameter, if it can run: a list item's click is not gated by its button.</summary>
    public static void Run(ICommand command, object? parameter = null)
    {
        if (command.CanExecute(parameter)) command.Execute(parameter);
    }

    private static void OnToChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var field = (UIElement)d;
        field.KeyDown -= OnKeyDown;
        if (e.NewValue is not null) field.KeyDown += OnKeyDown;
    }

    private static void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || GetTo((UIElement)sender) is not { } command) return;
        e.Handled = true;
        Run(command);
    }
}
