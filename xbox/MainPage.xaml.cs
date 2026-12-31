using RabbitEars.Core.Session;
using Windows.UI.Xaml.Controls;

namespace RabbitEars.Xbox;

public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();
    }

    public AppSession Session => App.Session;
}
