using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Shell;

namespace RabbitEars.Desktop;

/// <summary>Picks the sidebar template of a section, a heading or a playlist or station.</summary>
public sealed partial class SidebarTemplates : DataTemplateSelector
{
    public DataTemplate? Section { get; set; }

    public DataTemplate? Header { get; set; }

    public DataTemplate? List { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        ShellSection => Section,
        SidebarHeader => Header,
        SidebarList => List,
        _ => null,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
