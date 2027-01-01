using RabbitEars.Api.Models;
using RabbitEars.Core.Shell;

namespace RabbitEars.Core.Tests.Shell;

public class ShellHistoryTests
{
    private static readonly Route Home = new HomeRoute();
    private static readonly Route Movies = new LibraryRoute(LibraryKind.Movies);
    private static readonly Route Twister = new ItemRoute(Guid.NewGuid());
    private static readonly Route Paxton = new PersonRoute(Guid.NewGuid());
    private static readonly Route Aliens = new ItemRoute(Guid.NewGuid());
    private static readonly Route Player = new PlayerRoute(new PlayRequest(Guid.NewGuid()));

    private readonly List<Page> made = [];

    private ShellHistory History() => new(route =>
    {
        var page = new Page(route);
        made.Add(page);
        return page;
    });

    private static Route? Shown(ShellHistory history) => history.Current?.Route;

    [Fact]
    public void BackOffersForwardAndANewPageDropsIt()
    {
        var history = History();
        history.Show(Home);
        Assert.False(history.CanGoBack);
        history.Go(Twister);
        var twister = history.Current!.Screen;
        history.Go(Paxton);
        var paxton = history.Current!.Screen;
        Assert.Empty(history.Back());
        Assert.Equal(Twister, Shown(history));
        Assert.True(history.CanGoForward);
        history.Forward();
        Assert.Same(paxton, history.Current!.Screen);
        Assert.False(history.CanGoForward);
        history.Back();
        Assert.Equal([paxton], history.Go(Aliens));
        Assert.False(history.CanGoForward);
        history.Back();
        Assert.Same(twister, history.Current!.Screen);
    }

    [Fact]
    public void EachSectionComesBackAsItWasLeft()
    {
        var history = History();
        history.Show(Home);
        history.Go(Twister);
        history.Go(Paxton);
        history.Back();
        var twister = history.Current!.Screen;
        Assert.Empty(history.Show(Movies));
        Assert.Equal(Movies, Shown(history));
        Assert.Equal(Movies, history.Section);
        Assert.False(history.CanGoBack);
        history.Go(Aliens);
        Assert.Empty(history.Show(Home));
        Assert.Equal(Home, history.Section);
        Assert.Same(twister, history.Current!.Screen);
        Assert.True(history.CanGoBack);
        Assert.True(history.CanGoForward);
        history.Show(Movies);
        Assert.Equal(Aliens, Shown(history));
        Assert.DoesNotContain(made, p => p.Disposed);
    }

    [Fact]
    public void ChoosingTheSectionInViewGoesBackToItsFirstPage()
    {
        var history = History();
        history.Show(Home);
        var home = history.Current!.Screen;
        history.Go(Twister);
        history.Go(Paxton);
        history.Back();
        var dropped = history.Show(Home);
        Assert.Same(home, history.Current!.Screen);
        Assert.False(history.CanGoBack);
        Assert.False(history.CanGoForward);
        Assert.Equal(2, dropped.Count);
        Assert.DoesNotContain(home, dropped);
    }

    [Fact]
    public void APlayerLeftIsNotGoneForwardTo()
    {
        var history = History();
        history.Show(Home);
        history.Go(Twister);
        history.Go(Player);
        Assert.True(history.PlayerShown);
        var player = history.Current!.Screen;
        Assert.Equal([player], history.Back());
        Assert.False(history.PlayerShown);
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void APageThatClosesItselfTakesTheWayForwardWithIt()
    {
        var history = History();
        history.Show(Home);
        history.Go(Twister);
        var twister = history.Current!.Screen;
        history.Go(Paxton);
        var paxton = history.Current!.Screen;
        history.Back();
        Assert.Equal([twister, paxton], history.Close());
        Assert.Equal(Home, Shown(history));
        Assert.False(history.CanGoForward);
        Assert.Empty(history.Close());
    }

    [Fact]
    public void StartAndClearForgetEverySection()
    {
        var history = History();
        history.Show(Home);
        history.Go(Twister);
        history.Show(Movies);
        Assert.Equal(3, history.Start(Movies).Count);
        Assert.Equal(Movies, Shown(history));
        history.Show(Home);
        Assert.Equal(Home, Shown(history));
        Assert.False(history.CanGoBack);
        Assert.Equal(2, history.Clear().Count);
        Assert.Null(history.Current);
        Assert.Null(history.Section);
    }

    private sealed class Page(Route route) : ScreenViewModel
    {
        public Route Route { get; } = route;

        public bool Disposed { get; private set; }

        protected override Task LoadAsync(CancellationToken cancel) => Task.CompletedTask;

        public override void Dispose()
        {
            Disposed = true;
            base.Dispose();
        }
    }
}
