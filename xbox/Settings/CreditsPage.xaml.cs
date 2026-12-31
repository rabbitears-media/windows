using System.ComponentModel;
using RabbitEars.Core.Settings;
using RabbitEars.Ui;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace RabbitEars.Xbox;

/// <summary>The services the server uses, each with its notice and host, and the open-source packages the app ships, each opening its license in place of the list.</summary>
public sealed partial class CreditsPage : ScreenPage
{
    // The package last opened, which takes focus again on return from its license.
    private OpenSourcePackage? last;

    public CreditsPage()
    {
        InitializeComponent();
    }

    public CreditsViewModel ViewModel => (CreditsViewModel)Screen!;

    public string PageTitle => CreditsViewModel.Title;

    public string SourcesCaption => CreditsViewModel.SourcesCaption;

    public string PackagesCaption => CreditsViewModel.PackagesCaption;

    // The list shows once loaded, and while no license is open.
    public Visibility ListVisibility(bool loading, OpenSourcePackage? opened) => Show.If(!loading && opened is null);

    private void OnLoaded(object sender, RoutedEventArgs e) => ViewModel.PropertyChanged += OnChanged;

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.PropertyChanged -= OnChanged;

    private void OnPackage(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not OpenSourcePackage package) return;
        last = package;
        ViewModel.OpenCommand.Execute(package);
    }

    // B closes an open license instead of leaving the page.
    private void OnLicenseKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.GamepadB or VirtualKey.Escape)) return;
        e.Handled = true;
        ViewModel.CloseCommand.Execute(null);
    }

    // A license takes focus so the stick scrolls it; the list takes it back at the package it opened.
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CreditsViewModel.Opened)) return;
        Control target = ViewModel.Opened is not null
            ? LicenseScroll
            : last is not null && PackageList.ContainerFromItem(last) is Control row ? row : PackageList;
        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => target.Focus(FocusState.Programmatic));
    }
}
