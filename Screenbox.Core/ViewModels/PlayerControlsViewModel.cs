using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Screenbox.Core.Contexts;
using Screenbox.Core.Coordinators;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class PlayerControlsViewModel : ObservableObject
{
    private readonly PlayQueueCoordinator _queue;
    private readonly PlayerContext _playerContext;
    private readonly SettingsContext _settings;
    private readonly IWindowService _windowService;
    private readonly IFilesService _filesService;
    private readonly IFilePickerService _filePicker;
    private readonly ICastService _castService;
    private readonly CastContext _castContext;
    private readonly IDispatcherService _dispatcher;

    private bool _isUserSeeking;

    public PlayQueueCoordinator Queue => _queue;
    public PlayerContext PlayerContext => _playerContext;
    public CastContext CastContext => _castContext;

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private byte[]? _thumbnailBytes;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _hasActiveItem;
    [ObservableProperty] private bool _canSeek;
    [ObservableProperty] private TimeSpan _position;
    [ObservableProperty] private TimeSpan _duration;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private double _durationSeconds = 1;
    [ObservableProperty] private double _volume = 1.0;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private double _playbackRate = 1.0;
    [ObservableProperty] private double _audioDelayMs;
    [ObservableProperty] private double _subtitleDelayMs;
    [ObservableProperty] private AspectRatioMode _aspectRatioMode = AspectRatioMode.Auto;
    [ObservableProperty] private VideoTransform _videoTransform = VideoTransform.None;
    [ObservableProperty] private bool _isShuffleEnabled;
    [ObservableProperty] private MediaPlaybackAutoRepeatMode _repeatMode;
    [ObservableProperty] private bool _isFullScreen;
    [ObservableProperty] private bool _isCompactOverlay;
    [ObservableProperty] private bool _isPlayQueueOpen;

    public ObservableCollection<AudioTrack> AudioTracks { get; } = [];
    public ObservableCollection<SubtitleTrack> SubtitleTracks { get; } = [];
    public ObservableCollection<ChapterCue> Chapters { get; } = [];

    [ObservableProperty] private int _selectedAudioTrackIndex = -1;
    [ObservableProperty] private int _selectedSubtitleTrackIndex = -1;
    [ObservableProperty] private ChapterCue? _currentChapter;
    [ObservableProperty] private bool _hasChapters;
    [ObservableProperty] private string _currentChapterTitle = string.Empty;

    private IPlaybackItem? _boundPlaybackItem;
    private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _tracksChangedHandler;
    private EventHandler? _chaptersChangedHandler;

    public string TimeElapsedText => FilesHelpers.FormatDuration(Position);
    public string DurationText => FilesHelpers.FormatDuration(Duration);
    public string TimeSummaryText => $"{TimeElapsedText} / {DurationText}";

    partial void OnPositionChanged(TimeSpan value)
    {
        OnPropertyChanged(nameof(TimeElapsedText));
        OnPropertyChanged(nameof(TimeSummaryText));
        UpdateCurrentChapterFromPosition(value);
    }

    partial void OnDurationChanged(TimeSpan value)
    {
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(TimeSummaryText));
    }

    partial void OnCurrentChapterChanged(ChapterCue? value)
    {
        CurrentChapterTitle = value?.Title ?? (Chapters.Count > 0 ? Chapters[0].Title : string.Empty);
    }

    public PlayerControlsViewModel(
        PlayQueueCoordinator queue,
        PlayerContext playerContext,
        SettingsContext settings,
        IWindowService windowService,
        IFilesService filesService,
        IFilePickerService filePicker,
        ICastService castService,
        CastContext castContext,
        IDispatcherService dispatcher)
    {
        _queue = queue;
        _playerContext = playerContext;
        _settings = settings;
        _windowService = windowService;
        _filesService = filesService;
        _filePicker = filePicker;
        _castService = castService;
        _castContext = castContext;
        _dispatcher = dispatcher;

        _volume = settings.Volume;
        _isMuted = settings.IsMuted;
        _isShuffleEnabled = queue.IsShuffleEnabled;
        _repeatMode = queue.RepeatMode;

        _queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayQueueCoordinator.CurrentItem)) SyncCurrentItem();
            if (e.PropertyName == nameof(PlayQueueCoordinator.IsShuffleEnabled)) IsShuffleEnabled = _queue.IsShuffleEnabled;
            if (e.PropertyName == nameof(PlayQueueCoordinator.RepeatMode)) RepeatMode = _queue.RepeatMode;
        };

        _queue.PlayerInitialized += (_, player) => AttachPlayer(player);
        if (_playerContext.MediaPlayer is not null) AttachPlayer(_playerContext.MediaPlayer);

        _castService.RenderersChanged += (_, renderers) => _dispatcher.Post(() =>
        {
            _castContext.Renderers.Clear();
            foreach (var r in renderers) _castContext.Renderers.Add(r);
        });
    }

    private void AttachPlayer(IMediaPlayer player)
    {
        player.PositionChanged += (_, e) =>
        {
            if (_isUserSeeking) return;
            _dispatcher.Post(() =>
            {
                Position = e.NewValue;
                PositionSeconds = e.NewValue.TotalSeconds;
                OnPropertyChanged(nameof(TimeElapsedText));
                OnPropertyChanged(nameof(TimeSummaryText));
            });
        };
        player.NaturalDurationChanged += (_, e) => _dispatcher.Post(() =>
        {
            Duration = e.NewValue;
            DurationSeconds = Math.Max(1, e.NewValue.TotalSeconds);
            OnPropertyChanged(nameof(DurationText));
            OnPropertyChanged(nameof(TimeSummaryText));
        });
        player.CanSeekChanged += (_, _) => _dispatcher.Post(() => CanSeek = player.CanSeek);
        player.PlaybackStateChanged += (_, e) => _dispatcher.Post(() => IsPlaying = e.NewValue == MediaPlaybackState.Playing);
        player.VolumeChanged += (_, _) => _dispatcher.Post(() => Volume = player.Volume);
        player.IsMutedChanged += (_, _) => _dispatcher.Post(() => IsMuted = player.IsMuted);
        player.PlaybackRateChanged += (_, e) => _dispatcher.Post(() => PlaybackRate = e.NewValue);
        player.PlaybackItemChanged += (_, e) => _dispatcher.Post(() => BindTracks(e.NewValue));
        player.ChapterChanged += (_, e) => _dispatcher.Post(() =>
        {
            if (e.NewValue is not null)
                CurrentChapter = e.NewValue;
        });
    }

    private void BindTracks(IPlaybackItem? item)
    {
        if (_boundPlaybackItem is not null)
        {
            if (_tracksChangedHandler is not null)
            {
                _boundPlaybackItem.AudioTracks.CollectionChanged -= _tracksChangedHandler;
                _boundPlaybackItem.SubtitleTracks.CollectionChanged -= _tracksChangedHandler;
            }
            if (_chaptersChangedHandler is not null)
            {
                _boundPlaybackItem.ChaptersChanged -= _chaptersChangedHandler;
            }
        }

        _boundPlaybackItem = item;
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        Chapters.Clear();
        HasChapters = false;
        CurrentChapter = null;
        CurrentChapterTitle = string.Empty;

        if (item is null) return;

        void RefreshTracks()
        {
            if (!ReferenceEquals(_boundPlaybackItem, item)) return;
            _dispatcher.Post(() =>
            {
                if (!ReferenceEquals(_boundPlaybackItem, item)) return;
                AudioTracks.Clear();
                foreach (var t in item.AudioTracks) AudioTracks.Add(t);
                SelectedAudioTrackIndex = item.AudioTracks.SelectedIndex;

                SubtitleTracks.Clear();
                foreach (var t in item.SubtitleTracks) SubtitleTracks.Add(t);
                SelectedSubtitleTrackIndex = item.SubtitleTracks.SelectedIndex;
            });
        }

        void RefreshChapters()
        {
            if (!ReferenceEquals(_boundPlaybackItem, item)) return;
            var snapshot = item.Chapters;
            _dispatcher.Post(() =>
            {
                if (!ReferenceEquals(_boundPlaybackItem, item)) return;
                Chapters.Clear();
                foreach (var c in snapshot) Chapters.Add(c);
                HasChapters = Chapters.Count > 0;
                UpdateCurrentChapterFromPosition(Position);
                if (CurrentChapter is null && Chapters.Count > 0)
                    CurrentChapter = Chapters[0];
                else if (Chapters.Count == 0)
                    CurrentChapterTitle = string.Empty;
            });
        }

        _tracksChangedHandler = (_, _) => RefreshTracks();
        _chaptersChangedHandler = (_, _) => RefreshChapters();
        item.AudioTracks.CollectionChanged += _tracksChangedHandler;
        item.SubtitleTracks.CollectionChanged += _tracksChangedHandler;
        item.ChaptersChanged += _chaptersChangedHandler;
        RefreshTracks();
        RefreshChapters();
    }

    private void UpdateCurrentChapterFromPosition(TimeSpan position)
    {
        if (Chapters.Count == 0) return;
        ChapterCue? matched = null;
        foreach (var ch in Chapters)
        {
            if (position >= ch.StartTime)
                matched = ch;
            else
                break;
        }
        matched ??= Chapters[0];
        if (!Equals(CurrentChapter, matched))
            CurrentChapter = matched;
    }

    private MediaViewModel? _boundMedia;
    private void SyncCurrentItem()
    {
        if (_boundMedia is not null)
            _boundMedia.PropertyChanged -= OnBoundMediaPropertyChanged;

        _boundMedia = _queue.CurrentItem?.Media;
        HasActiveItem = _boundMedia is not null;

        if (_boundMedia is not null)
        {
            _boundMedia.PropertyChanged += OnBoundMediaPropertyChanged;
            CopyMediaProps(_boundMedia);
        }
        else
        {
            Title = string.Empty;
            Subtitle = string.Empty;
            FileName = string.Empty;
            ThumbnailBytes = null;
        }
    }

    private void OnBoundMediaPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_boundMedia is not null)
            _dispatcher.Post(() => CopyMediaProps(_boundMedia));
    }

    private void CopyMediaProps(MediaViewModel m)
    {
        Title = m.Title;
        Subtitle = m.IsAudio ? m.Caption : m.FileName;
        FileName = m.FileName;
        ThumbnailBytes = m.ThumbnailBytes;
        if (m.Duration > TimeSpan.Zero)
        {
            Duration = m.Duration;
            DurationSeconds = Math.Max(1, m.Duration.TotalSeconds);
            OnPropertyChanged(nameof(DurationText));
            OnPropertyChanged(nameof(TimeSummaryText));
        }
    }

    public void BeginSeek() => _isUserSeeking = true;

    public void EndSeek(double seconds)
    {
        _isUserSeeking = false;
        if (_playerContext.MediaPlayer is { } p)
        {
            var target = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, Duration.TotalSeconds)));
            p.Position = target;
            Position = target;
            PositionSeconds = target.TotalSeconds;
            OnPropertyChanged(nameof(TimeElapsedText));
            OnPropertyChanged(nameof(TimeSummaryText));
        }
    }

    partial void OnVolumeChanged(double value)
    {
        if (_playerContext.MediaPlayer is { } p && Math.Abs(p.Volume - value) > 0.005)
            p.Volume = value;
        _settings.Volume = value;
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (_playerContext.MediaPlayer is { } p && p.IsMuted != value)
            p.IsMuted = value;
        _settings.IsMuted = value;
    }

    partial void OnPlaybackRateChanged(double value)
    {
        if (_playerContext.MediaPlayer is { } p) p.PlaybackRate = value;
    }

    partial void OnAudioDelayMsChanged(double value)
    {
        if (_playerContext.MediaPlayer is { } p) p.AudioDelay = value;
    }

    partial void OnSubtitleDelayMsChanged(double value)
    {
        if (_playerContext.MediaPlayer is { } p) p.SubtitleDelay = value;
    }

    partial void OnAspectRatioModeChanged(AspectRatioMode value) => _playerContext.AspectRatioMode = value;
    partial void OnVideoTransformChanged(VideoTransform value) => _playerContext.VideoTransform = value;

    public void SelectAudioTrack(int trackId)
    {
        if (_playerContext.MediaPlayer is VlcMediaPlayer vlc) vlc.SelectAudioTrack(trackId);
    }

    public void SelectSubtitleTrack(int trackId)
    {
        if (_playerContext.MediaPlayer is VlcMediaPlayer vlc) vlc.SelectSubtitleTrack(trackId);
    }

    [RelayCommand] private void PlayPause() => _queue.TogglePlayPause();
    [RelayCommand] private void Next() => _queue.PlayNext();
    [RelayCommand] private void Previous() => _queue.PlayPrevious();
    [RelayCommand] private void ToggleMute() => IsMuted = !IsMuted;
    [RelayCommand] private void ToggleShuffle() => _queue.IsShuffleEnabled = !_queue.IsShuffleEnabled;
    [RelayCommand] private void CycleRepeat() => _queue.CycleRepeatMode();
    [RelayCommand] private void TogglePlayQueue() => IsPlayQueueOpen = !IsPlayQueueOpen;

    [RelayCommand]
    private void SeekRelative(double seconds)
    {
        if (_playerContext.MediaPlayer is not { } p) return;
        double target = Math.Clamp(p.Position.TotalSeconds + seconds, 0, Math.Max(0, Duration.TotalSeconds));
        p.Position = TimeSpan.FromSeconds(target);
    }

    [RelayCommand]
    private void AdjustVolume(double delta) => Volume = Math.Clamp(Volume + delta, 0.0, 1.5);

    [RelayCommand]
    private void SetSpeed(double rate) => PlaybackRate = Math.Clamp(rate, 0.25, 4.0);

    [RelayCommand]
    private void SetAspectRatio(AspectRatioMode mode) => AspectRatioMode = mode;

    [RelayCommand]
    private void SetVideoTransform(VideoTransform transform) => VideoTransform = transform;

    [RelayCommand]
    private void StepFrameForward() => _playerContext.MediaPlayer?.StepForwardOneFrame();

    [RelayCommand]
    private void ToggleFullScreen()
    {
        _windowService.ToggleFullScreen();
        IsFullScreen = _windowService.ViewMode == WindowViewMode.FullScreen;
        IsCompactOverlay = _windowService.ViewMode == WindowViewMode.Compact;
    }

    [RelayCommand]
    private void ToggleCompactOverlay()
    {
        _windowService.ToggleCompactOverlay();
        IsCompactOverlay = _windowService.ViewMode == WindowViewMode.Compact;
        IsFullScreen = _windowService.ViewMode == WindowViewMode.FullScreen;
    }

    [RelayCommand]
    private void ToggleExpandPlayer()
    {
        _playerContext.Visibility = _playerContext.Visibility == PlayerVisibilityState.Visible
            ? PlayerVisibilityState.Minimal
            : PlayerVisibilityState.Visible;
    }

    [RelayCommand]
    private void MinimizePlayer()
    {
        if (IsFullScreen) _windowService.ExitFullScreen();
        IsFullScreen = false;
        _playerContext.Visibility = PlayerVisibilityState.Minimal;
    }

    [RelayCommand]
    private void ResizeWindowPreset(string preset)
    {
        if (_playerContext.MediaPlayer is not { NaturalVideoWidth: > 0, NaturalVideoHeight: > 0 } p) return;
        double scale = preset switch
        {
            "1" => 0.5,
            "2" => 1.0,
            "3" => 1.5,
            "4" => 2.0,
            _ => 1.0
        };
        _windowService.ResizeVideoWindow((int)p.NaturalVideoWidth, (int)p.NaturalVideoHeight, scale);
    }

    [RelayCommand]
    private async Task SaveSnapshotAsync()
    {
        if (_playerContext.MediaPlayer is not { } p) return;
        string? saved = await _filesService.SaveSnapshotAsync(p, _settings.FrameCaptureFolder);
        if (!string.IsNullOrEmpty(saved))
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage("Snapshot saved", saved, NotificationLevel.Success));
        }
        else
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage("Snapshot failed", "Could not capture the current video frame.", NotificationLevel.Warning));
        }
    }

    [RelayCommand]
    private async Task AddSubtitleFileAsync()
    {
        string? path = await _filePicker.PickSubtitleFileAsync();
        if (!string.IsNullOrEmpty(path))
            _playerContext.MediaPlayer?.AddSubtitle(path, select: true);
    }

    [RelayCommand]
    private async Task OpenFilesAsync()
    {
        var files = await _filePicker.PickMediaFilesAsync(allowMultiple: true);
        if (files.Count > 0)
            await _queue.PlayFilesAsync(files, enqueueNeighbors: files.Count == 1);
    }

    [RelayCommand]
    private async Task OpenInFileManagerAsync()
    {
        if (_queue.CurrentItem?.Media is { IsFile: true } m)
            await _filesService.OpenFileLocationAsync(m.FilePath);
    }

    [RelayCommand]
    private void ShowProperties()
    {
        if (_queue.CurrentItem?.Media is { } m)
            WeakReferenceMessenger.Default.Send(new ShowPropertiesMessage(m.MediaInfo, m.Location));
    }

    [RelayCommand]
    private void StartCastDiscovery()
    {
        if (_playerContext.MediaPlayer is { } p)
        {
            _castContext.IsDiscovering = true;
            _castService.StartDiscovery(p);
        }
    }

    [RelayCommand]
    private void SelectRenderer(RendererInfo? renderer)
    {
        if (_playerContext.MediaPlayer is { } p && _castService.SetActiveRenderer(p, renderer))
            _castContext.ActiveRenderer = renderer;
    }

    [RelayCommand]
    private void SeekToChapter(ChapterCue? chapter)
    {
        if (chapter is not null)
        {
            _playerContext.MediaPlayer?.SeekToChapter(chapter);
            CurrentChapter = chapter;
            Position = chapter.StartTime;
            PositionSeconds = chapter.StartTime.TotalSeconds;
        }
    }

    [RelayCommand]
    private void NextChapter() => _playerContext.MediaPlayer?.NextChapter();

    [RelayCommand]
    private void PreviousChapter() => _playerContext.MediaPlayer?.PreviousChapter();
}
