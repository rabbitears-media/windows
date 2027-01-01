using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Browse;

namespace RabbitEars.Desktop;

/// <summary>A page whose lists select their tiles and rows: Select in a tile's menu starts it.</summary>
internal interface ISelectsTiles
{
    LibrarySelection Selection { get; }

    IEnumerable<ListViewBase> Lists { get; }
}
