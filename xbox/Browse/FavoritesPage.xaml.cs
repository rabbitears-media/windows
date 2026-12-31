using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>The profile's favorites, a section for each kind.</summary>
public sealed partial class FavoritesPage : ScreenPage
{
    public FavoritesPage()
    {
        InitializeComponent();
    }

    public FavoritesViewModel ViewModel => (FavoritesViewModel)Screen!;
}
