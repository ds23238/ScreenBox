using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

public sealed class LibraryService : ILibraryService
{
    private readonly IDatabaseService _database;
    private readonly ISourceMetadataService _metadataService;
    private readonly IAppPathsService _paths;
    private readonly ILogger<LibraryService> _logger;

    public LibraryService(
        IDatabaseService database,
        ISourceMetadataService metadataService,
        IAppPathsService paths,
        ILogger<LibraryService> logger)
    {
        _database = database;
        _metadataService = metadataService;
        _paths = paths;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>> GetMusicFoldersAsync()
    {
        var folders = await _database.GetLibraryFoldersAsync(MediaPlaybackType.Music);
        if (folders.Count == 0 && Directory.Exists(_paths.DefaultMusicFolder))
        {
            await _database.AddLibraryFolderAsync(_paths.DefaultMusicFolder, MediaPlaybackType.Music);
            return [_paths.DefaultMusicFolder];
        }
        return folders.Select(f => f.Path).ToList();
    }

    public async Task<IReadOnlyList<string>> GetVideoFoldersAsync()
    {
        var folders = await _database.GetLibraryFoldersAsync(MediaPlaybackType.Video);
        if (folders.Count == 0 && Directory.Exists(_paths.DefaultVideosFolder))
        {
            await _database.AddLibraryFolderAsync(_paths.DefaultVideosFolder, MediaPlaybackType.Video);
            return [_paths.DefaultVideosFolder];
        }
        return folders.Select(f => f.Path).ToList();
    }

    public Task AddMusicFolderAsync(string path) => _database.AddLibraryFolderAsync(path, MediaPlaybackType.Music);
    public Task RemoveMusicFolderAsync(string path) => _database.RemoveLibraryFolderAsync(path, MediaPlaybackType.Music);
    public Task AddVideoFolderAsync(string path) => _database.AddLibraryFolderAsync(path, MediaPlaybackType.Video);
    public Task RemoveVideoFolderAsync(string path) => _database.RemoveLibraryFolderAsync(path, MediaPlaybackType.Video);

    public async Task<MusicLibrarySnapshot> ScanMusicAsync(bool useCache, CancellationToken cancellationToken = default)
    {
        if (useCache)
        {
            var cached = await _database.GetMediaRecordsAsync(MediaPlaybackType.Music);
            if (cached.Count > 0)
                return new MusicLibrarySnapshot(cached);
        }

        IReadOnlyList<string> folders = await GetMusicFoldersAsync();
        List<string> files = EnumerateFiles(folders, FilesHelpers.IsSupportedAudio);
        List<MediaRecordModel> records = [];

        foreach (string path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MediaInfo? info = await _metadataService.GetMediaInfoAsync(new FileMediaSource(path), cancellationToken);
            FileInfo fi = new(path);
            records.Add(new MediaRecordModel
            {
                Path = path,
                Title = info?.Music.Title is { Length: > 0 } t ? t : Path.GetFileNameWithoutExtension(path),
                MediaType = MediaPlaybackType.Music,
                DateAdded = info?.DateAdded ?? fi.CreationTimeUtc,
                Duration = info?.Duration ?? TimeSpan.Zero,
                Year = info?.Music.Year ?? 0,
                Artist = info?.Music.Artist,
                Album = info?.Music.Album,
                AlbumArtist = info?.Music.AlbumArtist,
                Composers = info?.Music.Composers,
                Genre = info?.Music.Genre,
                TrackNumber = info?.Music.TrackNumber ?? 0,
                Bitrate = info?.Music.Bitrate ?? 0
            });
        }

        await _database.ReplaceMediaRecordsAsync(MediaPlaybackType.Music, records);
        return new MusicLibrarySnapshot(records);
    }

    public async Task<VideosLibrarySnapshot> ScanVideosAsync(bool useCache, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> folders = await GetVideoFoldersAsync();
        if (useCache)
        {
            var cached = await _database.GetMediaRecordsAsync(MediaPlaybackType.Video);
            if (cached.Count > 0)
                return new VideosLibrarySnapshot(cached, folders);
        }

        List<string> files = EnumerateFiles(folders, FilesHelpers.IsSupportedVideo);
        List<MediaRecordModel> records = [];

        foreach (string path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileInfo fi = new(path);
            MediaInfo? info = await _metadataService.GetMediaInfoAsync(new FileMediaSource(path), cancellationToken);
            records.Add(new MediaRecordModel
            {
                Path = path,
                Title = Path.GetFileNameWithoutExtension(path),
                MediaType = MediaPlaybackType.Video,
                DateAdded = fi.CreationTimeUtc,
                Duration = info?.Duration ?? TimeSpan.Zero,
                Width = info?.Video.Width ?? 0,
                Height = info?.Video.Height ?? 0,
                VideoBitrate = info?.Video.Bitrate ?? 0
            });
        }

        await _database.ReplaceMediaRecordsAsync(MediaPlaybackType.Video, records);
        return new VideosLibrarySnapshot(records, folders);
    }

    private List<string> EnumerateFiles(IReadOnlyList<string> roots, Func<string, bool> predicate)
    {
        HashSet<string> unique = new(StringComparer.Ordinal);
        EnumerationOptions opts = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
        };

        foreach (string root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", opts))
                {
                    if (predicate(file))
                        unique.Add(file);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scan library folder '{Folder}'.", root);
            }
        }

        List<string> sorted = [.. unique];
        sorted.Sort(StringComparer.OrdinalIgnoreCase);
        return sorted;
    }
}
