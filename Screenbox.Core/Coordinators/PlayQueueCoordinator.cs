using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Contexts;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Messages;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;
using Screenbox.Core.Services;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core.Coordinators;

/// <summary>
/// Central stateful coordinator managing the play queue, LibVLC lifecycle, shuffle/repeat,
/// progress saving/restoration, external subtitle auto-loading, recent history,
/// MPRIS2 integration, and screensaver inhibition.
/// </summary>
public sealed partial class PlayQueueCoordinator : ObservableObject, IDisposable
{
    private readonly IPlayerService _playerService;
    private readonly IFilesService _filesService;
    private readonly ISubtitleService _subtitleService;
    private readonly ISourceMetadataService _sourceMetadata;
    private readonly IPlaybackMetadataService _playbackMetadata;
    private readonly IMediaThumbnailService _thumbnailService;
    private readonly IPlaybackProgressTracker _progressTracker;
    private readonly IDatabaseService _database;
    private readonly IDispatcherService _dispatcher;
    private readonly ISystemMediaTransportControlsService _smtc;
    private readonly IDisplayRequestService _displayRequest;
    private readonly MediaViewModelFactory _vmFactory;
    private readonly PlayerContext _playerContext;
    private readonly SettingsContext _settings;
    private readonly ILogger<PlayQueueCoordinator> _logger;

    private IMediaPlayer? _player;
    private IPlaybackItem? _activePlaybackItem;
    private CancellationTokenSource? _postLoadCts;
    private readonly Random _random = new();
    private bool _displayActive;
    private DateTime _lastProgressSave = DateTime.MinValue;
    private bool _disposed;

    public ObservableCollection<QueueItemViewModel> Items { get; } = [];

    [ObservableProperty] private QueueItemViewModel? _currentItem;
    [ObservableProperty] private int _currentIndex = -1;
    [ObservableProperty] private bool _isShuffleEnabled;
    [ObservableProperty] private MediaPlaybackAutoRepeatMode _repeatMode;

    public event EventHandler<IMediaPlayer>? PlayerInitialized;

    public PlayQueueCoordinator(
        IPlayerService playerService,
        IFilesService filesService,
        ISubtitleService subtitleService,
        ISourceMetadataService sourceMetadata,
        IPlaybackMetadataService playbackMetadata,
        IMediaThumbnailService thumbnailService,
        IPlaybackProgressTracker progressTracker,
        IDatabaseService database,
        IDispatcherService dispatcher,
        ISystemMediaTransportControlsService smtc,
        IDisplayRequestService displayRequest,
        MediaViewModelFactory vmFactory,
        PlayerContext playerContext,
        SettingsContext settings,
        ILogger<PlayQueueCoordinator> logger)
    {
        _playerService = playerService;
        _filesService = filesService;
        _subtitleService = subtitleService;
        _sourceMetadata = sourceMetadata;
        _playbackMetadata = playbackMetadata;
        _thumbnailService = thumbnailService;
        _progressTracker = progressTracker;
        _database = database;
        _dispatcher = dispatcher;
        _smtc = smtc;
        _displayRequest = displayRequest;
        _vmFactory = vmFactory;
        _playerContext = playerContext;
        _settings = settings;
        _logger = logger;

        _isShuffleEnabled = settings.IsShuffleEnabled;
        _repeatMode = settings.RepeatMode;

        WireSmtcEvents();
    }

    public IMediaPlayer EnsurePlayerInitialized()
    {
        if (_player is not null) return _player;

        _player = _playerService.Initialize();
        _player.Volume = _settings.Volume;
        _player.IsMuted = _settings.IsMuted;
        if (!string.IsNullOrEmpty(_settings.AudioOutputDeviceId))
            _player.AudioDeviceId = _settings.AudioOutputDeviceId;

        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;
        _player.PlaybackStateChanged += OnPlaybackStateChanged;
        _player.NaturalDurationChanged += OnNaturalDurationChanged;
        _player.PositionChanged += OnPositionChanged;
        _player.NaturalVideoSizeChanged += OnNaturalVideoSizeChanged;
        _player.VolumeChanged += OnVolumeChanged;
        _player.IsMutedChanged += OnIsMutedChanged;

        _playerContext.MediaPlayer = _player;
        _ = _smtc.InitializeAsync();
        _smtc.UpdateShuffleAndRepeat(IsShuffleEnabled, RepeatMode);
        PlayerInitialized?.Invoke(this, _player);
        return _player;
    }

