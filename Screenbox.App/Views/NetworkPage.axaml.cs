using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.App.Dialogs;
using Screenbox.Core.Enums;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class NetworkPage : UserControl
{
    public NetworkPage() => InitializeComponent();
    private LibraryPagesViewModel? Vm => DataContext as LibraryPagesViewModel;

    private async void OnOpenUrlClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            Uri? uri = await AppDialogs.ShowOpenUrlDialogAsync(owner);
            if (uri is not null)
                WeakReferenceMessenger.Default.Send(new OpenUrlMessage(uri));
        }
    }

    private void OnRefreshDrivesClick(object? sender, RoutedEventArgs e) => Vm?.RefreshDrives();

    private void OnDriveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: StorageItemInfo drive } && Vm is { } vm)
        {
            vm.LoadFolder(drive.Path);
            WeakReferenceMessenger.Default.Send(new NavigateToPageMessage(NavigationPageKey.Videos));
        }
    }
}
