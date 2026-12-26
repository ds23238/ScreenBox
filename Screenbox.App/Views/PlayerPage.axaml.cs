using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Screenbox.Core.Enums;
using Screenbox.Core.ViewModels;
using Screenbox.UI.Helpers;

namespace Screenbox.App.Views;

public partial class PlayerPage : UserControl
{
    private PlayerControlsViewModel? _vm;
    private readonly DispatcherTimer _hideTimer;
    private byte[]? _lastThumbBytes;
    private bool _lastDarkTheme;
    private int _artVersion;

    public long RenderedVideoFrames => VideoSurface.RenderedFrameCount;

    public PlayerPage()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _hideTimer.Tick += (_, _) =>
        {
            if (_vm?.IsPlaying == true && !_vm.PlayerContext.IsAudioOnly && !_vm.IsPlayQueueOpen)
            {
                SetOverlaysVisible(false);
            }
            _hideTimer.Stop();
        };

        DataContextChanged += OnDataContextChanged;
        ActualThemeVariantChanged += (_, _) => UpdateArtwork(force: true);
        PointerMoved += (_, _) => ShowOverlaysTemporarily();
        DoubleTapped += (_, e) =>
        {
            if (e.Source == VideoSurface || e.Source == RootGrid || e.Source == AudioBackdropLayer)
                _vm?.ToggleFullScreenCommand.Execute(null);
        };

        PlayerSeekBar.SeekStarted += (_, _) => _vm?.BeginSeek();
        PlayerSeekBar.SeekCompleted += (_, seconds) => _vm?.EndSeek(seconds);

        Classes.Add("audio-mode");
    }

    public void ForceShowOverlays()
    {
        _hideTimer.Stop();
        SetOverlaysVisible(true);
    }

    private void SetOverlaysVisible(bool visible)
    {
        TopOverlay.IsVisible = visible;
        BottomOverlay.IsVisible = visible;
    }

    private void ShowOverlaysTemporarily()
    {
        SetOverlaysVisible(true);
        _hideTimer.Stop();
        if (_vm?.IsPlaying == true && !_vm.PlayerContext.IsAudioOnly)
            _hideTimer.Start();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PlayerContext.PropertyChanged -= OnPlayerContextChanged;
        }

        _vm = DataContext as PlayerControlsViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.PlayerContext.PropertyChanged += OnPlayerContextChanged;
            AttachNativePlayer();
            UpdateAudioOnlyState();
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

    private void OnPlayerContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Core.Contexts.PlayerContext.MediaPlayer))
            AttachNativePlayer();
        else if (e.PropertyName == nameof(Core.Contexts.PlayerContext.IsAudioOnly))
            UpdateAudioOnlyState();
    }

    private void AttachNativePlayer()
    {
        VideoSurface.MediaPlayer = _vm?.PlayerContext.MediaPlayer?.NativePlayer as MediaPlayer;
    }

    private void UpdateAudioOnlyState()
    {
        bool audioOnly = _vm?.PlayerContext.IsAudioOnly ?? true;
        Classes.Set("audio-mode", audioOnly);
        Classes.Set("video-mode", !audioOnly);

        AudioBackdropLayer.IsVisible = audioOnly;
        AlbumArtPanel.IsVisible = audioOnly;
        VideoSurface.IsVisible = !audioOnly;
        PlayerSeekBar.UseLightForeground = !audioOnly;

        if (audioOnly)
        {
            SetOverlaysVisible(true);
            UpdateArtwork(force: false);
        }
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
            AudioCoverImage.Source = null;
            AudioCoverImage.IsVisible = false;
            AlbumArtGlyph.IsVisible = true;
            AudioBackdropLayer.Background = null;
            return;
        }

        if (Screenbox.UI.Helpers.BitmapCache.TryGetCachedThumbnail(bytes, 512, out var cachedCover) &&
            BlurredCoverHelper.TryGetCachedBlurredBackground(bytes, isDark, fullWindow: true, out var cachedBlur))
        {
            AudioCoverImage.Source = cachedCover;
            AudioCoverImage.IsVisible = cachedCover is not null;
            AlbumArtGlyph.IsVisible = cachedCover is null;
            AudioBackdropLayer.Background = cachedBlur is not null
                ? new ImageBrush(cachedBlur) { Stretch = Stretch.UniformToFill }
                : null;
            return;
        }

        _ = Task.Run(() => (
            Cover: Screenbox.UI.Helpers.BitmapCache.GetOrDecodeThumbnail(bytes, 512),
            Blur: BlurredCoverHelper.CreateBlurredBackground(bytes, isDark, fullWindow: true)
        )).ContinueWith(task =>
        {
            var (cover, blur) = task.Result;
            Dispatcher.UIThread.Post(() =>
            {
                if (_artVersion != version || !ReferenceEquals(_vm?.ThumbnailBytes, bytes))
                    return;

                AudioCoverImage.Source = cover;
                AudioCoverImage.IsVisible = cover is not null;
                AlbumArtGlyph.IsVisible = cover is null;
                AudioBackdropLayer.Background = blur is not null
                    ? new ImageBrush(blur) { Stretch = Stretch.UniformToFill }
                    : null;
            });
        }, TaskScheduler.Default);
    }

    private void UpdateVolumeIcon()
    {
        string key = _vm?.IsMuted == true ? "IconMute" : "IconVolume";
        if (Application.Current?.TryFindResource(key, out object? geo) == true && geo is StreamGeometry g)
            OverlayVolumeIcon.Data = g;
    }

    private void OnAudioTrackSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (AudioTrackList.SelectedItem is Screenbox.Core.Playback.AudioTrack track)
            _vm?.SelectAudioTrack(track.Id);
    }

    private void OnSubtitleTrackSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (SubtitleTrackList.SelectedItem is Screenbox.Core.Playback.SubtitleTrack track)
            _vm?.SelectSubtitleTrack(track.Id);
    }

    private void OnDisableSubtitlesClick(object? sender, RoutedEventArgs e)
    {
        _vm?.SelectSubtitleTrack(-1);
        SubtitleTrackList.SelectedIndex = -1;
    }

    private void OnChapterSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (ChapterListBox.SelectedItem is Screenbox.Core.Models.ChapterCue chapter)
        {
            _vm?.SeekToChapterCommand.Execute(chapter);
            ChapterListBox.SelectedIndex = -1;
            ChapterButton.Flyout?.Hide();
        }
    }

    private void OnSpeedClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s &&
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double rate))
            _vm?.SetSpeedCommand.Execute(rate);
    }

    private void OnAspectClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s && Enum.TryParse<AspectRatioMode>(s, out var mode))
            _vm?.SetAspectRatioCommand.Execute(mode);
    }

    private void OnTransformClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s && Enum.TryParse<VideoTransform>(s, out var transform))
            _vm?.SetVideoTransformCommand.Execute(transform);
    }

    private void OnClearQueueClick(object? sender, RoutedEventArgs e) =>
        _vm?.Queue.ClearQueue();

    private void OnQueueItemDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox lb && lb.SelectedIndex >= 0)
            _vm?.Queue.PlayAtIndex(lb.SelectedIndex);
    }
}