    public async Task PlayFilesAsync(IReadOnlyList<string> paths, int startIndex = 0, bool enqueueNeighbors = false, bool showPlayerIfVideo = true)
    {
        if (paths.Count == 0) return;

        List<string> expanded = [];
        foreach (string p in paths)
        {
            if (FilesHelpers.IsSupportedPlaylist(p) && File.Exists(p))
            {
                expanded.AddRange(M3uPlaylistParser.ParseFile(p));
            }
            else
            {
                expanded.Add(p);
            }
        }

        if (expanded.Count == 0) return;

        if (enqueueNeighbors && expanded.Count == 1 && _settings.EnqueueAllFilesInFolder && File.Exists(expanded[0]))
        {
            string target = Path.GetFullPath(expanded[0]);
            var neighbors = _filesService.GetNeighboringMediaFiles(target);
            if (neighbors.Count > 1)
            {
                int found = neighbors.ToList().FindIndex(n => string.Equals(n, target, StringComparison.OrdinalIgnoreCase));
                expanded = [.. neighbors];
                startIndex = Math.Max(0, found);
            }
        }

        ReplaceQueue(expanded.Select(p => _vmFactory.GetOrCreate(p)).ToList(), startIndex, showPlayerIfVideo);
        await Task.CompletedTask;
    }

    public void PlayMedia(MediaViewModel media, bool replaceQueue = true, bool showPlayerIfVideo = true)
    {
        if (replaceQueue)
        {
            ReplaceQueue([media], 0, showPlayerIfVideo);
            return;
        }

        int existingIndex = Items.ToList().FindIndex(i => ReferenceEquals(i.Media, media));
        if (existingIndex >= 0)
        {
            PlayAtIndex(existingIndex, showPlayerIfVideo);
        }
        else
        {
            Items.Add(new QueueItemViewModel(media));
            PlayAtIndex(Items.Count - 1, showPlayerIfVideo);
        }
    }

    public void ReplaceQueue(IReadOnlyList<MediaViewModel> mediaItems, int startIndex = 0, bool showPlayerIfVideo = true)
    {
        _dispatcher.Post(() =>
        {
            Items.Clear();
            foreach (var vm in mediaItems)
                Items.Add(new QueueItemViewModel(vm));

            if (Items.Count > 0)
            {
                PlayAtIndex(Math.Clamp(startIndex, 0, Items.Count - 1), showPlayerIfVideo);
            }
        });
    }

    public void Enqueue(IEnumerable<MediaViewModel> mediaItems, bool playNext = false)
    {
        _dispatcher.Post(() =>
        {
            int insertIndex = playNext && CurrentIndex >= 0 ? CurrentIndex + 1 : Items.Count;
            foreach (var vm in mediaItems)
            {
                Items.Insert(Math.Min(insertIndex++, Items.Count), new QueueItemViewModel(vm));
            }
        });
    }

    public void RemoveAt(int index)
    {
        _dispatcher.Post(() =>
        {
            if (index < 0 || index >= Items.Count) return;
            bool wasCurrent = index == CurrentIndex;
            Items.RemoveAt(index);

            if (Items.Count == 0)
            {
                StopAndClear();
                return;
            }

            if (wasCurrent)
            {
                PlayAtIndex(Math.Clamp(index, 0, Items.Count - 1), false);
            }
            else if (index < CurrentIndex)
            {
                CurrentIndex--;
            }
        });
    }

    public void ClearQueue()
    {
        _dispatcher.Post(() =>
        {
            Items.Clear();
            StopAndClear();
        });
    }

