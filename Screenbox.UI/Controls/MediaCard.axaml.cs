using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using System.IO;

namespace Screenbox.UI.Controls;

public partial class MediaCard : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<MediaCard, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<string> SubtitleProperty =
        AvaloniaProperty.Register<MediaCard, string>(nameof(Subtitle), string.Empty);

    public static readonly StyledProperty<string> PlaceholderIconProperty =
        AvaloniaProperty.Register<MediaCard, string>(nameof(PlaceholderIcon), "\uE8B2");

    public static readonly StyledProperty<byte[]?> ThumbnailBytesProperty =
        AvaloniaProperty.Register<MediaCard, byte[]?>(nameof(ThumbnailBytes));

    public static readonly StyledProperty<bool> IsMediaActiveProperty =
        AvaloniaProperty.Register<MediaCard, bool>(nameof(IsMediaActive));

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<MediaCard, bool>(nameof(IsPlaying));

    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public string PlaceholderIcon { get => GetValue(PlaceholderIconProperty); set => SetValue(PlaceholderIconProperty, value); }
    public byte[]? ThumbnailBytes { get => GetValue(ThumbnailBytesProperty); set => SetValue(ThumbnailBytesProperty, value); }
    public bool IsMediaActive { get => GetValue(IsMediaActiveProperty); set => SetValue(IsMediaActiveProperty, value); }
    public bool IsPlaying { get => GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }

    public MediaCard()
    {
        InitializeComponent();
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        Refresh();
    }

    private void Refresh()
    {
        if (TitleText is null) return;
        TitleText.Text = Title;
        SubtitleText.Text = Subtitle;
        SubtitleText.IsVisible = !string.IsNullOrWhiteSpace(Subtitle);
        PlaceholderGlyph.Text = PlaceholderIcon;

        if (ThumbnailBytes is { Length: > 0 } bytes)
        {
            try
            {
                using MemoryStream ms = new(bytes);
                CoverImage.Source = new Bitmap(ms);
                CoverImage.IsVisible = true;
                PlaceholderGlyph.IsVisible = false;
            }
            catch
            {
                CoverImage.IsVisible = false;
                PlaceholderGlyph.IsVisible = true;
            }
        }
        else
        {
            CoverImage.Source = null;
            CoverImage.IsVisible = false;
            PlaceholderGlyph.IsVisible = true;
        }

        ActiveBadge.IsVisible = IsMediaActive;
        ActiveBadgeGlyph.Text = IsPlaying ? "\uE769" : "\uE768";
    }
}
