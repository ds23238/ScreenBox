using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Screenbox.Core.Models;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class VideosPage : UserControl
{
    public VideosPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (Vm is { } vm && string.IsNullOrEmpty(vm.CurrentFolderPath))
            {
                string? first = vm.Library.VideoFolders.FirstOrDefault() ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(first)) _ = vm.LoadFolderAsync(first);
            }
        };
    }

    private LibraryPagesViewModel? Vm => DataContext as LibraryPagesViewModel;

    private void OnVideoClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: MediaViewModel video })
            Vm?.PlayMediaCommand.Execute(video);
    }

    private void OnFolderItemDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: StorageItemInfo item })
            Vm?.OpenFolderItemCommand.Execute(item);
    }
}
