using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>Search: a text box the on-screen keyboard fills, and a section of cards for each kind of result.</summary>
public sealed partial class SearchPage : ScreenPage
{
    public SearchPage()
    {
        InitializeComponent();
    }

    public SearchViewModel ViewModel => (SearchViewModel)Screen!;
}
