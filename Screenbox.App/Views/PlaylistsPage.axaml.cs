using Avalonia.Controls;
using Avalonia.Interactivity;
using Screenbox.App.Dialogs;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class PlaylistsPage : UserControl
{
    public PlaylistsPage() => InitializeComponent();
    private LibraryPagesViewModel? Vm => DataContext as LibraryPagesViewModel;

    private async void OnNewPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner && Vm is { } vm)
        {
            string? name = await AppDialogs.ShowTextInputDialogAsync(owner, "New playlist", "Enter a name for the playlist:", "", "Create");
            if (!string.IsNullOrWhiteSpace(name))
                await vm.CreatePlaylistCommand.ExecuteAsync(name);
        }
    }

    private async void OnPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: PlaylistViewModel pl } && Vm is { } vm)
        {
            await vm.LoadPlaylistAsync(pl);
            vm.PlayPlaylistCommand.Execute(null);
        }
    }

    private async void OnPlayPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: PlaylistViewModel pl } && Vm is { } vm)
        {
            await vm.LoadPlaylistAsync(pl);
            vm.PlayPlaylistCommand.Execute(null);
        }
    }

    private async void OnRenamePlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: PlaylistViewModel pl } && TopLevel.GetTopLevel(this) is Window owner && Vm is { } vm)
        {
            string? newName = await AppDialogs.ShowTextInputDialogAsync(owner, "Rename playlist", "Enter a new name:", pl.DisplayName, "Rename");
            if (!string.IsNullOrWhiteSpace(newName))
            {
                await vm.PlaylistService.RenamePlaylistAsync(pl.Id, newName);
                await vm.Library.RefreshPlaylistsAsync();
            }
        }
    }

    private async void OnExportPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: PlaylistViewModel pl } && Vm is { } vm)
        {
            await vm.LoadPlaylistAsync(pl);
            await vm.ExportSelectedPlaylistCommand.ExecuteAsync(null);
        }
    }

    private async void OnDeletePlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: PlaylistViewModel pl } && TopLevel.GetTopLevel(this) is Window owner && Vm is { } vm)
        {
            if (await AppDialogs.ShowConfirmDialogAsync(owner, "Delete playlist", $"Delete \"{pl.DisplayName}\"?"))
            {
                vm.SelectedPlaylist = pl;
                await vm.DeleteSelectedPlaylistCommand.ExecuteAsync(null);
            }
        }
    }
}