    public void PlayAtIndex(int index, bool showPlayerIfVideo = false)
    {
        if (index < 0 || index >= Items.Count) return;

        IMediaPlayer player = EnsurePlayerInitialized();

        // Reset previous active badges
        if (CurrentItem is not null)
        {
            CurrentItem.IsMediaActive = false;
            CurrentItem.IsPlaying = false;
            CurrentItem.Media.IsMediaActive = false;
            CurrentItem.Media.IsPlaying = false;
        }

        CurrentIndex = index;
        CurrentItem = Items[index];
        CurrentItem.IsMediaActive = true;
        CurrentItem.Media.IsMediaActive = true;

        MediaViewModel media = CurrentItem.Media;
        bool isVideo = media.MediaType == MediaPlaybackType.Video;
        _playerContext.HasActiveMedia = true;
        _playerContext.IsAudioOnly = !isVideo;

        if (showPlayerIfVideo && isVideo)
        {
            _playerContext.Visibility = PlayerVisibilityState.Visible;
        }
        else if (_playerContext.Visibility == PlayerVisibilityState.Hidden)
        {
            _playerContext.Visibility = PlayerVisibilityState.Minimal;
        }

        // Cancel any previous post-load background work
        var prevCts = _postLoadCts;
        _postLoadCts = new CancellationTokenSource();
        CancellationToken ct = _postLoadCts.Token;
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            prevCts.Dispose();
        }

        // Swap playback item cleanly and delay old native media release to avoid in-flight LibVLC races
        var oldItem = _activePlaybackItem;
        var newItem = _playerService.CreatePlaybackItem(player, media.Source);
        _activePlaybackItem = newItem;
        player.PlaybackItem = newItem;
        player.Play();
        if (oldItem is not null)
        {
            _ = Task.Delay(500).ContinueWith(_ =>
            {
                try { oldItem.Dispose(); } catch { }
            }, TaskScheduler.Default);
        }

