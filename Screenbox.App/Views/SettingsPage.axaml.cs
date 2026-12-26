using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Screenbox.Core.Enums;
using Screenbox.Core.ViewModels;

namespace Screenbox.App.Views;

public partial class SettingsPage : UserControl
{
    private bool _syncing;

    public SettingsPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SyncThemeCombo();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void SyncThemeCombo()
    {
        if (Vm is null) return;
        _syncing = true;
        ThemeCombo.SelectedIndex = Vm.Theme switch
        {
            ThemeOption.System => 0,
            ThemeOption.Light => 1,
            _ => 2
        };
        _syncing = false;
    }

    private void OnThemeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || Vm is null) return;
        if (ThemeCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            Enum.TryParse<ThemeOption>(tag, out var theme))
        {
            Vm.Theme = theme;
        }
    }

    private void OnRemoveMusicFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string folder })
            Vm?.RemoveMusicFolderCommand.Execute(folder);
    }

    private void OnRemoveVideoFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string folder })
            Vm?.RemoveVideoFolderCommand.Execute(folder);
    }
}
