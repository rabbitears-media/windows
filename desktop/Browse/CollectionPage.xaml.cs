using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using RabbitEars.Core;
using RabbitEars.Core.Browse;
using RabbitEars.Core.Together;
using RabbitEars.Ui;

namespace RabbitEars.Desktop;

public sealed partial class CollectionPage : ScreenPage
{
    public CollectionPage()
    {
        InitializeComponent();
    }

    public CollectionViewModel ViewModel => (CollectionViewModel)Screen!;

    /// <summary>Watch Together on the movie Play plays: made as the page shows, before x:Bind first reads it, and gone with the page.</summary>
    public TitleTogether Together { get; private set; } = null!;

    protected override void Appear(ScreenViewModel screen)
    {
        Together = TitleTogether.For(App.Session.SignedIn!, ViewModel, () => ViewModel.PlayItemId);
        _ = Together.AppearAsync();
        base.Appear(screen);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Together.Disappear();
        Together.Dispose();
    }

    private void Retry(object sender, RoutedEventArgs e) => _ = ViewModel.ReloadAsync();

    private void OpenMore(object sender, RoutedEventArgs e) =>
        _ = AddMenu.ShowMoreAsync(this, (FrameworkElement)sender, new CollectionRoute(ViewModel.CollectionId), Together.CanOpen, take: Take);

    private void PlayRow(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CollectionRow row) ViewModel.PlayRowCommand.Execute(row);
    }

    // A click plays, so the menu leads with Go to details.
    private void RowMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is CollectionRow row) AddMenu.Open(this, (FrameworkElement)sender, row.Card, e, row.Card.Route);
    }

    /// <summary>More's rows this page runs itself: its place's, which it shows, and Watch Together on what Play plays.</summary>
    private bool Take(MenuEntry entry)
    {
        System.Windows.Input.ICommand? command = entry.Action switch
        {
            MenuAction.StartOverProgress => ViewModel.StartOverProgressCommand,
            MenuAction.SkipToNext => ViewModel.SkipToNextCommand,
            MenuAction.ClearProgress or MenuAction.DismissRun => ViewModel.ClearProgressCommand,
            MenuAction.WatchTogether => Together.OpenCommand,
            _ => null,
        };
        command?.Execute(null);
        return command is not null;
    }
}
