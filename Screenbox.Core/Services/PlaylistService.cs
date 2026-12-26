using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

public sealed class PlaylistService : IPlaylistService
{
    private readonly IDatabaseService _database;
    private readonly IPlaylistThumbnailService _thumbnailService;

    public PlaylistService(IDatabaseService database, IPlaylistThumbnailService thumbnailService)
    {
        _database = database;
        _thumbnailService = thumbnailService;
    }

    public Task<IReadOnlyList<PlaylistModel>> GetPlaylistsAsync() => _database.GetPlaylistsAsync();

    public Task<IReadOnlyList<PlaylistItemRecord>> GetPlaylistItemsAsync(string playlistId) =>
        _database.GetPlaylistItemsAsync(playlistId);

    public Task<PlaylistModel> CreatePlaylistAsync(string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        return _database.CreatePlaylistAsync(displayName);
    }

    public Task RenamePlaylistAsync(string playlistId, string newDisplayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newDisplayName);
        return _database.RenamePlaylistAsync(playlistId, newDisplayName);
    }

    public async Task DeletePlaylistAsync(string playlistId)
    {
        await _database.DeletePlaylistAsync(playlistId);
        await _thumbnailService.DeleteThumbnailAsync(playlistId);
    }

    public async Task AddItemsAsync(string playlistId, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        await _database.AddPlaylistItemsAsync(playlistId, paths);
        var items = await _database.GetPlaylistItemsAsync(playlistId);
        var thumbItems = items.Select(i => new PlaylistThumbnailItem(i.Path, FilesHelpers.GetMediaTypeForLocation(i.Path))).ToList();
        _ = _thumbnailService.BuildAndCacheThumbnailAsync(playlistId, thumbItems);
    }

    public async Task RemoveItemAsync(string playlistId, long itemId)
    {
        await _database.RemovePlaylistItemAsync(itemId);
        await _thumbnailService.DeleteThumbnailAsync(playlistId);
    }

    public async Task ExportM3uAsync(string playlistId, string destinationPath)
    {
        var items = await _database.GetPlaylistItemsAsync(playlistId);
        var entries = items.Select(i => (Path.GetFileNameWithoutExtension(i.Path), TimeSpan.Zero, i.Path));
        M3uPlaylistParser.WriteM3u(destinationPath, entries);
    }
}

public sealed class PlaybackProgressTracker : IPlaybackProgressTracker
{
    private static readonly TimeSpan MinimumTrackDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MinimumResumePosition = TimeSpan.FromSeconds(10);
    private readonly IDatabaseService _database;

    public PlaybackProgressTracker(IDatabaseService database)
    {
        _database = database;
    }

    public Task<TimeSpan?> GetSavedPositionAsync(string location) =>
        _database.GetPlaybackProgressAsync(location);

    public async Task RecordPositionAsync(string location, TimeSpan position, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(location) || duration < MinimumTrackDuration)
            return;

        // Clear progress if near start or within last 30s / 95%
        if (position < MinimumResumePosition || position >= duration - TimeSpan.FromSeconds(30) || position.TotalSeconds / duration.TotalSeconds >= 0.95)
        {
            await _database.RemovePlaybackProgressAsync(location);
            return;
        }

        await _database.SetPlaybackProgressAsync(location, position);
    }

    public Task ClearPositionAsync(string location) => _database.RemovePlaybackProgressAsync(location);
}
