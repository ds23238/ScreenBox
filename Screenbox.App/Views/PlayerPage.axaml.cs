using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using Screenbox.Core.Enums;
using Screenbox.Core.Playback;
using Screenbox.Core.ViewModels;
using Screenbox.UI.Helpers;

namespace Screenbox.App.Views;

public partial class PlayerPage : UserControl
{
    private PlayerControlsViewModel? _vm;
    private readonly DispatcherTimer _hideTimer;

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
        PointerMoved += (_, _) => ShowOverlaysTemporarily();
        DoubleTapped += (_, e) =>
        {
            if (e.Source == VideoSurface || e.Source == AudioOnlyPanel)
                _vm?.ToggleFullScreenCommand.Execute(null);
        };

        PlayerSeekSlider.AddHandler(PointerPressedEvent, (_, _) => _vm?.BeginSeek(), RoutingStrategies.Tunnel);
        PlayerSeekSlider.AddHandler(PointerReleasedEvent, (_, _) => _vm?.EndSeek(PlayerSeekSlider.Value), RoutingStrategies.Tunnel);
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
            UpdateArtwork();
            UpdateVolumeIcon();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerControlsViewModel.ThumbnailBytes))
            UpdateArtwork();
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
        AudioOnlyPanel.IsVisible = audioOnly;
        VideoSurface.IsVisible = !audioOnly;
        if (audioOnly) SetOverlaysVisible(true);
    }

    private void UpdateArtwork()
    {
        if (_vm?.ThumbnailBytes is { Length: > 0 } bytes)
        {
            try
            {
                using MemoryStream ms = new(bytes);
                AudioCoverImage.Source = new Bitmap(ms);
                AudioCoverImage.IsVisible = true;
            }
            catch
            {
                AudioCoverImage.IsVisible = false;
            }
            AudioBlurBackdrop.Source = BlurredCoverHelper.CreateBlurredBackground(bytes, darkTheme: true);
        }
        else
        {
            AudioCoverImage.Source = null;
            AudioCoverImage.IsVisible = false;
            AudioBlurBackdrop.Source = null;
        }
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

    private void OnQueueItemDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox lb && lb.SelectedIndex >= 0)
            _vm?.Queue.PlayAtIndex(lb.SelectedIndex);
    }
}
