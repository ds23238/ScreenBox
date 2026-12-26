using Avalonia.Controls;
using Avalonia.Interactivity;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class SearchResultPage : UserControl
{
    public SearchResultPage() => InitializeComponent();
    private LibraryPagesViewModel? Vm => DataContext as LibraryPagesViewModel;

    private void OnMediaClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: MediaViewModel media })
            Vm?.PlayMediaCommand.Execute(media);
    }
}
