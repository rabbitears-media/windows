using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class LibraryPage : ScreenPage, ISelectsTiles
{
    private SelectionSync? picks;

    public LibraryPage()
    {
        InitializeComponent();
        // Ctrl+Alt+1 to 4 choose the sorts in the menu's order, as choosing one there does.
        for (var n = 0; n < 4; n++)
        {
            var index = n;
            var accelerator = new KeyboardAccelerator
            {
                Key = global::Windows.System.VirtualKey.Number1 + index,
                Modifiers = global::Windows.System.VirtualKeyModifiers.Control | global::Windows.System.VirtualKeyModifiers.Menu,
            };
            accelerator.Invoked += (sender, args) =>
            {
                args.Handled = true;
                if (index < ViewModel.Sorts.Count) ViewModel.SetSortCommand.Execute(ViewModel.Sorts[index].Sort);
            };
            KeyboardAccelerators.Add(accelerator);
        }
    }

    public LibraryViewModel ViewModel => (LibraryViewModel)Screen!;

    LibrarySelection ISelectsTiles.Selection => ViewModel.Selection;

    IEnumerable<ListViewBase> ISelectsTiles.Lists => [CardGrid];

    // The view each tab shows, in tab order; null is the page's own titles.
    private static readonly ListsView?[] TabViews = [null, ListsView.Collections, ListsView.Playlists, ListsView.Stations];

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Lists.ViewModel = ViewModel.Views;
        ViewModel.Views.PropertyChanged += OnViewsChanged;
        ShowTab();
        picks = new SelectionSync(CardGrid, ViewModel.Selection);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        picks?.Dispose();
        ViewModel.Views.PropertyChanged -= OnViewsChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnViewsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KindViews.Current)) ShowTab();
    }

    private void ShowTab()
    {
        var item = Tabs.Items[Array.IndexOf(TabViews, ViewModel.Views.Current)];
        if (Tabs.SelectedItem != item) Tabs.SelectedItem = item;
    }

    // A view the page refuses (Playlists once none is offered) leaves the tab on the view in place.
    private void ChooseView(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.Items.IndexOf(sender.SelectedItem) is not (var index and >= 0)) return;
        ViewModel.Views.Choose(TabViews[index]);
        ShowTab();
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void BeginSelecting(object sender, RoutedEventArgs e) => ViewModel.Selection.Begin();

    /// <summary>A click opens a card, except while selecting, when the list toggles it, and with Ctrl or Shift down, which starts selecting with it.</summary>
    private void OpenOrPick(object sender, ItemClickEventArgs e)
    {
        if (ViewModel.Selection.Active || (e.ClickedItem is { } row && SelectionSync.Begin(CardGrid, ViewModel.Selection, row))) return;
        OpenCard(sender, e);
    }

    // Each order with the current one checked, then Reverse Order, as macOS's Sort By menu lists them.
    private void FillSort(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var choice in ViewModel.Sorts)
            menu.Items.Add(new ToggleMenuFlyoutItem
            {
                Text = choice.Title,
                IsChecked = choice.Selected,
                Command = ViewModel.SetSortCommand,
                CommandParameter = choice.Sort,
            });
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new ToggleMenuFlyoutItem
        {
            Text = "Reverse Order",
            IsChecked = ViewModel.Reversed,
            Command = ViewModel.SetReversedCommand,
            CommandParameter = !ViewModel.Reversed,
        });
    }

    private void FillGenres(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        AddPick(menu, ViewModel.AnyGenre, ViewModel.GenreId is null, () => ViewModel.GenreId = null);
        foreach (var genre in ViewModel.Genres)
            AddPick(menu, genre.Name, ViewModel.GenreId == genre.Id, () => ViewModel.GenreId = genre.Id);
    }

    private void FillAudiences(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var choice in ViewModel.AudienceChoices)
            AddPick(menu, choice.Name, ViewModel.For == choice.Audience, () => ViewModel.For = choice.Audience);
    }

    private static void AddPick(MenuFlyout menu, string text, bool chosen, Action choose)
    {
        var item = new RadioMenuFlyoutItem { Text = text, IsChecked = chosen, GroupName = "pick" };
        item.Click += (_, _) => choose();
        menu.Items.Add(item);
    }
}
