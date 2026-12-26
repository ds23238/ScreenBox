using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Enums;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.Playback;

namespace Screenbox.Core.Services;

public interface IAppPathsService
{
    string ConfigDirectory { get; }
    string DataDirectory { get; }
    string CacheDirectory { get; }
    string ThumbnailsDirectory { get; }
    string PlaylistThumbnailsDirectory { get; }
    string DefaultMusicFolder { get; }
    string DefaultVideosFolder { get; }
    string DefaultPicturesFolder { get; }
    string IpcEndpointPath { get; }
}

public interface IDispatcherService
{
    bool HasThreadAccess { get; }
    bool TryEnqueue(Action action);
    void Post(Action action);
}

public interface ISettingsStorage
{
    T GetValue<T>(string key, T defaultValue);
    void SetValue<T>(string key, T value);
}

public interface IDatabaseService
{
    Task InitializeAsync();

    // Library folders (cache)
    Task<IReadOnlyList<LibraryFolderModel>> GetLibraryFoldersAsync(MediaPlaybackType mediaType);
    Task AddLibraryFolderAsync(string path, MediaPlaybackType mediaType);
    Task RemoveLibraryFolderAsync(string path, MediaPlaybackType mediaType);

    // Media records (cache)
    Task<IReadOnlyList<MediaRecordModel>> GetMediaRecordsAsync(MediaPlaybackType mediaType);
    Task ReplaceMediaRecordsAsync(MediaPlaybackType mediaType, IReadOnlyList<MediaRecordModel> records);

    // Playback progress (cache)
    Task<TimeSpan?> GetPlaybackProgressAsync(string location);
    Task SetPlaybackProgressAsync(string location, TimeSpan position);
    Task RemovePlaybackProgressAsync(string location);

    // Recent entries (cache)
    Task<IReadOnlyList<RecentEntryModel>> GetRecentEntriesAsync(int limit = 100);
    Task UpsertRecentEntryAsync(RecentEntryModel entry);
    Task RemoveRecentEntryAsync(string id);
    Task ClearRecentEntriesAsync();

    // Playlists (durable user data)
    Task<IReadOnlyList<PlaylistModel>> GetPlaylistsAsync();
    Task<PlaylistModel?> GetPlaylistAsync(string id);
    Task<PlaylistModel> CreatePlaylistAsync(string displayName);
    Task RenamePlaylistAsync(string id, string newDisplayName);
    Task DeletePlaylistAsync(string id);
    Task<IReadOnlyList<PlaylistItemRecord>> GetPlaylistItemsAsync(string playlistId);
    Task AddPlaylistItemsAsync(string playlistId, IReadOnlyList<string> paths);
    Task RemovePlaylistItemAsync(long itemId);
    Task ReplacePlaylistItemsAsync(string playlistId, IReadOnlyList<string> orderedPaths);
}

public interface IFilesService
{
    IReadOnlyList<string> GetNeighboringMediaFiles(string filePath);
    IReadOnlyList<StorageItemInfo> ListDirectory(string folderPath, bool includeUnsupportedFiles = false);
    IReadOnlyList<StorageItemInfo> GetRemovableAndUserDrives();
    Task<bool> OpenFileLocationAsync(string path);
    Task<bool> OpenFolderAsync(string folderPath);
    Task<string?> SaveSnapshotAsync(IMediaPlayer mediaPlayer, string? destinationFolder = null);
    bool FileExists(string path);
    bool DirectoryExists(string path);
}

public interface IFilePickerService
{
    Task<IReadOnlyList<string>> PickMediaFilesAsync(bool allowMultiple = true);
    Task<string?> PickSubtitleFileAsync();
    Task<string?> PickFolderAsync(string? title = null);
    Task<string?> PickSaveFileAsync(string suggestedFileName, string defaultExtension, string filterName);
}

public interface ISourceMetadataService
{
    Task<MediaInfo?> GetMediaInfoAsync(IMediaSource source, CancellationToken cancellationToken = default);
    Task<(string? Artist, TimeSpan Duration)> GetSummaryPropertiesAsync(IMediaSource source, CancellationToken cancellationToken = default);
}

public interface IPlaybackMetadataService
{
    Task<MediaInfo?> GetMediaInfoAsync(IPlaybackItem item, CancellationToken cancellationToken = default);
}

public interface IMediaThumbnailService
{
    Task<byte[]?> GetThumbnailBytesAsync(IMediaSource source, int requestedSize = 512, CancellationToken cancellationToken = default);
    Task<string?> GetThumbnailPathAsync(IMediaSource source, int requestedSize = 512, CancellationToken cancellationToken = default);
}

public interface IPlaylistThumbnailService
{
    Task<byte[]?> ReadThumbnailAsync(string playlistId, CancellationToken cancellationToken = default);
    Task<byte[]?> BuildAndCacheThumbnailAsync(string playlistId, IReadOnlyList<PlaylistThumbnailItem> items, CancellationToken cancellationToken = default);
    Task DeleteThumbnailAsync(string playlistId);
}

