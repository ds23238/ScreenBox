using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// Shared contract for container wrappers around canonical MediaViewModel (ADR-0004).
/// </summary>
public interface IMediaContainer
{
    MediaViewModel Media { get; }
}

public interface IMediaPlaybackState
{
    bool IsMediaActive { get; set; }
    bool IsPlaying { get; set; }
}

/// <summary>
/// Canonical media ViewModel (never cloned; wrapped by QueueItemViewModel / PlaylistItemViewModel / RecentMediaItemViewModel).
/// </summary>
public sealed partial class MediaViewModel : ObservableObject
{
    public IMediaSource Source { get; }

    public MediaViewModel(IMediaSource source, MediaInfo? info = null)
    {
        Source = source;
        _title = !string.IsNullOrWhiteSpace(info?.Title) ? info.Title : GetDefaultTitle(source);
        _mediaType = info?.MediaType is > MediaPlaybackType.Unknown ? info.MediaType : source.MediaType;
        if (info is not null) ApplyMediaInfo(info);
    }

    public MediaViewModel(MediaRecordModel record, IMediaSourceFactory factory)
    {
        Source = factory.FromLocation(record.Path);
        _mediaType = record.MediaType;
        _title = !string.IsNullOrWhiteSpace(record.Title) ? record.Title : GetDefaultTitle(Source);
        _artist = record.Artist ?? string.Empty;
        _album = record.Album ?? string.Empty;
        _albumArtist = record.AlbumArtist ?? string.Empty;
        _genre = record.Genre ?? string.Empty;
        _year = record.Year;
        _trackNumber = record.TrackNumber;
        _duration = record.Duration;
        _bitrate = record.Bitrate > 0 ? record.Bitrate : record.VideoBitrate;
        _videoWidth = record.Width;
        _videoHeight = record.Height;
        _dateAdded = record.DateAdded;
    }

    public string Location => Source.Location;
    public string FileName => Source.Name;
    public bool IsFile => Source is IFileMediaSource;
    public string FilePath => Source is IFileMediaSource fs ? fs.Path : Source.Location;

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _artist = string.Empty;
    [ObservableProperty] private string _album = string.Empty;
    [ObservableProperty] private string _albumArtist = string.Empty;
    [ObservableProperty] private string _genre = string.Empty;
    [ObservableProperty] private uint _year;
    [ObservableProperty] private uint _trackNumber;
    [ObservableProperty] private uint _bitrate;
    [ObservableProperty] private uint _videoWidth;
    [ObservableProperty] private uint _videoHeight;
    [ObservableProperty] private TimeSpan _duration;
    [ObservableProperty] private MediaPlaybackType _mediaType;
    [ObservableProperty] private DateTimeOffset _dateAdded = DateTimeOffset.UtcNow;
    [ObservableProperty] private string? _thumbnailPath;
    [ObservableProperty] private byte[]? _thumbnailBytes;
    [ObservableProperty] private bool _isMediaActive;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private MediaInfo? _mediaInfo;

    public string Caption => MediaType switch
    {
        MediaPlaybackType.Music when !string.IsNullOrWhiteSpace(Artist) && !string.IsNullOrWhiteSpace(Album) => $"{Artist} – {Album}",
        MediaPlaybackType.Music when !string.IsNullOrWhiteSpace(Artist) => Artist,
        MediaPlaybackType.Video when Duration > TimeSpan.Zero => FilesHelpers.FormatDuration(Duration),
        _ => Duration > TimeSpan.Zero ? FilesHelpers.FormatDuration(Duration) : FileName
    };

    public string AltCaption => MediaType switch
    {
        MediaPlaybackType.Music when !string.IsNullOrWhiteSpace(Artist) => Artist,
        _ when Duration > TimeSpan.Zero => FilesHelpers.FormatDuration(Duration),
        _ => string.Empty
    };

    public string DurationText => Duration > TimeSpan.Zero ? FilesHelpers.FormatDuration(Duration) : string.Empty;
    public bool HasThumbnail => ThumbnailBytes is { Length: > 0 } || (!string.IsNullOrEmpty(ThumbnailPath) && File.Exists(ThumbnailPath));
    public bool IsVideo => MediaType == MediaPlaybackType.Video;
    public bool IsAudio => MediaType == MediaPlaybackType.Music;

    partial void OnArtistChanged(string value) { OnPropertyChanged(nameof(Caption)); OnPropertyChanged(nameof(AltCaption)); }
    partial void OnAlbumChanged(string value) => OnPropertyChanged(nameof(Caption));
    partial void OnDurationChanged(TimeSpan value) { OnPropertyChanged(nameof(Caption)); OnPropertyChanged(nameof(AltCaption)); OnPropertyChanged(nameof(DurationText)); }
    partial void OnThumbnailBytesChanged(byte[]? value) => OnPropertyChanged(nameof(HasThumbnail));
    partial void OnThumbnailPathChanged(string? value) => OnPropertyChanged(nameof(HasThumbnail));
    partial void OnMediaTypeChanged(MediaPlaybackType value) { OnPropertyChanged(nameof(IsVideo)); OnPropertyChanged(nameof(IsAudio)); OnPropertyChanged(nameof(Caption)); }

