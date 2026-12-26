using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.App.Dialogs;
using Screenbox.Core.Messages;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class HomePage : UserControl
{
    public HomePage()
    {
        InitializeComponent();
    }

    private HomeViewModel? Vm => DataContext as HomeViewModel;

    private async void OnOpenUrlClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            Uri? uri = await AppDialogs.ShowOpenUrlDialogAsync(owner);
            if (uri is not null)
                WeakReferenceMessenger.Default.Send(new OpenUrlMessage(uri));
        }
    }

    private void OnRecentCardClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: RecentMediaItemViewModel item })
            Vm?.PlayRecentCommand.Execute(item);
    }

    private void OnRecentPlayClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: RecentMediaItemViewModel item })
            Vm?.PlayRecentCommand.Execute(item);
    }

    private void OnRecentPlayNextClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: RecentMediaItemViewModel item })
            Vm?.PlayNextCommand.Execute(item.Media);
    }

    private void OnRecentAddQueueClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: RecentMediaItemViewModel item })
            Vm?.AddToQueueCommand.Execute(item.Media);
    }

    private void OnRecentOpenLocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: RecentMediaItemViewModel item })
            Vm?.OpenInFileManagerCommand.Execute(item.Media);
    }

    private void OnRecentRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: RecentMediaItemViewModel item })
            Vm?.RemoveRecentCommand.Execute(item);
    }
}
