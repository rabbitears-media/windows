using RabbitEars.Core.Browse;
using RabbitEars.Ui;

namespace RabbitEars.Xbox;

/// <summary>A person and the movies and shows crediting them.</summary>
public sealed partial class PersonPage : ScreenPage
{
    public PersonPage()
    {
        InitializeComponent();
    }

    public PersonViewModel ViewModel => (PersonViewModel)Screen!;
}
