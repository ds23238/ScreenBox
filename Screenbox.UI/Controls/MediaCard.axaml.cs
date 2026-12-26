using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Screenbox.UI.Helpers;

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

    private byte[]? _lastThumbBytes;
    private int _thumbVersion;

    public MediaCard()
    {
        InitializeComponent();
        RefreshTextAndBadges();
        UpdateThumbnail();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ThumbnailBytesProperty)
        {
            UpdateThumbnail();
        }
        else if (change.Property == TitleProperty ||
                 change.Property == SubtitleProperty ||
                 change.Property == PlaceholderIconProperty ||
                 change.Property == IsMediaActiveProperty ||
                 change.Property == IsPlayingProperty)
        {
            RefreshTextAndBadges();
        }
    }

    private void RefreshTextAndBadges()
    {
        if (TitleText is null) return;
        TitleText.Text = Title;
        SubtitleText.Text = Subtitle;
        SubtitleText.IsVisible = !string.IsNullOrWhiteSpace(Subtitle);
        PlaceholderGlyph.Text = PlaceholderIcon;
        ActiveBadge.IsVisible = IsMediaActive;
        ActiveBadgeGlyph.Text = IsPlaying ? "\uE769" : "\uE768";
    }

    private void UpdateThumbnail()
    {
        if (CoverImage is null) return;

        byte[]? bytes = ThumbnailBytes;
        if (ReferenceEquals(_lastThumbBytes, bytes) && (bytes is null || CoverImage.Source is not null))
            return;

        _lastThumbBytes = bytes;
        int version = ++_thumbVersion;

        if (bytes is not { Length: > 0 })
        {
            CoverImage.Source = null;
            CoverImage.IsVisible = false;
            PlaceholderGlyph.IsVisible = true;
            return;
        }

        if (BitmapCache.TryGetCachedThumbnail(bytes, 240, out var cached) && cached is not null)
        {
            CoverImage.Source = cached;
            CoverImage.IsVisible = true;
            PlaceholderGlyph.IsVisible = false;
            return;
        }

        CoverImage.Source = null;
        CoverImage.IsVisible = false;
        PlaceholderGlyph.IsVisible = true;

        _ = Task.Run(() => BitmapCache.GetOrDecodeThumbnail(bytes, 240)).ContinueWith(task =>
        {
            var bmp = task.Result;
            Dispatcher.UIThread.Post(() =>
            {
                if (_thumbVersion != version || !ReferenceEquals(ThumbnailBytes, bytes))
                    return;

                if (bmp is not null)
                {
                    CoverImage.Source = bmp;
                    CoverImage.IsVisible = true;
                    PlaceholderGlyph.IsVisible = false;
                }
            });
        }, TaskScheduler.Default);
    }
}
