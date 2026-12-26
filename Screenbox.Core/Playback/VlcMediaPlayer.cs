using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using LibVLCSharp.Shared;
using Screenbox.Core.Enums;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Playback;

public sealed class TrackList<T> : ITrackList<T> where T : MediaTrack
{
    private readonly List<T> _items = [];
    private readonly Action<int>? _onSelect;
    private int _selectedIndex = -1;

    public TrackList(Action<int>? onSelect = null)
    {
        _onSelect = onSelect;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event EventHandler<int>? SelectedIndexChanged;

    public T this[int index] => _items[index];
    public int Count => _items.Count;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (value < -1 || value >= _items.Count) value = -1;
            if (_selectedIndex == value) return;
            _selectedIndex = value;
            int id = value >= 0 ? _items[value].Id : -1;
            _onSelect?.Invoke(id);
            SelectedIndexChanged?.Invoke(this, value);
        }
    }

    public void SetSelectedIndexSilent(int index)
    {
        if (index < -1 || index >= _items.Count) index = -1;
        if (_selectedIndex == index) return;
        _selectedIndex = index;
        SelectedIndexChanged?.Invoke(this, index);
    }

    public void ReplaceAll(IEnumerable<T> items, int activeTrackId = -1)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = activeTrackId == -1 ? -1 : _items.FindIndex(t => t.Id == activeTrackId);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        SelectedIndexChanged?.Invoke(this, _selectedIndex);
    }

    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class VlcPlaybackItem : IPlaybackItem
{
    private readonly Action<Media>? _disposeMedia;
    private readonly object _sync = new();
    private int _disposedInt;

    public event EventHandler? ChaptersChanged;

    public VlcPlaybackItem(IMediaSource source, Media media, Action<Media>? disposeMedia = null)
    {
        Source = source;
        Media = media;
        _disposeMedia = disposeMedia;

        AudioTracks = new TrackList<AudioTrack>();
        VideoTracks = new TrackList<VideoTrack>();
        SubtitleTracks = new TrackList<SubtitleTrack>();
    }

    public IMediaSource Source { get; }
    public Media Media { get; }
    public bool IsDisposed => System.Threading.Volatile.Read(ref _disposedInt) != 0;
    internal bool IsAttachedToPlayer { get; set; }
    public TrackList<AudioTrack> AudioTracks { get; }
    public TrackList<VideoTrack> VideoTracks { get; }
    public TrackList<SubtitleTrack> SubtitleTracks { get; }
    public List<ChapterCue> ChapterList { get; } = [];

    ITrackList<AudioTrack> IPlaybackItem.AudioTracks => AudioTracks;
    ITrackList<VideoTrack> IPlaybackItem.VideoTracks => VideoTracks;
    ITrackList<SubtitleTrack> IPlaybackItem.SubtitleTracks => SubtitleTracks;
    IReadOnlyList<ChapterCue> IPlaybackItem.Chapters => SnapshotChapters();

    public bool IsParsed => WithMedia(m => m.IsParsed);

    internal IReadOnlyList<ChapterCue> SnapshotChapters()
    {
        lock (_sync)
        {
            return [.. ChapterList];
        }
    }

    internal T? WithMedia<T>(Func<Media, T> action)
    {
        lock (_sync)
        {
            if (_disposedInt != 0) return default;
            try
            {
                return action(Media);
            }
            catch
            {
                return default;
            }
        }
    }

    internal void BindPlayer(MediaPlayer player, TimeSpan naturalDuration)
    {
        AudioTracks.ReplaceAll(ReadAudioTracks(player), player.AudioTrack);
        VideoTracks.ReplaceAll(ReadVideoTracks(player), player.VideoTrack);
        SubtitleTracks.ReplaceAll(ReadSubtitleTracks(player), player.Spu);
        RefreshChapters(player, naturalDuration);
    }

    internal void RefreshChapters(MediaPlayer player, TimeSpan naturalDuration)
    {
        if (IsDisposed) return;

        List<LibVLCSharp.Shared.Structures.ChapterDescription> raw = [];
        try
        {
            int chapterCount = player.ChapterCount;
            int titleCount = player.TitleCount;
            if (chapterCount > 0 && titleCount > 0)
            {
                for (int i = 0; i < titleCount; i++)
                {
                    var descriptions = player.FullChapterDescriptions(i);
                    if (descriptions is { Length: > 0 })
                        raw.AddRange(descriptions);
                }
            }

            if (raw.Count == 0)
            {
                var descriptions = player.FullChapterDescriptions();
                if (descriptions is { Length: > 0 })
                    raw.AddRange(descriptions);
            }
        }
        catch
        {
            return;
        }

        var sanitized = Screenbox.Core.Helpers.ChapterHelper.FromVlcDescriptions(raw, naturalDuration);
        bool changed;
        lock (_sync)
        {
            changed = sanitized.Count != ChapterList.Count || !sanitized.SequenceEqual(ChapterList);
            if (changed)
            {
                ChapterList.Clear();
                ChapterList.AddRange(sanitized);
            }
        }

        if (changed)
        {
            ChaptersChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal static IEnumerable<AudioTrack> ReadAudioTracks(MediaPlayer player)
    {
        var desc = player.AudioTrackDescription;
        if (desc is null) yield break;
        foreach (var t in desc)
        {
            if (t.Id == -1) continue;
            yield return new AudioTrack(t.Id, t.Name ?? $"Track {t.Id}", string.Empty);
        }
    }

    internal static IEnumerable<VideoTrack> ReadVideoTracks(MediaPlayer player)
    {
        var desc = player.VideoTrackDescription;
        if (desc is null) yield break;
        foreach (var t in desc)
        {
            if (t.Id == -1) continue;
            yield return new VideoTrack(t.Id, t.Name ?? $"Video {t.Id}", string.Empty);
        }
    }

    internal static IEnumerable<SubtitleTrack> ReadSubtitleTracks(MediaPlayer player)
    {
        var desc = player.SpuDescription;
        if (desc is null) yield break;
        foreach (var t in desc)
        {
            if (t.Id == -1) continue;
            yield return new SubtitleTrack(t.Id, t.Name ?? $"Subtitle {t.Id}", string.Empty);
        }
    }

    public void Dispose()
    {
        if (System.Threading.Interlocked.Exchange(ref _disposedInt, 1) != 0) return;
        lock (_sync)
        {
            try
            {
                if (_disposeMedia is not null)
                    _disposeMedia(Media);
                else
                    Media.Dispose();
            }
            catch
            {
            }
        }
    }
}

/// <summary>
/// LibVLC-backed implementation of IMediaPlayer.
/// Follows ADR-0003: native LibVLC event callbacks never call Stop/Play synchronously;
/// re-entrant operations are always dispatched via Task.Run.
/// </summary>
public sealed class VlcMediaPlayer : IMediaPlayer, IDisposable
{
    public LibVLC LibVlc { get; }
    public MediaPlayer VlcPlayer { get; }

    private readonly object _playerLock = new();
    private VlcPlaybackItem? _playbackItem;
    private MediaPlaybackState _state = MediaPlaybackState.None;
    private TimeSpan _duration = TimeSpan.Zero;
    private TimeSpan _position = TimeSpan.Zero;
    private double _buffering;
    private uint _videoWidth;
    private uint _videoHeight;
    private ChapterCue? _chapter;
    private bool _isLooping;
    private bool _disposed;

    public VlcMediaPlayer(LibVLC libVlc)
    {
        LibVlc = libVlc;
        VlcPlayer = new MediaPlayer(libVlc);

        VlcPlayer.Opening += OnOpening;
        VlcPlayer.Playing += OnPlaying;
        VlcPlayer.Paused += OnPaused;
        VlcPlayer.Stopped += OnStopped;
        VlcPlayer.EndReached += OnEndReached;
        VlcPlayer.EncounteredError += OnEncounteredError;
        VlcPlayer.Buffering += OnBuffering;
        VlcPlayer.LengthChanged += OnLengthChanged;
        VlcPlayer.TimeChanged += OnTimeChanged;
        VlcPlayer.Muted += OnMutedChanged;
        VlcPlayer.Unmuted += OnMutedChanged;
        VlcPlayer.VolumeChanged += OnVolumeChanged;
        VlcPlayer.ESAdded += OnEsAdded;
        VlcPlayer.ESDeleted += OnEsDeleted;
        VlcPlayer.Vout += OnVout;
        VlcPlayer.SeekableChanged += OnSeekableChanged;
        VlcPlayer.ChapterChanged += OnChapterChanged;
    }

    public event EventHandler? MediaEnded;
    public event EventHandler<string?>? MediaFailed;
    public event EventHandler? MediaOpened;
    public event EventHandler? IsMutedChanged;
    public event EventHandler? VolumeChanged;
    public event EventHandler<ValueChangedEventArgs<IPlaybackItem?>>? PlaybackItemChanged;
    public event EventHandler<double>? BufferingProgressChanged;
    public event EventHandler<ValueChangedEventArgs<TimeSpan>>? NaturalDurationChanged;
    public event EventHandler? NaturalVideoSizeChanged;
    public event EventHandler? CanSeekChanged;
    public event EventHandler<ValueChangedEventArgs<TimeSpan>>? PositionChanged;
    public event EventHandler<ValueChangedEventArgs<ChapterCue?>>? ChapterChanged;
    public event EventHandler<ValueChangedEventArgs<MediaPlaybackState>>? PlaybackStateChanged;
    public event EventHandler<ValueChangedEventArgs<double>>? PlaybackRateChanged;
    public event EventHandler<ValueChangedEventArgs<double>>? AudioDelayChanged;
    public event EventHandler<ValueChangedEventArgs<double>>? SubtitleDelayChanged;

    public bool CanPause => VlcPlayer.CanPause;
    public bool CanSeek => VlcPlayer.IsSeekable;
    public object? NativePlayer => VlcPlayer;

    public bool IsMuted
    {
        get => VlcPlayer.Mute;
        set
        {
            if (VlcPlayer.Mute != value)
                VlcPlayer.Mute = value;
        }
    }

    public bool IsLoopingEnabled
    {
        get => _isLooping;
        set => _isLooping = value;
    }

    public string? AudioDeviceId
    {
        get => VlcPlayer.OutputDevice;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
                VlcPlayer.SetOutputDevice(value);
        }
    }

    public MediaPlaybackState PlaybackState => _state;
    public double BufferingProgress => _buffering;
    public uint NaturalVideoHeight => _videoHeight;
    public uint NaturalVideoWidth => _videoWidth;
    public TimeSpan NaturalDuration => _duration;
    public ChapterCue? Chapter => _chapter;

    public TimeSpan Position
    {
        get => _position;
        set
        {
            if (_disposed) return;
            long targetMs = (long)Math.Max(0, value.TotalMilliseconds);
            if (Math.Abs(VlcPlayer.Time - targetMs) > 100)
            {
                VlcPlayer.Time = targetMs;
                var old = _position;
                _position = TimeSpan.FromMilliseconds(targetMs);
                PositionChanged?.Invoke(this, new ValueChangedEventArgs<TimeSpan>(_position, old));
            }
        }
    }

    public double PlaybackRate
    {
        get => VlcPlayer.Rate;
        set
        {
            if (_disposed) return;
            float rate = (float)Math.Clamp(value, 0.25, 4.0);
            if (Math.Abs(VlcPlayer.Rate - rate) > 0.001)
            {
                double old = VlcPlayer.Rate;
                VlcPlayer.SetRate(rate);
                PlaybackRateChanged?.Invoke(this, new ValueChangedEventArgs<double>(rate, old));
            }
        }
    }

    public double AudioDelay
    {
        get => VlcPlayer.AudioDelay / 1000.0;
        set
        {
            if (_disposed) return;
            long us = (long)(value * 1000.0);
            double old = AudioDelay;
            VlcPlayer.SetAudioDelay(us);
            AudioDelayChanged?.Invoke(this, new ValueChangedEventArgs<double>(value, old));
        }
    }

    public double SubtitleDelay
    {
        get => VlcPlayer.SpuDelay / 1000.0;
        set
        {
            if (_disposed) return;
            long us = (long)(value * 1000.0);
            double old = SubtitleDelay;
            VlcPlayer.SetSpuDelay(us);
            SubtitleDelayChanged?.Invoke(this, new ValueChangedEventArgs<double>(value, old));
        }
    }

    public double Volume
    {
        get => Math.Max(0, VlcPlayer.Volume) / 100.0;
        set
        {
            if (_disposed) return;
            int v = (int)Math.Clamp(Math.Round(value * 100.0), 0, 150);
            if (VlcPlayer.Volume != v)
                VlcPlayer.Volume = v;
        }
    }

    public IPlaybackItem? PlaybackItem
    {
        get => _playbackItem;
        set
        {
            IPlaybackItem? old;
            VlcPlaybackItem? next;
            lock (_playerLock)
            {
                if (_disposed) return;
                old = _playbackItem;
                if (ReferenceEquals(old, value)) return;

                next = value as VlcPlaybackItem;
                if (next is { IsDisposed: true }) next = null;

                if (_playbackItem is not null) _playbackItem.IsAttachedToPlayer = false;
                _playbackItem = next;
                if (next is not null) next.IsAttachedToPlayer = true;
                _videoWidth = 0;
                _videoHeight = 0;
                _position = TimeSpan.Zero;
                _duration = TimeSpan.Zero;
                _chapter = null;

                try
                {
                    VlcPlayer.Media = next?.Media;
                }
                catch
                {
                }
            }

            PlaybackItemChanged?.Invoke(this, new ValueChangedEventArgs<IPlaybackItem?>(next, old));
        }
    }

    public void Play()
    {
        lock (_playerLock)
        {
            if (_disposed || _playbackItem is null || _playbackItem.IsDisposed) return;
            try { VlcPlayer.Play(); } catch { }
        }
    }

    public void Pause()
    {
        lock (_playerLock)
        {
            if (_disposed) return;
            try
            {
                if (VlcPlayer.IsPlaying)
                    VlcPlayer.Pause();
            }
            catch { }
        }
    }

    public void Stop()
    {
        lock (_playerLock)
        {
            if (_disposed) return;
            try { VlcPlayer.Stop(); } catch { }
        }
    }

    public void Close()
    {
        Stop();
        PlaybackItem = null;
        SetState(MediaPlaybackState.None);
    }

    public void StepForwardOneFrame()
    {
        if (_disposed) return;
        try { VlcPlayer.NextFrame(); } catch { }
    }

    public void AddSubtitle(string filePath, bool select = true)
    {
        if (_disposed || string.IsNullOrWhiteSpace(filePath)) return;
        string uri = new Uri(System.IO.Path.GetFullPath(filePath)).AbsoluteUri;
        lock (_playerLock)
        {
            if (_disposed || _playbackItem is null || _playbackItem.IsDisposed) return;
            try { VlcPlayer.AddSlave(MediaSlaveType.Subtitle, uri, select); } catch { }
        }
        Task.Run(async () =>
        {
            await Task.Delay(250);
            RefreshTracks();
        });
    }

    public bool NextChapter()
    {
        if (_disposed || VlcPlayer.ChapterCount <= 0) return false;
        VlcPlayer.NextChapter();
        return true;
    }

    public bool PreviousChapter()
    {
        if (_disposed || VlcPlayer.ChapterCount <= 0) return false;
        VlcPlayer.PreviousChapter();
        return true;
    }

    public void SeekToChapter(ChapterCue chapter)
    {
        Position = chapter.StartTime;
    }

    public bool TryTakeSnapshot(string destinationFolderPath, uint width = 0, uint height = 0)
    {
        if (_disposed || string.IsNullOrWhiteSpace(destinationFolderPath)) return false;
        System.IO.Directory.CreateDirectory(destinationFolderPath);
        string fileName = $"Screenbox_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
        string fullPath = System.IO.Path.Combine(destinationFolderPath, fileName);
        return VlcPlayer.TakeSnapshot(0, fullPath, width, height);
    }

    public IReadOnlyList<AudioDeviceInfo> GetAudioDevices()
    {
        List<AudioDeviceInfo> devices = [];
        try
        {
            var outputs = VlcPlayer.AudioOutputDeviceEnum;
            foreach (var d in outputs)
            {
                if (!string.IsNullOrEmpty(d.DeviceIdentifier))
                {
                    devices.Add(new AudioDeviceInfo(
                        d.DeviceIdentifier,
                        string.IsNullOrWhiteSpace(d.Description) ? d.DeviceIdentifier : d.Description));
                }
            }
        }
        catch
        {
            // Ignore when audio subsystem is unavailable (e.g. headless CI)
        }
        return devices;
    }

    public void SelectAudioTrack(int trackId)
    {
        lock (_playerLock)
        {
            if (!_disposed) VlcPlayer.SetAudioTrack(trackId);
        }
    }

    public void SelectVideoTrack(int trackId)
    {
        lock (_playerLock)
        {
            if (!_disposed) VlcPlayer.SetVideoTrack(trackId);
        }
    }

    public void SelectSubtitleTrack(int trackId)
    {
        lock (_playerLock)
        {
            if (!_disposed) VlcPlayer.SetSpu(trackId);
        }
    }

    private void RefreshTracks()
    {
        VlcPlaybackItem? item;
        TimeSpan duration;
        ChapterCue? firstChapter = null;
        bool raiseInitialChapter = false;

        lock (_playerLock)
        {
            item = _playbackItem;
            if (_disposed || item is null || item.IsDisposed) return;
            duration = _duration;

            try
            {
                item.AudioTracks.ReplaceAll(VlcPlaybackItem.ReadAudioTracks(VlcPlayer), VlcPlayer.AudioTrack);
                item.VideoTracks.ReplaceAll(VlcPlaybackItem.ReadVideoTracks(VlcPlayer), VlcPlayer.VideoTrack);
                item.SubtitleTracks.ReplaceAll(VlcPlaybackItem.ReadSubtitleTracks(VlcPlayer), VlcPlayer.Spu);
                item.RefreshChapters(VlcPlayer, duration);

                if (_chapter is null && item.SnapshotChapters() is { Count: > 0 } chs)
                {
                    _chapter = chs[0];
                    firstChapter = _chapter;
                    raiseInitialChapter = true;
                }

                UpdateVideoSize();
            }
            catch
            {
                // Ignore race during item switch/disposal
            }
        }

        if (raiseInitialChapter)
        {
            ChapterChanged?.Invoke(this, new ValueChangedEventArgs<ChapterCue?>(firstChapter, null));
        }
    }

    private void UpdateVideoSize()
    {
        if (_disposed) return;
        uint w = 0, h = 0;
        try
        {
            if (VlcPlayer.Size(0, ref w, ref h) && (w != _videoWidth || h != _videoHeight))
            {
                _videoWidth = w;
                _videoHeight = h;
                NaturalVideoSizeChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch
        {
        }
    }

    private void SetState(MediaPlaybackState newState)
    {
        if (_state == newState) return;
        var old = _state;
        _state = newState;
        PlaybackStateChanged?.Invoke(this, new ValueChangedEventArgs<MediaPlaybackState>(newState, old));
    }

    private void OnOpening(object? sender, EventArgs e)
    {
        SetState(MediaPlaybackState.Opening);
        MediaOpened?.Invoke(this, EventArgs.Empty);
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        SetState(MediaPlaybackState.Playing);
        Task.Run(RefreshTracks);
    }

    private void OnPaused(object? sender, EventArgs e) => SetState(MediaPlaybackState.Paused);

    private void OnStopped(object? sender, EventArgs e) => SetState(MediaPlaybackState.None);

    private void OnEndReached(object? sender, EventArgs e)
    {
        // ADR-0003: NEVER call Stop()/Play() synchronously inside LibVLC's EndReached callback.
        if (_isLooping && _playbackItem is not null)
        {
            Task.Run(() =>
            {
                lock (_playerLock)
                {
                    if (_disposed || _playbackItem is null || _playbackItem.IsDisposed) return;
                    try
                    {
                        VlcPlayer.Stop();
                        VlcPlayer.Play();
                    }
                    catch { }
                }
            });
            return;
        }

        Task.Run(() =>
        {
            if (_disposed) return;
            MediaEnded?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        Task.Run(() =>
        {
            if (_disposed) return;
            SetState(MediaPlaybackState.None);
            MediaFailed?.Invoke(this, "Playback error occurred.");
        });
    }

    private void OnBuffering(object? sender, MediaPlayerBufferingEventArgs e)
    {
        _buffering = e.Cache / 100.0;
        BufferingProgressChanged?.Invoke(this, _buffering);
    }

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        var old = _duration;
        _duration = TimeSpan.FromMilliseconds(Math.Max(0, e.Length));
        NaturalDurationChanged?.Invoke(this, new ValueChangedEventArgs<TimeSpan>(_duration, old));

        if (_playbackItem is { IsDisposed: false } item && item.SnapshotChapters().Count == 0)
        {
            Task.Run(RefreshTracks);
        }
    }

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
    {
        var old = _position;
        _position = TimeSpan.FromMilliseconds(Math.Max(0, e.Time));
        PositionChanged?.Invoke(this, new ValueChangedEventArgs<TimeSpan>(_position, old));
    }

    private void OnMutedChanged(object? sender, EventArgs e) => IsMutedChanged?.Invoke(this, EventArgs.Empty);

    private void OnVolumeChanged(object? sender, MediaPlayerVolumeChangedEventArgs e) => VolumeChanged?.Invoke(this, EventArgs.Empty);

    private void OnEsAdded(object? sender, MediaPlayerESAddedEventArgs e) => Task.Run(RefreshTracks);
    private void OnEsDeleted(object? sender, MediaPlayerESDeletedEventArgs e) => Task.Run(RefreshTracks);

    private void OnVout(object? sender, MediaPlayerVoutEventArgs e) => Task.Run(UpdateVideoSize);

    private void OnSeekableChanged(object? sender, MediaPlayerSeekableChangedEventArgs e) => CanSeekChanged?.Invoke(this, EventArgs.Empty);

    private void OnChapterChanged(object? sender, MediaPlayerChapterChangedEventArgs e)
    {
        var old = _chapter;
        var chapters = _playbackItem?.SnapshotChapters();
        if (chapters is not null && e.Chapter >= 0 && e.Chapter < chapters.Count)
            _chapter = chapters[e.Chapter];
        else
            _chapter = null;
        ChapterChanged?.Invoke(this, new ValueChangedEventArgs<ChapterCue?>(_chapter, old));
    }

    public void Dispose()
    {
        lock (_playerLock)
        {
            if (_disposed) return;
            _disposed = true;
            VlcPlayer.Opening -= OnOpening;
            VlcPlayer.Playing -= OnPlaying;
            VlcPlayer.Paused -= OnPaused;
            VlcPlayer.Stopped -= OnStopped;
            VlcPlayer.EndReached -= OnEndReached;
            VlcPlayer.EncounteredError -= OnEncounteredError;
            VlcPlayer.Buffering -= OnBuffering;
            VlcPlayer.LengthChanged -= OnLengthChanged;
            VlcPlayer.TimeChanged -= OnTimeChanged;
            VlcPlayer.Muted -= OnMutedChanged;
            VlcPlayer.Unmuted -= OnMutedChanged;
            VlcPlayer.VolumeChanged -= OnVolumeChanged;
            VlcPlayer.ESAdded -= OnEsAdded;
            VlcPlayer.ESDeleted -= OnEsDeleted;
            VlcPlayer.Vout -= OnVout;
            VlcPlayer.SeekableChanged -= OnSeekableChanged;
            VlcPlayer.ChapterChanged -= OnChapterChanged;
            try { VlcPlayer.Dispose(); } catch { }
        }
    }
}
