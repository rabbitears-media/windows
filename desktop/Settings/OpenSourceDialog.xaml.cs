using Microsoft.UI.Xaml.Controls;
using RabbitEars.Core.Settings;

namespace RabbitEars.Desktop;

/// <summary>An open-source package's license, verbatim, with its version and project page.</summary>
public sealed partial class OpenSourceDialog : ContentDialog
{
    public OpenSourceDialog(OpenSourcePackage package)
    {
        Package = package;
        InitializeComponent();
    }

    public OpenSourcePackage Package { get; }
}
