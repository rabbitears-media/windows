#if UWP
using Windows.UI.Xaml;
#else
using Microsoft.UI.Xaml;
#endif

namespace RabbitEars.Ui;

public sealed partial class Cards : ResourceDictionary
{
    public Cards() => InitializeComponent();
}