        _ = PostLoadItemAsync(media, newItem, player, ct);
    }

    public bool PlayNext()
    {
        if (Items.Count == 0) return false;
        if (IsShuffleEnabled && Items.Count > 1)
        {
            int next;
            do { next = _random.Next(Items.Count); } while (next == CurrentIndex);
            PlayAtIndex(next);
            return true;
        }

        if (CurrentIndex + 1 < Items.Count)
        {
            PlayAtIndex(CurrentIndex + 1);
            return true;
        }

        if (RepeatMode == MediaPlaybackAutoRepeatMode.List)
        {
            PlayAtIndex(0);
            return true;
        }

        return false;
    }

    public bool PlayPrevious()
    {
        if (_player is not null && _player.Position > TimeSpan.FromSeconds(5))
        {
            _player.Position = TimeSpan.Zero;
            return true;
        }

        if (Items.Count == 0) return false;
        if (CurrentIndex - 1 >= 0)
        {
            PlayAtIndex(CurrentIndex - 1);
            return true;
        }

        if (RepeatMode == MediaPlaybackAutoRepeatMode.List)
        {
            PlayAtIndex(Items.Count - 1);
            return true;
        }

        return false;
    }

    public void TogglePlayPause()
    {
        if (_player is null)
        {
            if (Items.Count > 0) PlayAtIndex(Math.Max(0, CurrentIndex));
            return;
        }

        if (_player.PlaybackState == MediaPlaybackState.Playing)
            _player.Pause();
        else
            _player.Play();
    }

    public void CycleRepeatMode()
    {
        RepeatMode = RepeatMode switch
        {
            MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List,
            MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
            _ => MediaPlaybackAutoRepeatMode.None
        };
    }

    partial void OnIsShuffleEnabledChanged(bool value)
    {
        _settings.IsShuffleEnabled = value;
        _smtc.UpdateShuffleAndRepeat(value, RepeatMode);
    }

    partial void OnRepeatModeChanged(MediaPlaybackAutoRepeatMode value)
    {
        _settings.RepeatMode = value;
        if (_player is not null) _player.IsLoopingEnabled = value == MediaPlaybackAutoRepeatMode.Track;
        _smtc.UpdateShuffleAndRepeat(IsShuffleEnabled, value);
    }

    private void StopAndClear()
    {
        var prevCts = _postLoadCts;
        _postLoadCts = null;
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            prevCts.Dispose();
        }

        _player?.Stop();
        if (_player is not null) _player.PlaybackItem = null;
        var oldItem = _activePlaybackItem;
        _activePlaybackItem = null;
        if (oldItem is not null)
        {
            _ = Task.Delay(500).ContinueWith(_ =>
            {
                try { oldItem.Dispose(); } catch { }
            }, TaskScheduler.Default);
        }

        CurrentIndex = -1;
        CurrentItem = null;
        _playerContext.HasActiveMedia = false;
        _playerContext.Visibility = PlayerVisibilityState.Hidden;
        ReleaseDisplayIfActive();
    }

    private async Task PostLoadItemAsync(MediaViewModel media, IPlaybackItem item, IMediaPlayer player, CancellationToken ct)
    {
        try
        {
            // Load source metadata off UI thread, apply on UI thread
            MediaInfo? sourceInfo = await _sourceMetadata.GetMediaInfoAsync(media.Source, ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_activePlaybackItem, item)) return;
            if (sourceInfo is not null)
            {
                _dispatcher.Post(() =>
                {
                    if (!ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                        media.ApplyMediaInfo(sourceInfo);
                });
            }

            // Load thumbnail off UI thread, apply on UI thread
            if (!media.HasThumbnail)
            {
                string? thumbPath = await _thumbnailService.GetThumbnailPathAsync(media.Source, 512, ct);
                if (ct.IsCancellationRequested || !ReferenceEquals(_activePlaybackItem, item)) return;
                if (!string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath))
                {
                    byte[]? thumbBytes = null;
                    try { thumbBytes = await File.ReadAllBytesAsync(thumbPath, ct); } catch { }
                    if (ct.IsCancellationRequested || !ReferenceEquals(_activePlaybackItem, item)) return;
                    _dispatcher.Post(() =>
                    {
                        if (!ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                        {
                            media.ThumbnailPath = thumbPath;
                            if (thumbBytes is { Length: > 0 })
                                media.ThumbnailBytes = thumbBytes;
                        }
                    });
                }
            }

            // Auto-load neighboring subtitles
            if (_settings.AutoLoadSubtitles && media.Source is IFileMediaSource fileSource)
            {
                var subs = await _subtitleService.FindSubtitlesForFileAsync(fileSource.Path, ct);
                if (subs.Count > 0 && !ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                {
                    player.AddSubtitle(subs[0], select: true);
                }
            }

            // Restore playback progress
            if (_settings.RestorePlaybackPosition)
            {
                TimeSpan? saved = await _progressTracker.GetSavedPositionAsync(media.Location);
                if (saved is { TotalSeconds: > 5 } && !ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                {
                    await Task.Delay(350, ct);
                    if (!ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                        player.Position = saved.Value;
                }
            }

            if (ct.IsCancellationRequested || !ReferenceEquals(_activePlaybackItem, item)) return;

            // Update recent entries in SQLite
            await _database.UpsertRecentEntryAsync(new RecentEntryModel(
                media.Location,
                RecentItemKind.Media,
                media.Location,
                media.Title,
                media.AltCaption,
                null,
                DateTimeOffset.UtcNow));
            WeakReferenceMessenger.Default.Send(new RecentUpdatedMessage());

            // Update MPRIS2 metadata
            await _smtc.UpdateDisplayAsync(media.Title, media.Artist, media.Album, media.Duration, media.ThumbnailPath);

            // Probe live VLC metadata (codecs, resolution, etc.) without concurrent Media.Parse()
            MediaInfo? liveInfo = await _playbackMetadata.GetMediaInfoAsync(item, ct);
            if (liveInfo is not null && !ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
            {
                _dispatcher.Post(() =>
                {
                    if (!ct.IsCancellationRequested && ReferenceEquals(_activePlaybackItem, item))
                    {
                        media.ApplyMediaInfo(liveInfo);
                        bool isVideo = liveInfo.MediaType == MediaPlaybackType.Video || liveInfo.Video.Width > 0;
                        _playerContext.IsAudioOnly = !isVideo;
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "PostLoadItemAsync encountered an error for '{Location}'.", media.Location);
        }
    }

    private void WireSmtcEvents()
    {
        _smtc.PlayRequested += (_, _) => _dispatcher.Post(() => _player?.Play());
        _smtc.PauseRequested += (_, _) => _dispatcher.Post(() => _player?.Pause());
        _smtc.PlayPauseRequested += (_, _) => _dispatcher.Post(TogglePlayPause);
        _smtc.NextRequested += (_, _) => _dispatcher.Post(() => PlayNext());
        _smtc.PreviousRequested += (_, _) => _dispatcher.Post(() => PlayPrevious());
        _smtc.StopRequested += (_, _) => _dispatcher.Post(() => _player?.Stop());
        _smtc.SeekRequested += (_, pos) => _dispatcher.Post(() => { if (_player is not null) _player.Position = pos; });
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        var ended = CurrentItem?.Media;
        if (ended is not null)
            _ = _progressTracker.ClearPositionAsync(ended.Location);

        _dispatcher.Post(() =>
        {
            if (RepeatMode == MediaPlaybackAutoRepeatMode.Track)
            {
                PlayAtIndex(CurrentIndex);
            }
            else if (!PlayNext())
            {
                if (CurrentItem is not null)
                {
                    CurrentItem.IsPlaying = false;
                    CurrentItem.Media.IsPlaying = false;
                }
                ReleaseDisplayIfActive();
            }
        });
    }

    private void OnMediaFailed(object? sender, string? message)
    {
        _dispatcher.Post(() =>
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage(
                "Playback failed",
                message ?? "Unable to play this media item.",
                NotificationLevel.Error));
        });
    }

    private void OnPlaybackStateChanged(object? sender, ValueChangedEventArgs<MediaPlaybackState> e)
    {
        _smtc.UpdatePlaybackStatus(e.NewValue);
        _dispatcher.Post(() =>
        {
            _playerContext.PlaybackState = e.NewValue;
            bool playing = e.NewValue == MediaPlaybackState.Playing;
            if (CurrentItem is not null)
            {
                CurrentItem.IsPlaying = playing;
                CurrentItem.Media.IsPlaying = playing;
            }

            if (playing && !_playerContext.IsAudioOnly)
                RequestDisplayIfInactive();
            else
                ReleaseDisplayIfActive();
        });
    }

    private void OnNaturalDurationChanged(object? sender, ValueChangedEventArgs<TimeSpan> e)
    {
        _dispatcher.Post(() =>
        {
            if (CurrentItem is not null && e.NewValue > TimeSpan.Zero)
                CurrentItem.Media.Duration = e.NewValue;
        });
    }

    private void OnPositionChanged(object? sender, ValueChangedEventArgs<TimeSpan> e)
    {
        if (_player is not null)
            _smtc.UpdatePlaybackPosition(e.NewValue, _player.NaturalDuration);

        if (CurrentItem is not null && _player is not null && (DateTime.UtcNow - _lastProgressSave).TotalSeconds >= 5)
        {
            _lastProgressSave = DateTime.UtcNow;
            _ = _progressTracker.RecordPositionAsync(CurrentItem.Media.Location, e.NewValue, _player.NaturalDuration);
        }
    }

    private void OnNaturalVideoSizeChanged(object? sender, EventArgs e)
    {
        _dispatcher.Post(() =>
        {
            if (_player is null) return;
            bool hasVideo = _player.NaturalVideoWidth > 0 && _player.NaturalVideoHeight > 0;
            _playerContext.IsAudioOnly = !hasVideo;
            if (CurrentItem is not null && hasVideo)
            {
                CurrentItem.Media.VideoWidth = _player.NaturalVideoWidth;
                CurrentItem.Media.VideoHeight = _player.NaturalVideoHeight;
                CurrentItem.Media.MediaType = MediaPlaybackType.Video;
            }
        });
    }

    private void OnVolumeChanged(object? sender, EventArgs e)
    {
        if (_player is null) return;
        _settings.Volume = _player.Volume;
        _smtc.UpdateVolume(_player.Volume);
    }

    private void OnIsMutedChanged(object? sender, EventArgs e)
    {
        if (_player is null) return;
        _settings.IsMuted = _player.IsMuted;
    }

    private void RequestDisplayIfInactive()
    {
        if (_displayActive) return;
        _displayRequest.RequestActive();
        _displayActive = true;
    }

    private void ReleaseDisplayIfActive()
    {
        if (!_displayActive) return;
        _displayRequest.RequestRelease();
        _displayActive = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseDisplayIfActive();
        _activePlaybackItem?.Dispose();
        if (_player is not null)
        {
            _player.MediaEnded -= OnMediaEnded;
            _player.MediaFailed -= OnMediaFailed;
            _player.PlaybackStateChanged -= OnPlaybackStateChanged;
            _player.NaturalDurationChanged -= OnNaturalDurationChanged;
            _player.PositionChanged -= OnPositionChanged;
            _player.NaturalVideoSizeChanged -= OnNaturalVideoSizeChanged;
            _player.VolumeChanged -= OnVolumeChanged;
            _player.IsMutedChanged -= OnIsMutedChanged;
            _playerService.DisposePlayer(_player);
        }
    }
}
