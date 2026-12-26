using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Screenbox.Core.ViewModels;
using Screenbox.UI.Helpers;

namespace Screenbox.App.Controls;

public partial class MiniPlayerControl : UserControl
{
    private PlayerControlsViewModel? _vm;
    private byte[]? _lastThumbBytes;
    private bool _lastDarkTheme;
    private int _artVersion;

    public MiniPlayerControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        ActualThemeVariantChanged += (_, _) => UpdateArtwork(force: true);

        MiniSeekSlider.AddHandler(PointerPressedEvent, (_, _) => _vm?.BeginSeek(), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        MiniSeekSlider.AddHandler(PointerReleasedEvent, (_, _) => _vm?.EndSeek(MiniSeekSlider.Value), Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as PlayerControlsViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            UpdateArtwork(force: true);
            UpdateVolumeIcon();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerControlsViewModel.ThumbnailBytes))
            UpdateArtwork(force: false);
        else if (e.PropertyName == nameof(PlayerControlsViewModel.IsMuted))
            UpdateVolumeIcon();
    }

    private void UpdateArtwork(bool force)
    {
        byte[]? bytes = _vm?.ThumbnailBytes;
        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        if (!force && ReferenceEquals(_lastThumbBytes, bytes) && _lastDarkTheme == isDark)
            return;

        _lastThumbBytes = bytes;
        _lastDarkTheme = isDark;
        int version = ++_artVersion;

        if (bytes is not { Length: > 0 })
        {
            MiniCoverImage.Source = null;
            MiniCoverImage.IsVisible = false;
            MiniPlaceholderGlyph.IsVisible = true;
            BlurOverlay.Background = null;
            return;
        }

        if (Screenbox.UI.Helpers.BitmapCache.TryGetCachedThumbnail(bytes, 240, out var cachedCover) &&
            BlurredCoverHelper.TryGetCachedBlurredBackground(bytes, isDark, fullWindow: false, out var cachedBlur))
        {
            MiniCoverImage.Source = cachedCover;
            MiniCoverImage.IsVisible = cachedCover is not null;
            MiniPlaceholderGlyph.IsVisible = cachedCover is null;
            BlurOverlay.Background = cachedBlur is not null
                ? new ImageBrush(cachedBlur) { Stretch = Stretch.UniformToFill }
                : null;
            return;
        }

        _ = Task.Run(() => (
            Cover: Screenbox.UI.Helpers.BitmapCache.GetOrDecodeThumbnail(bytes, 240),
            Blur: BlurredCoverHelper.CreateBlurredBackground(bytes, isDark, fullWindow: false)
        )).ContinueWith(task =>
        {
            var (cover, blur) = task.Result;
            Dispatcher.UIThread.Post(() =>
            {
                if (_artVersion != version || !ReferenceEquals(_vm?.ThumbnailBytes, bytes))
                    return;

                MiniCoverImage.Source = cover;
                MiniCoverImage.IsVisible = cover is not null;
                MiniPlaceholderGlyph.IsVisible = cover is null;
                BlurOverlay.Background = blur is not null
                    ? new ImageBrush(blur) { Stretch = Stretch.UniformToFill }
                    : null;
            });
        }, TaskScheduler.Default);
    }

    private void UpdateVolumeIcon()
    {
        string key = _vm?.IsMuted == true ? "IconMute" : "IconVolume";
        if (Application.Current?.TryFindResource(key, out object? geo) == true && geo is StreamGeometry g)
            VolumeIcon.Data = g;
    }
}
