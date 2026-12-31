using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>An occasion in season and the titles in it.</summary>
public sealed partial class OccasionPage : ScreenPage
{
    public OccasionPage()
    {
        InitializeComponent();
    }

    public OccasionViewModel ViewModel => (OccasionViewModel)Screen!;
}
