using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class PlayQueuePage : UserControl
{
    public PlayQueuePage() => InitializeComponent();
    private PlayerControlsViewModel? Vm => DataContext as PlayerControlsViewModel;

    private void OnQueueDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedIndex: >= 0 } lb)
            Vm?.Queue.PlayAtIndex(lb.SelectedIndex);
    }

    private void OnClearQueueClick(object? sender, RoutedEventArgs e) => Vm?.Queue.ClearQueue();

    private void OnRemoveItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: QueueItemViewModel item } && Vm is { } vm)
        {
            int idx = vm.Queue.Items.IndexOf(item);
            if (idx >= 0) vm.Queue.RemoveAt(idx);
        }
    }
}