public interface ISubtitleService
{
    Task<IReadOnlyList<string>> FindSubtitlesForFileAsync(string mediaFilePath, CancellationToken cancellationToken = default);
    int FindPreferredSubtitleIndex(IReadOnlyList<SubtitleTrack> subtitleTracks, string preferredLanguages);
}

public interface ILibraryService
{
    Task<IReadOnlyList<string>> GetMusicFoldersAsync();
    Task<IReadOnlyList<string>> GetVideoFoldersAsync();
    Task AddMusicFolderAsync(string path);
    Task RemoveMusicFolderAsync(string path);
    Task AddVideoFolderAsync(string path);
    Task RemoveVideoFolderAsync(string path);
    Task<MusicLibrarySnapshot> ScanMusicAsync(bool useCache, CancellationToken cancellationToken = default);
    Task<VideosLibrarySnapshot> ScanVideosAsync(bool useCache, CancellationToken cancellationToken = default);
}

public interface IPlaylistService
{
    Task<IReadOnlyList<PlaylistModel>> GetPlaylistsAsync();
    Task<IReadOnlyList<PlaylistItemRecord>> GetPlaylistItemsAsync(string playlistId);
    Task<PlaylistModel> CreatePlaylistAsync(string displayName);
    Task RenamePlaylistAsync(string playlistId, string newDisplayName);
    Task DeletePlaylistAsync(string playlistId);
    Task AddItemsAsync(string playlistId, IReadOnlyList<string> paths);
    Task RemoveItemAsync(string playlistId, long itemId);
    Task ExportM3uAsync(string playlistId, string destinationPath);
}

public interface IPlaybackProgressTracker
{
    Task<TimeSpan?> GetSavedPositionAsync(string location);
    Task RecordPositionAsync(string location, TimeSpan position, TimeSpan duration);
    Task ClearPositionAsync(string location);
}

public interface IPlayerService
{
    IMediaPlayer Initialize(string[]? additionalOptions = null);
    IPlaybackItem CreatePlaybackItem(IMediaPlayer player, IMediaSource source, params string[] options);
    void DisposePlayer(IMediaPlayer player);
}

public interface ICastService
{
    event EventHandler<IReadOnlyList<RendererInfo>>? RenderersChanged;
    void StartDiscovery(IMediaPlayer player);
    void StopDiscovery();
    bool SetActiveRenderer(IMediaPlayer player, RendererInfo? renderer);
    IReadOnlyList<RendererInfo> CurrentRenderers { get; }
}

public interface ISystemMediaTransportControlsService : IDisposable
{
    Task InitializeAsync();
    Task UpdateDisplayAsync(string? title, string? artist, string? album, TimeSpan duration, string? artPath);
    void UpdatePlaybackPosition(TimeSpan position, TimeSpan duration);
    void UpdatePlaybackStatus(MediaPlaybackState state);
    void UpdateVolume(double volume);
    void UpdateShuffleAndRepeat(bool shuffle, MediaPlaybackAutoRepeatMode repeatMode);
    event EventHandler? PlayRequested;
    event EventHandler? PauseRequested;
    event EventHandler? PlayPauseRequested;
    event EventHandler? NextRequested;
    event EventHandler? PreviousRequested;
    event EventHandler? StopRequested;
    event EventHandler<TimeSpan>? SeekRequested;
}

public interface IDisplayRequestService : IDisposable
{
    void RequestActive();
    void RequestRelease();
}

public interface IWindowService
{
    WindowViewMode ViewMode { get; }
    bool TryEnterFullScreen();
    void ExitFullScreen();
    void ToggleFullScreen();
    void EnterCompactOverlay();
    void ExitCompactOverlay();
    void ToggleCompactOverlay();
    void ResizeVideoWindow(int width, int height, double scale = 1.0);
    void HideCursor();
    void ShowCursor();
    void SetTitle(string title);
}

public interface INavigationService
{
    event EventHandler<(NavigationPageKey Page, object? Parameter)>? Navigated;
    bool CanGoBack { get; }
    NavigationPageKey CurrentPage { get; }
    void Navigate(NavigationPageKey page, object? parameter = null);
    bool GoBack();
}

public interface IResourceService
{
    event EventHandler? LanguageChanged;
    string CurrentLanguage { get; }
    IReadOnlyList<string> AvailableLanguages { get; }
    void SetLanguage(string? languageTag);
    string GetString(string key, string? fallback = null);
}

public interface ISingleInstanceService : IDisposable
{
    event EventHandler<IReadOnlyList<string>>? ArgumentsReceived;
    Task<bool> TryForwardArgumentsAsync(IReadOnlyList<string> args);
    void StartServer();
}