    public void ApplyMediaInfo(MediaInfo info)
    {
        MediaInfo = info;
        if (info.MediaType != MediaPlaybackType.Unknown) MediaType = info.MediaType;
        if (!string.IsNullOrWhiteSpace(info.Title)) Title = info.Title;
        if (!string.IsNullOrWhiteSpace(info.Music.Artist)) Artist = info.Music.Artist;
        if (!string.IsNullOrWhiteSpace(info.Music.Album)) Album = info.Music.Album;
        if (!string.IsNullOrWhiteSpace(info.Music.AlbumArtist)) AlbumArtist = info.Music.AlbumArtist;
        if (!string.IsNullOrWhiteSpace(info.Music.Genre)) Genre = info.Music.Genre;
        if (info.Music.Year > 0) Year = info.Music.Year;
        else if (info.Video.Year > 0) Year = info.Video.Year;
        if (info.Music.TrackNumber > 0) TrackNumber = info.Music.TrackNumber;
        if (info.Duration > TimeSpan.Zero) Duration = info.Duration;
        if (info.Video.Width > 0) VideoWidth = info.Video.Width;
        if (info.Video.Height > 0) VideoHeight = info.Video.Height;
        if (info.Music.Bitrate > 0) Bitrate = info.Music.Bitrate;
        else if (info.Video.Bitrate > 0) Bitrate = info.Video.Bitrate;
        if (info.Music.CoverArt is { Length: > 0 } && ThumbnailBytes is null)
            ThumbnailBytes = info.Music.CoverArt;
    }

    public async Task LoadMetadataAsync(ISourceMetadataService metadataService, CancellationToken ct = default)
    {
        MediaInfo? info = await metadataService.GetMediaInfoAsync(Source, ct);
        if (info is not null) ApplyMediaInfo(info);
    }

    public async Task LoadThumbnailAsync(IMediaThumbnailService thumbnailService, int size = 512, CancellationToken ct = default)
    {
        if (HasThumbnail) return;
        string? path = await thumbnailService.GetThumbnailPathAsync(Source, size, ct);
        if (!string.IsNullOrEmpty(path))
        {
            ThumbnailPath = path;
            try
            {
                ThumbnailBytes = await File.ReadAllBytesAsync(path, ct);
            }
            catch
            {
            }
        }
    }

    private static string GetDefaultTitle(IMediaSource source) =>
        source is IFileMediaSource ? Path.GetFileNameWithoutExtension(source.Name) : source.Name;
}

public sealed partial class QueueItemViewModel : ObservableObject, IMediaContainer, IMediaPlaybackState
{
    public QueueItemViewModel(MediaViewModel media) => Media = media;
    public MediaViewModel Media { get; }

    [ObservableProperty] private bool _isMediaActive;
    [ObservableProperty] private bool _isPlaying;
}

public sealed partial class PlaylistItemViewModel : ObservableObject, IMediaContainer
{
    public PlaylistItemViewModel(long itemId, MediaViewModel media)
    {
        ItemId = itemId;
        Media = media;
    }

    public long ItemId { get; }
    public MediaViewModel Media { get; }
}

public sealed partial class RecentMediaItemViewModel : ObservableObject, IMediaContainer, IMediaPlaybackState
{
    public RecentMediaItemViewModel(RecentEntryModel entry, MediaViewModel media)
    {
        Entry = entry;
        Media = media;
    }

    public RecentEntryModel Entry { get; }
    public MediaViewModel Media { get; }

    [ObservableProperty] private bool _isMediaActive;
    [ObservableProperty] private bool _isPlaying;
}

public sealed partial class AlbumViewModel : ObservableObject
{
    public string Name { get; }
    public string Artist { get; }
    public uint Year { get; }
    public System.Collections.ObjectModel.ObservableCollection<MediaViewModel> Songs { get; } = [];

    [ObservableProperty] private byte[]? _thumbnailBytes;
    [ObservableProperty] private string? _thumbnailPath;

    public AlbumViewModel(string name, string artist, uint year)
    {
        Name = name;
        Artist = artist;
        Year = year;
    }

    public string Caption => string.IsNullOrWhiteSpace(Artist) ? $"{Songs.Count} songs" : Artist;
}

public sealed partial class ArtistViewModel : ObservableObject
{
    public string Name { get; }
    public System.Collections.ObjectModel.ObservableCollection<AlbumViewModel> Albums { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<MediaViewModel> Songs { get; } = [];

    [ObservableProperty] private byte[]? _thumbnailBytes;

    public ArtistViewModel(string name) => Name = name;
    public string Caption => $"{Albums.Count} albums • {Songs.Count} songs";
}

public sealed partial class PlaylistViewModel : ObservableObject
{
    public string Id { get; }

    [ObservableProperty] private string _displayName;
    [ObservableProperty] private DateTimeOffset _lastUpdated;
    [ObservableProperty] private int _itemCount;
    [ObservableProperty] private byte[]? _thumbnailBytes;

    public PlaylistViewModel(PlaylistModel model)
    {
        Id = model.Id;
        _displayName = model.DisplayName;
        _lastUpdated = model.LastUpdated;
    }

    public string Caption => ItemCount == 1 ? "1 item" : $"{ItemCount} items";
    partial void OnItemCountChanged(int value) => OnPropertyChanged(nameof(Caption));
}

public sealed class MediaViewModelFactory
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, MediaViewModel> _cache = new(StringComparer.Ordinal);
    private readonly IMediaSourceFactory _sourceFactory;

    public MediaViewModelFactory(IMediaSourceFactory sourceFactory)
    {
        _sourceFactory = sourceFactory;
    }

    public MediaViewModel GetOrCreate(IMediaSource source, MediaInfo? info = null)
    {
        var vm = _cache.GetOrAdd(source.Location, _ => new MediaViewModel(source, info));
        if (info is not null && vm.MediaInfo is null)
            vm.ApplyMediaInfo(info);
        return vm;
    }

    public MediaViewModel GetOrCreate(string location, string? displayName = null)
    {
        IMediaSource source = _sourceFactory.FromLocation(location, displayName);
        return GetOrCreate(source);
    }

    public MediaViewModel GetOrCreate(MediaRecordModel record)
    {
        return _cache.GetOrAdd(record.Path, _ => new MediaViewModel(record, _sourceFactory));
    }
}
