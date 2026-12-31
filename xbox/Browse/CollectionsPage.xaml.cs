using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>The movie collections the profile may see.</summary>
public sealed partial class CollectionsPage : ScreenPage
{
    public CollectionsPage()
    {
        InitializeComponent();
    }

    public CollectionsViewModel ViewModel => (CollectionsViewModel)Screen!;
}
