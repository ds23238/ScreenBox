using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class MusicPage : UserControl
{
    public MusicPage() => InitializeComponent();
    private LibraryPagesViewModel? Vm => DataContext as LibraryPagesViewModel;

    private void OnSongDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: MediaViewModel song })
            Vm?.PlayMediaCommand.Execute(song);
    }

    private void OnAlbumClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: AlbumViewModel album })
            Vm?.PlayAlbumCommand.Execute(album);
    }

    private void OnArtistClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: ArtistViewModel artist } && artist.Songs.Count > 0)
            Vm?.Queue.ReplaceQueue([.. artist.Songs], 0, false);
    }
}
