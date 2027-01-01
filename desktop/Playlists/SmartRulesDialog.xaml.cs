using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Api.Models;
using RabbitEars.Core.Playlists;

namespace RabbitEars.Desktop;

/// <summary>The rule editor of a smart playlist or station; it closes itself once the rules are saved (<see cref="SmartRulesViewModel.IsDone"/>).</summary>
public sealed partial class SmartRulesDialog : ContentDialog
{
    public SmartRulesDialog(SmartRulesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SmartRulesViewModel.IsDone) && viewModel.IsDone) Hide();
        };
    }

    public SmartRulesViewModel ViewModel { get; }

    public string PersonalNote => SmartRulesViewModel.PersonalNote;

    private void Appear(ContentDialog sender, ContentDialogOpenedEventArgs args) => _ = ViewModel.LoadAsync();

    // Saving is asynchronous: the dialog stays open, and closes itself when the rules are saved.
    private void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (ViewModel.SaveCommand.CanExecute(null)) ViewModel.SaveCommand.Execute(null);
    }

    private void ChooseTopMatch(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is Choice<SmartMatch> choice) ViewModel.TopMatch = choice.Value;
    }

    private void ChooseGroupMatch(object sender, SelectionChangedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SmartGroupDraft group } && e.AddedItems.FirstOrDefault() is Choice<SmartMatch> choice)
            group.Match = choice.Value;
    }

    private void ChooseField(object sender, SelectionChangedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SmartConditionDraft row } && e.AddedItems.FirstOrDefault() is Choice<SmartField> choice)
            row.Field = choice.Value;
    }

    private void ChooseOperator(object sender, SelectionChangedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SmartConditionDraft row } && e.AddedItems.FirstOrDefault() is Choice<SmartOperator> choice)
            row.Operator = choice.Value;
    }

    private void ChooseOrder(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is Choice<SmartField?> choice) ViewModel.OrderField = choice.Value;
    }

    private void ChooseDirection(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedIndex: >= 0 } box) ViewModel.Descending = box.SelectedIndex == 1;
    }

    private void AddCondition(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SmartGroupDraft group && ViewModel.AddConditionCommand.CanExecute(group))
            ViewModel.AddConditionCommand.Execute(group);
    }

    private void ShowSuggestions(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SmartConditionDraft row } at) return;
        var menu = new MenuFlyout();
        foreach (var rating in row.Suggestions)
        {
            var item = new MenuFlyoutItem { Text = rating };
            item.Click += (_, _) => row.Value = rating;
            menu.Items.Add(item);
        }
        menu.ShowAt(at);
    }

    private void RemoveCondition(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SmartConditionDraft row && ViewModel.RemoveConditionCommand.CanExecute(row))
            ViewModel.RemoveConditionCommand.Execute(row);
    }
}
