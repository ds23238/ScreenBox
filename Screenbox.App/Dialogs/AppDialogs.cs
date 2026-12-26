using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using Screenbox.App.Localization;
using Screenbox.Core.Helpers;
using Screenbox.Core.Models;

namespace Screenbox.App.Dialogs;

public static class AppDialogs
{
    public static async Task<Uri?> ShowOpenUrlDialogAsync(Window owner)
    {
        var box = new TextBox
        {
            PlaceholderText = "https://example.com/stream.m3u8",
            MinWidth = 380
        };
        var panel = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = Localizer.Get("OpenUrlPlaceholder", "Enter a media URL or network stream address:"), Opacity = 0.85 },
                box
            }
        };

        var dialog = new FAContentDialog
        {
            Title = Localizer.Get("OpenUrl", "Open URL"),
            Content = panel,
            PrimaryButtonText = Localizer.Get("Open", "Open"),
            CloseButtonText = Localizer.Get("Cancel", "Cancel"),
            DefaultButton = FAContentDialogButton.Primary
        };

        var result = await dialog.ShowAsync(owner);
        if (result == FAContentDialogResult.Primary &&
            Uri.TryCreate(box.Text?.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return uri;
        }
        return null;
    }

    public static async Task<string?> ShowTextInputDialogAsync(Window owner, string title, string prompt, string initialValue = "", string? primaryButton = null)
    {
        var box = new TextBox
        {
            Text = initialValue,
            MinWidth = 340
        };
        var panel = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = prompt, Opacity = 0.85 },
                box
            }
        };

        var dialog = new FAContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = primaryButton ?? Localizer.Get("Create", "Save"),
            CloseButtonText = Localizer.Get("Cancel", "Cancel"),
            DefaultButton = FAContentDialogButton.Primary
        };

        var result = await dialog.ShowAsync(owner);
        return result == FAContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text)
            ? box.Text.Trim()
            : null;
    }

    public static async Task<bool> ShowConfirmDialogAsync(Window owner, string title, string message, string? confirmText = null)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 },
            PrimaryButtonText = confirmText ?? Localizer.Get("Delete", "Delete"),
            CloseButtonText = Localizer.Get("Cancel", "Cancel"),
            DefaultButton = FAContentDialogButton.Close
        };
        return await dialog.ShowAsync(owner) == FAContentDialogResult.Primary;
    }

    public static async Task ShowPropertiesDialogAsync(Window owner, MediaInfo? info, string location)
    {
        var grid = new StackPanel { Spacing = 8, MinWidth = 420 };

        void AddRow(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            grid.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("140,*"),
                Children =
                {
                    new TextBlock { Text = label, Opacity = 0.65, FontSize = 12.5 },
                    new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, [Grid.ColumnProperty] = 1 }
                }
            });
        }

        AddRow(Localizer.Get("PropertyTitle", "Title"), info?.Title);
        AddRow(Localizer.Get("PropertyFileLocation", "Location"), location);
        if (info is not null)
        {
            AddRow(Localizer.Get("PropertyFileType", "Format"), info.ContainerFormat);
            AddRow(Localizer.Get("PropertySize", "File size"), info.FileSize > 0 ? FilesHelpers.FormatFileSize(info.FileSize) : null);
            AddRow(Localizer.Get("PropertyLength", "Duration"), info.Duration > TimeSpan.Zero ? FilesHelpers.FormatDuration(info.Duration) : null);
            AddRow(Localizer.Get("PropertyContributingArtists", "Artist"), info.Music.Artist);
            AddRow(Localizer.Get("PropertyAlbum", "Album"), info.Music.Album);
            AddRow(Localizer.Get("PropertyGenre", "Genre"), info.Music.Genre);
            AddRow(Localizer.Get("PropertyYear", "Year"), info.Music.Year > 0 ? info.Music.Year.ToString() : null);
            AddRow(Localizer.Get("PropertyResolution", "Resolution"), info.Video.Width > 0 ? $"{info.Video.Width} × {info.Video.Height}" : null);
            AddRow("Frame rate", info.Video.FrameRate > 0 ? $"{info.Video.FrameRate:0.##} fps" : null);
            AddRow("Video codec", info.Video.VideoCodec);
            AddRow("Audio codec", info.Video.AudioCodec);
            uint br = info.Video.Bitrate > 0 ? info.Video.Bitrate : info.Music.Bitrate;
            AddRow(Localizer.Get("PropertyBitRate", "Bitrate"), br > 0 ? $"{br} kbps" : null);
        }

        var dialog = new FAContentDialog
        {
            Title = Localizer.Get("Properties", "Properties"),
            Content = new ScrollViewer { Content = grid, MaxHeight = 460 },
            CloseButtonText = Localizer.Get("Close", "Close")
        };
        await dialog.ShowAsync(owner);
    }

    public static async Task<(string? Username, string? Password, bool Store)> ShowLoginDialogAsync(
        Window owner, string title, string text, string defaultUsername)
    {
        var userBox = new TextBox { Text = defaultUsername, PlaceholderText = "Username", MinWidth = 340 };
        var passBox = new TextBox { PasswordChar = '●', PlaceholderText = "Password", MinWidth = 340 };
        var rememberBox = new CheckBox { Content = "Remember credentials" };

        var panel = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 },
                userBox,
                passBox,
                rememberBox
            }
        };

        var dialog = new FAContentDialog
        {
            Title = title,
            Content = panel,
            PrimaryButtonText = "Sign in",
            CloseButtonText = Localizer.Get("Cancel", "Cancel"),
            DefaultButton = FAContentDialogButton.Primary
        };

        var result = await dialog.ShowAsync(owner);
        return result == FAContentDialogResult.Primary
            ? (userBox.Text, passBox.Text, rememberBox.IsChecked == true)
            : (null, null, false);
    }
}
